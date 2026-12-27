using System.Globalization;
using System.Text.Json;

// Coordinates describe the ground feature in the model's EN frame, never a camera.
// A new measurement is an absolute proposal against the immutable DEM, not a brush stroke.
record GroundControl(string Key, double[] Center, double RadiusM, double UncertaintyM, string Method,
    double? DeltaM=null, double? ElevationM=null, double[]? Slope=null, Observation[]? Evidence=null,
    string? ObservedAt=null, string? SourceUrl=null, string? Replaces=null);

static class Ground
{
    public const int MaxActive = 64;
    public const int MaxHistory = 512;
    public const string Datum = "EGM2008";
    public const string Native = "etopo-60s";

    static void Require(bool ok, string path, string message, string code="invalid_recipe")
    {
        if (!ok) throw new RecipeError(code,path,message);
    }

    public static void CheckFields(JsonElement item, string path)
    {
        Require(item.ValueKind==JsonValueKind.Object,path,"Expected a terrain control.");
        Recipe.CheckPartFields(item,path);
    }

    public static GroundControl[] Active(Recipe r)
    {
        var controls=r.Corrections??[];
        var retired=controls.Where(c=>c.Replaces!=null).Select(c=>c.Replaces).ToHashSet();
        return controls.Where(c=>!retired.Contains(c.Key)).OrderBy(c=>c.Key,StringComparer.Ordinal).ToArray();
    }

    public static void Check(Recipe model)
    {
        Require(model.Grid is null or Native,"/grid","Use etopo-60s or omit grid for the original regional mesh.");
        var views=new Dictionary<string,Capture>(StringComparer.Ordinal);
        Require(model.Captures is null or { Length: >0 and <=8192 },"/captures","Supply 1–8192 captures.");
        for(int i=0;i<(model.Captures?.Length??0);i++)
        {
            var capture=model.Captures![i];
            Timeline.CheckCapture(capture,$"/captures/{i}");
            Require(views.TryAdd(capture.View,capture),$"/captures/{i}/view","Duplicate view.","evidence_conflict");
        }
        Video.CheckClips(views.Values);
        if(model.Corrections==null)return;
        Require(model.Corrections.Length is >0 and <=MaxHistory,"/corrections","Supply 1–512 controls including past versions.");
        double half=model.Km!.Value*500;
        var active=new Dictionary<string,GroundControl>(StringComparer.Ordinal);
        var keys=new HashSet<string>(StringComparer.Ordinal);
        for(int i=0;i<model.Corrections.Length;i++)
        {
            var item=model.Corrections[i];
            string path=$"/corrections/{i}";
            Require(item!=null && Refinement.IsKey(item.Key),path+"/key","Use a stable control key.");
            var c=item!;
            Require(keys.Add(c.Key),path+"/key","Duplicate control. Use another key with replaces for a later measurement.","evidence_conflict");
            Require(c.RadiusM>=1 && c.RadiusM<=half,path+"/radiusM","Use a radius of at least one metre within the patch.");
            Require(c.Center is {Length:2} && c.Center.All(x=>double.IsFinite(x) && Math.Abs(x)+c.RadiusM<=half+1e-8),
                path+"/center","The whole correction footprint must fit inside the patch.");
            Require(c.UncertaintyM is >=.001 and <=10000,path+"/uncertaintyM","State vertical uncertainty in metres, from 0.001 to 10000.");
            Require((c.DeltaM==null)!=(c.ElevationM==null),path,"Use deltaM or elevationM exactly once.");
            Require(c.DeltaM is null or >=-21000 and <=21000,path+"/deltaM","Invalid vertical correction.");
            Require(c.ElevationM is null or >=-12000 and <=9000,path+"/elevationM","Expected EGM2008 elevation in metres.");
            Require(c.Slope==null || c.Slope.Length==2 && c.Slope.All(x=>double.IsFinite(x) && Math.Abs(x)<=10),
                path+"/slope","Use east and north target grades in metres per metre within ±10.");
            Require(c.Method is "photo" or "survey" or "dem",path+"/method","Use photo, survey or dem.");
            if(c.Method=="photo")
            {
                Require(c.ObservedAt==null && c.SourceUrl==null,path,"Photo time comes from the linked anonymous captures.");
                Require(c.Evidence is {Length:>0},path+"/evidence","Connect at least one photo region.");
                Refinement.CheckEvidence(new Part([0,0,0],Key:c.Key,Detail:1,Evidence:c.Evidence),path);
                foreach(var o in c.Evidence!)
                {
                    Require(views.TryGetValue(o.View,out var capture),path+"/evidence","Link a registered capture.");
                    Require(o.ImageSize==null || o.ImageSize.SequenceEqual(capture!.ImageSize),path+"/evidence","Image size differs from capture.","evidence_conflict");
                }
            }
            else
            {
                Require(c.Evidence==null,path+"/evidence","Use a public source for survey or DEM measurements.");
                Require(c.ObservedAt!=null,path+"/observedAt","Supply an offset-aware observation instant.");
                Timeline.Instant(c.ObservedAt!,path+"/observedAt");
                Recipe.CheckUrl(c.SourceUrl,path+"/sourceUrl");
            }
            if(c.Replaces!=null)
            {
                Require(active.Remove(c.Replaces,out var old),path+"/replaces","Replace only a currently active earlier control.","time_conflict");
                Require(old!.Center.SequenceEqual(c.Center),path+"/center","A replacement must concern the same point.","evidence_conflict");
                var when=c.Method=="photo" ? c.Evidence!.Min(o=>Timeline.Time(o,views,path)) : Timeline.Instant(c.ObservedAt!,path);
                Require(old.Method=="photo" ? old.Evidence!.All(o=>Timeline.Before(o,views,when,path)) :
                    Timeline.Instant(old.ObservedAt!,path)<when,path+"/replaces","Replacement must be newer than the prior evidence.","time_conflict");
            }
            foreach(var prior in active.Values)
            {
                if(!prior.Center.SequenceEqual(c.Center))continue;
                Require(!(c.Evidence??[]).Select(o=>Video.Source(o,views)).Intersect((prior.Evidence??[]).Select(o=>Video.Source(o,views))).Any() &&
                    (c.SourceUrl==null || c.SourceUrl!=prior.SourceUrl || c.ObservedAt!=prior.ObservedAt),
                    path,"Do not count the same measurement twice at a point.","evidence_conflict");
            }
            active.Add(c.Key,c);
            Require(active.Count<=MaxActive,path,"Split terrain patches above 64 active controls.");
        }
    }

    public static Proposal Propose(Recipe original, JsonElement request, Dictionary<string,Capture> views, HashSet<string> incoming)
    {
        foreach(string field in new[]{"additions","changes","updates","confirmations"})
            Require(!request.TryGetProperty(field,out _),"/"+field,"Use corrections for terrain.","unexpected_field");
        Require(request.TryGetProperty("corrections",out var input) && input.ValueKind==JsonValueKind.Array &&
            input.GetArrayLength() is >0 and <=MaxActive,"/corrections","Send 1–64 new ground controls.");
        var previous=original.Corrections??[];
        var added=new List<GroundControl>();
        var existing=Active(original).Select(c=>c.Key).ToHashSet();
        foreach(var item in input.EnumerateArray())
        {
            string path=$"/corrections/{added.Count}";
            CheckFields(item,path);
            GroundControl c;
            try {c=item.Deserialize<GroundControl>(Recipe.Options)!;}
            catch(JsonException){throw new RecipeError("invalid_recipe",path,"Check the control fields and JSON types.");}
            Require(c.Replaces==null || existing.Contains(c.Replaces),path+"/replaces","Only replace an active control from the base revision.","time_conflict");
            added.Add(c);
        }
        var candidate=original with { Version=original.Version+1, Corrections=[..previous,..added],
            Captures=views.Count==0 ? null : views.Values.ToArray() };
        try {candidate.Check();}
        catch(RecipeError e) when(e.Pointer.StartsWith("/corrections/",StringComparison.Ordinal))
        {
            var tokens=e.Pointer.Split('/');
            if(int.TryParse(tokens[2],out int index) && index>=previous.Length)tokens[2]=(index-previous.Length).ToString(CultureInfo.InvariantCulture);
            throw new RecipeError(e.Code,string.Join("/",tokens),e.Message);
        }
        incoming.ExceptWith(added.SelectMany(c=>c.Evidence??[]).Select(o=>o.View));
        Require(incoming.Count==0,"/captures","Attach all new captures to proposed control points.");
        return new Proposal(original,candidate,[]);
    }

    public static Recipe AsOf(Recipe source,string at)
    {
        bool byDay=DateOnly.TryParseExact(at,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day);
        var cutoff=byDay ? default : Timeline.Instant(at,"/at");
        bool Include(string timestamp)=> byDay ? DateOnly.ParseExact(timestamp[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture)<=day :
            Timeline.Instant(timestamp,"/at")<=cutoff;
        var visible=(source.Captures??[]).Where(c=>c.CapturedAt!=null?Include(c.CapturedAt):byDay && Include(c.CapturedOn!)).ToArray();
        var tokens=visible.Select(v=>v.View).ToHashSet();
        var controls=new List<GroundControl>();
        var retained=new HashSet<string>();
        foreach(var c in source.Corrections??[])
        {
            // A combined height cannot be reconstructed before all its inputs exist.
            if(c.Method=="photo" ? !c.Evidence!.All(o=>tokens.Contains(o.View)) : !Include(c.ObservedAt!)) continue;
            controls.Add(c.Replaces!=null && !retained.Contains(c.Replaces) ? c with { Replaces=null } : c);
            retained.Add(c.Key);
        }
        return source with {GroundAt=at,Captures=visible.Length==0?null:visible,Corrections=controls.Count==0?null:controls.ToArray()};
    }
}
