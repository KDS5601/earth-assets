using System.Text.Json;
using System.Text.Json.Nodes;

// Physical identity is independent of labels. Never use a fuzzy match as an edit.
static class Fusion
{
    public static Dictionary<string,int> ShapeIndex(List<Part> parts)
    {
        var index=new Dictionary<string,int>(StringComparer.Ordinal);
        for(int i=0;i<parts.Count;i++)
        {
            string shape=Edit.Geometry(parts[i]);
            if(!index.TryAdd(shape,i))index[shape]=-1;
        }
        return index;
    }

    // A full model upload must obey the same invariant as an API refinement.
    // Keep pre-existing ambiguous keys until the individual evidence is resolved.
    public static void CheckParts(Recipe model,JsonObject? previous)
    {
        var repeated=model.Parts!.GroupBy(Edit.Geometry).Where(g=>g.Count()>1).ToArray();
        if(repeated.Length==0)return;
        var prior=previous?["parts"]?.Deserialize<Part[]>(Recipe.Options)??[];
        var old=prior.ToLookup(Edit.Geometry,p=>p.Key);
        foreach(var group in repeated)
        {
            var keys=old[group.Key].ToList();
            if(group.Any(part=>!keys.Remove(part.Key)))
                throw new InvalidDataException($"{model.Id}: duplicate geometry ({string.Join(", ",group.Take(3).Select(p=>p.Key))}). Fuse evidence under one stable key.");
        }
    }

    public static void CheckBuildings(Recipe a,Recipe b,List<string> notes)
    {
        if(a.Lat!=b.Lat || a.Lon!=b.Lon)return;
        var shapes=a.Parts!.Select(Edit.Geometry).ToHashSet(StringComparer.Ordinal);
        int common=b.Parts!.Count(part=>shapes.Contains(Edit.Geometry(part)));
        if(common==0)return;
        if(common==a.Parts!.Length && common==b.Parts!.Length && shapes.Count==common &&
            b.Parts.Select(Edit.Geometry).Distinct().Count()==common)
            throw new InvalidDataException($"{a.Id} and {b.Id} repeat the same building geometry. Refine the registered model.");
        notes.Add($"  - {a.Id} and {b.Id} have {common} matching part shapes at the same anchor. Reuse stable keys for the same physical surfaces.");
    }

    public static void CheckGround(Recipe a,Recipe b,List<string> notes)
    {
        if(a.Corrections==null || b.Corrections==null)return;
        var points=Ground.Active(a);
        string? review=null;
        foreach(var c in Ground.Active(b))
        {
            Relief.offset(b.Lat!.Value,b.Lon!.Value,c.Center[0],c.Center[1],out double lat,out double lon);
            if(Relief.Local(a.Lat!.Value,a.Lon!.Value,lat,lon) is not { } p)continue;
            foreach(var other in points)
            {
                double distance=double.Hypot(p.East-other.Center[0],p.North-other.Center[1]);
                if(distance>=other.RadiusM+c.RadiusM)continue;
                // View names are local to each recipe. Equal tokens alone cannot
                // establish that two photos are the same observation.
                if(distance<.001 && c.SourceUrl!=null && c.SourceUrl==other.SourceUrl &&
                    c.ObservedAt==other.ObservedAt && c.Method==other.Method)
                    throw new InvalidDataException($"{a.Id}/{other.Key} and {b.Id}/{c.Key} repeat one ground source at the same point and time.");
                review??=$"  - Review overlapping ground {a.Id}/{other.Key} and {b.Id}/{c.Key}. Check source, date, datum and uncertainty.";
            }
        }
        if(review!=null)notes.Add(review);
    }

    readonly record struct XY(double X,double Y);
    readonly record struct Segment(XY P,XY Q,int Index)
    {
        public double Left=>Math.Min(P.X,Q.X);
        public double Right=>Math.Max(P.X,Q.X);
        public double Bottom=>Math.Min(P.Y,Q.Y);
        public double Top=>Math.Max(P.Y,Q.Y);
    }

    // Screen both directions in a shared local tangent frame. A common endpoint,
    // a perpendicular crossing or a parallel carriageway is not a shared stretch.
    static bool Overlap(Segment a,Segment b,double tolerance)
    {
        if(a.Right+tolerance<b.Left || b.Right+tolerance<a.Left ||
            a.Top+tolerance<b.Bottom || b.Top+tolerance<a.Bottom)return false;
        double x=a.Q.X-a.P.X,y=a.Q.Y-a.P.Y,length=double.Hypot(x,y);
        if(length<.001)return false;
        x/=length;y/=length;
        double Along(XY p)=>(p.X-a.P.X)*x+(p.Y-a.P.Y)*y;
        double Across(XY p)=>(p.Y-a.P.Y)*x-(p.X-a.P.X)*y;
        double u=Along(b.P),v=Along(b.Q),m=Across(b.P),n=Across(b.Q);
        double lo=Math.Max(0,Math.Min(u,v)),hi=Math.Min(length,Math.Max(u,v));
        // Within about five degrees. Ignore incidental contact at a junction.
        if(hi<=lo || Math.Abs(n-m)>.09*Math.Abs(v-u) ||
            hi-lo < Math.Min(2,.6*Math.Min(length,Math.Abs(v-u))))return false;
        double Gap(double s)=>Math.Abs(m+(n-m)*(s-u)/(v-u));
        return Math.Max(Gap(lo),Gap(hi))<=tolerance;
    }

    static IEnumerable<Segment> Segments(Recipe road,Recipe origin)
    {
        XY? prior=null;
        for(int i=0;i<road.Points!.Length;i++)
        {
            var p=road.Points[i];
            XY? next=new XY(p[0],p[1]);
            if(road.Lat!=origin.Lat || road.Lon!=origin.Lon)
            {
                Relief.offset(road.Lat!.Value,road.Lon!.Value,p[0],p[1],out double lat,out double lon);
                var local=Relief.Local(origin.Lat!.Value,origin.Lon!.Value,lat,lon);
                next=local is { } q ? new XY(q.East,q.North) : null;
            }
            if(prior.HasValue && next.HasValue)yield return new(prior.Value,next.Value,i-1);
            prior=next;
        }
    }

    public static void CheckRoads(Recipe a, Recipe b, List<string> notes)
    {
        bool sameOrigin=a.Lat==b.Lat && a.Lon==b.Lon;
        if(sameOrigin)
        {
            var edges=new HashSet<((double,double,double),(double,double,double))>();
            static (double,double,double) Point(double[] p)=>(p[0],p[1],p[2]);
            for(int i=1;i<a.Points!.Length;i++)
                edges.Add((Point(a.Points[i-1]),Point(a.Points[i])));
            for(int j=1;j<b.Points!.Length;j++)
            {
                var u=Point(b.Points[j-1]);var v=Point(b.Points[j]);
                if(edges.Contains((u,v)) || edges.Contains((v,u)))
                    throw new InvalidDataException($"{a.Id} and {b.Id} repeat a 3D road span. Keep the shared span once and connect unique extensions.");
            }
        }
        double tolerance=Math.Min(.75,Math.Min(a.Width!.Value,b.Width!.Value)*.15);
        var spans=Segments(b,a).OrderBy(s=>s.Left).ToArray();
        int start=0;
        foreach(var x in Segments(a,a).OrderBy(s=>s.Left))
        {
            while(start<spans.Length && spans[start].Right+tolerance<x.Left)start++;
            for(int i=start;i<spans.Length && spans[i].Left<=x.Right+tolerance;i++)
            {
                var y=spans[i];
                if(!Overlap(x,y,tolerance))continue;
                notes.Add($"  - Review shared centreline near {a.Id}[{x.Index}] and {b.Id}[{y.Index}]. Check level and provenance, then fuse the common stretch if it is the same road.");
                return;
            }
        }
    }
}
