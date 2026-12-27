using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

// Anonymous metadata only. Time and optical parameters describe the observation,
// never the identity of the photographer or the location of the camera.
record Capture(string View, int[] ImageSize, string TimeSource, string? CapturedAt = null,
    string? CapturedOn = null, int? Sequence = null, double? FocalLength35mm = null,
    double? AzimuthDeg = null, double? HorizontalErrorM = null, VideoFrame? Video = null);
record ArchivedPart(string Until, Part Part);
record Confirmation(string Key, Observation[] Evidence);

static class Timeline
{
    static void Require(bool ok,string pointer,string hint,string code="invalid_recipe")
    {
        if (!ok) throw new RecipeError(code,pointer,hint);
    }
    public static DateTimeOffset Instant(string value,string pointer)
    {
        if (value == null || !Regex.IsMatch(value,@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}T[0-9]{2}:[0-9]{2}:[0-9]{2}(?:\.[0-9]{1,7})?(?:Z|[+-][0-9]{2}:[0-9]{2})\z") ||
            !DateTimeOffset.TryParse(value,CultureInfo.InvariantCulture,DateTimeStyles.None,out var result))
            throw new RecipeError("invalid_recipe",pointer,"Use an ISO timestamp with seconds and Z or a numeric offset.");
        return result;
    }

    public static void CheckCapture(Capture c,string path)
    {
        Require(c != null && Regex.IsMatch(c.View,@"\Av[1-9][0-9]{0,7}\z"),path+"/view","Use an anonymous view token.");
        Video.Check(c!,path);
        Require(c!.ImageSize.Length == 2 && c.ImageSize.All(n=>n is >0 and <=1000000),path+"/imageSize","Use upright width and height.");
        Require(c.TimeSource is "exif" or "manual" or "estimated",path+"/timeSource","Specify exif, manual or estimated.");
        Require((c.CapturedAt == null) != (c.CapturedOn == null),path,"Choose a timestamp or a local day.");
        if (c.CapturedAt != null) Instant(c.CapturedAt,path+"/capturedAt");
        else Require(DateOnly.TryParseExact(c.CapturedOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _),
                     path+"/capturedOn","Use a valid YYYY-MM-DD day.");
        Require(c.FocalLength35mm is null or >0 and <=10000,path+"/focalLength35mm","Use a positive equivalent focal length in millimetres.");
        Require(c.Sequence is null or >0,path+"/sequence","Use a positive ordinal.");
        Require(c.AzimuthDeg is null or >=0 and <360,path+"/azimuthDeg","Use a heading in [0,360).");
        Require(c.HorizontalErrorM is null or >=0 and <=1000000,path+"/horizontalErrorM","Use an uncertainty in metres.");
    }

    public static DateTimeOffset Time(Observation o, Dictionary<string,Capture> views,string path)
    {
        if (!views.TryGetValue(o.View,out var c) || c.CapturedAt == null || c.TimeSource == "estimated")
            throw new RecipeError("time_conflict",path,"A physical change needs offset-aware, non-estimated observations on both sides.");
        return Instant(c.CapturedAt,path);
    }
    // A redacted calendar day has no exact UTC instant. Only assign it to
    // a side of a transition if all offsets in [-14h,+14h] give the same answer.
    public static bool Before(Observation o,Dictionary<string,Capture> views,DateTimeOffset cutoff,string path)
    {
        if (views.TryGetValue(o.View,out var c) && c.CapturedOn!=null && c.TimeSource!="estimated")
        {
            var start=DateTimeOffset.ParseExact(c.CapturedOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal);
            var hours=(cutoff-start).TotalHours;
            if(hours>=38)return true;
            if(hours<=-14)return false;
            throw new RecipeError("time_conflict",path,"The redacted date overlaps this change. A precise time is required.");
        }
        return Time(o,views,path)<cutoff;
    }

    public static void Check(Recipe model)
    {
        var captures=model.Captures ?? [];
        Require(captures.Length is >=1 and <=8192,"/captures","Supply 1–8192 capture records.");
        var views=new Dictionary<string,Capture>();
        for(int i=0;i<captures.Length;i++)
        {
            var c=captures[i];
            CheckCapture(c,$"/captures/{i}");
            Require(views.TryAdd(c.View,c),$"/captures/{i}/view","Duplicate view token.","evidence_conflict");
        }
        Video.CheckClips(captures);
        void CheckReferences(Part p,string path)
        {
            foreach (var o in p.Evidence ?? [])
            {
                Require(views.TryGetValue(o.View,out var c),path+"/evidence","Missing capture metadata for this view.");
                Require(o.ImageSize == null || o.ImageSize.SequenceEqual(c!.ImageSize),path+"/evidence","Image size conflicts with capture metadata.","evidence_conflict");
            }
        }
        var current=model.Parts!;
        for(int i=0;i<current.Length;i++) CheckReferences(current[i],$"/parts/{i}");
        if (model.History == null)return;
        Require(model.History.Length is >=1 and <=8192,"/history","Use a non-empty history of at most 8192 states.");
        var parts=current.Where(x=>x.Key!=null).ToDictionary(x=>x.Key!);
        var boundaries=new Dictionary<string,DateTimeOffset>();
        for(int i=0;i<model.History.Length;i++)
        {
            var entry=model.History[i];
            var path=$"/history/{i}";
            Require(entry?.Part?.Key != null && parts.ContainsKey(entry.Part.Key),path,"A historical state must match a current part.");
            var prev=entry!.Part;
            var key=prev.Key!;
            var cutoff=Instant(entry.Until,path+"/until");
            var single=model with { History=null, Captures=null, Parts=[prev] };
            try { single.Check(); }
            catch(RecipeError ex){ throw new RecipeError(ex.Code,path+"/part",ex.Message); }
            CheckReferences(prev,path+"/part");
            Require(prev.Evidence!=null,path,"Previous geometry must have dated evidence.");
            foreach(var o in prev.Evidence!)
            {
                Require(Before(o,views,cutoff,path) && (!boundaries.TryGetValue(key,out var start) || !Before(o,views,start,path)),
                    path,"Historical observations cross the change boundary.","time_conflict");
            }
            boundaries[key]=cutoff;
        }
        foreach(var (key,cutoff) in boundaries)
        {
            var evidence=parts[key].Evidence;
            Require(evidence!=null && evidence.All(o=>!Before(o,views,cutoff,"/history")),"/history","Current observations predate a change.","time_conflict");
        }
        // A boundary records the earliest confirmation of the next appearance.
        foreach (var entry in model.History.Reverse())
        {
            var key=entry.Part.Key!;
            var cutoff=Instant(entry.Until,"/history");
            Require(parts[key].Evidence!.Any(o=>views[o.View].CapturedAt!=null && Time(o,views,"/history")==cutoff),
                "/history","Anchor a change at the first observation of its next appearance.","time_conflict");
            parts[key]=entry.Part;
        }
    }

    public static Recipe AsOf(Recipe source,string at)
    {
        if(source.Kind=="terrain") return Ground.AsOf(source,at);
        Require(source.Kind=="building" && source.Captures!=null,"/captures","A dated building model is required.");
        bool byDay=DateOnly.TryParseExact(at,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out var day);
        var instant=byDay ? default : Instant(at,"/at");
        bool Includes(string date) => byDay ? DateOnly.ParseExact(date[..10],"yyyy-MM-dd",CultureInfo.InvariantCulture)<=day : Instant(date,"/at")<=instant;
        var visible=source.Captures!.Where(c=>c.CapturedAt!=null ? Includes(c.CapturedAt) : byDay && Includes(c.CapturedOn!)).ToArray();
        var tokens=visible.Select(c=>c.View).ToHashSet();
        var states=new Dictionary<string,Part>();
        foreach(var entry in source.History ?? [])
            if(!Includes(entry.Until)) states.TryAdd(entry.Part.Key!,entry.Part);
        var result=new List<Part>();
        foreach(var active in source.Parts!)
        {
            var item=active.Key!=null && states.TryGetValue(active.Key,out var past)? past:active;
            if(item.Detail==0){result.Add(item);continue;}
            var refs=item.Evidence!.Where(o=>tokens.Contains(o.View)).ToArray();
            if(refs.Length>0)result.Add(item with { Evidence=refs });
        }
        Require(result.Any(p=>p.Evidence!=null),"/at","No dated observations by that time. For day-only metadata use YYYY-MM-DD.","no_observations");
        return source with { Parts=result.ToArray(), Captures=visible, History=null };
    }
}
