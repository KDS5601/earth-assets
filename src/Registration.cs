// Rigid registration in the current model's local east/north/up frame.
// Discrete geometry matches are only hypotheses until independent anchors agree.
static class Registration
{
    const double InlierM=.05, InlierDegrees=.5;
    const int MinimumMatches=3;

    public record Link(string Incoming,string Existing,double ErrorM,double YawErrorDeg);
    public record Result(string Status,double YawDeg,double[] OffsetM,Link[] Anchors,Link[] Conflicts);
    readonly record struct Point(double E,double N,double U)
    {
        public static Point operator +(Point a,Point b)=>new(a.E+b.E,a.N+b.N,a.U+b.U);
        public static Point operator -(Point a,Point b)=>new(a.E-b.E,a.N-b.N,a.U-b.U);
        public Point Rotate(double yaw)
        {
            var (s,c)=Math.SinCos(yaw*Math.PI/180);
            return new(c*E-s*N,s*E+c*N,U);
        }
        public double Length=>Math.Sqrt(E*E+N*N+U*U);
        public double[] Array()=>[E,N,U];
    }
    readonly record struct Pose(double Yaw,Point Offset)
    {
        public Point Map(Point p)=>p.Rotate(Yaw)+Offset;
        public Part Map(Part p)=>p with {Center=Map(Origin(p)).Array(),Yaw=Wrap(p.Yaw+Yaw)};
    }
    record Pair(int Index,Part Incoming,Part Existing,Point Source,Point Target,double Yaw)
    {
        public Pose Hypothesis=>new(Yaw,Target-Source.Rotate(Yaw));
        public double Error(Pose pose)=>(Target-pose.Map(Source)).Length;
        public double Angle(Pose pose)=>Math.Abs(Wrap(Yaw-pose.Yaw));
        public bool Fits(Pose pose)=>Error(pose)<=InlierM && Angle(pose)<=InlierDegrees;
        public Link Describe(Pose pose)=>new(Incoming.Key!,Existing.Key!,Math.Round(Error(pose),6),Math.Round(Angle(pose),6));
    }
    static double Wrap(double v)=>Math.IEEERemainder(v,360);
    static Point Origin(Part p)=>new(p.Center[0],p.Center[1],p.Center[2]);
    static string Shape(Part p)=>Edit.Geometry(p with {Center=[0,0,0],Yaw=0});

    // Many authored parts share an origin. Their visible geometry provides
    // distinct anchor positions even when all the Center fields are equal.
    static Point Centre(Part p)
    {
        Point sum=default;
        int n=0;
        if(p.Surface is { } mesh)
            for(int i=0;i<mesh.Vertices.Length;i+=3)
            {
                var v=mesh.Vertices;
                sum+=new Point(v[i],v[i+1],v[i+2]);n++;
            }
        if(p.Ellipsoids!=null)foreach(var e in p.Ellipsoids){sum+=new Point(e[0],e[1],e[2]);n++;}
        return n==0?Origin(p):Origin(p)+new Point(sum.E/n,sum.N/n,sum.U/n).Rotate(Wrap(p.Yaw));
    }

    // Bound work on very large batches. Use the largest agreeing cluster,
    // then refit on its centroids. Do not estimate scale or warp a single part.
    static Pose? Fit(List<Pair> pairs)
    {
        if(pairs.Count<MinimumMatches)return null;
        var best=Array.Empty<Pair>();
        int samples=Math.Min(64,pairs.Count);
        for(int i=0;i<samples;i++)
        {
            var pose=pairs[i*pairs.Count/samples].Hypothesis;
            var support=pairs.Where(p=>p.Fits(pose)).ToArray();
            if(support.Length>best.Length)best=support;
        }
        if(best.Length<MinimumMatches || best.Length*3<pairs.Count*2)return null;
        Point Mean(Func<Pair,Point> f)=>new(best.Average(p=>f(p).E),best.Average(p=>f(p).N),best.Average(p=>f(p).U));
        Point source=Mean(p=>p.Source),target=Mean(p=>p.Target);
        double cross=0,dot=0,spread=0;
        foreach(var p in best)
        {
            var a=p.Source-source;var b=p.Target-target;
            dot+=a.E*b.E+a.N*b.N;
            cross+=a.E*b.N-a.N*b.E;
            spread+=a.E*a.E+a.N*a.N;
        }
        if(spread<best.Length*.25 || double.Hypot(dot,cross)<1e-8)return null;
        double yaw=Math.Atan2(cross,dot)*180/Math.PI;
        var fitted=new Pose(yaw,target-source.Rotate(yaw));
        if(Math.Abs(yaw)>7 || Math.Abs(fitted.Offset.U)>.75 || !best.All(p=>p.Fits(fitted)))return null;
        return fitted;
    }

    public static Result? Align(List<Part> basis, List<Part> incomingParts)
    {
        if(basis.Count==0 || incomingParts.Count==0)return null;
        var keys=basis.Select(p=>p.Key).ToHashSet();
        var candidates=basis.Where(p=>p.Key!=null && p.Detail>0).ToLookup(Shape,StringComparer.Ordinal);
        var unique=incomingParts.Select((p,i)=>(p,i)).GroupBy(x=>Shape(x.p),StringComparer.Ordinal);
        var pairs=new List<Pair>();
        foreach(var group in unique)
        {
            // Repeated windows and stair treads are not independent matches.
            if(group.Count()!=1 || candidates[group.Key].Count()!=1)continue;
            var (incoming,index)=group.Single();
            var existing=candidates[group.Key].Single();
            if(incoming.Key==null || incoming.Detail==0 || keys.Contains(incoming.Key) && incoming.Key!=existing.Key)continue;
            var pair=new Pair(index,incoming,existing,Centre(incoming),Centre(existing),Wrap(existing.Yaw-incoming.Yaw));
            if(pair.Error(default)<=3 && Math.Abs(pair.Yaw)<=7)pairs.Add(pair);
        }
        if(pairs.Count==0)return null;
        var fit=Fit(pairs);
        var pose=fit??default;
        bool moved=fit!=null && (Math.Abs(pose.Yaw)>1e-8 || pose.Offset.Length>1e-7);
        var anchors=new List<Link>();
        var conflicts=new List<Link>();
        var matching=new Dictionary<int,Part>();
        foreach(var p in pairs)
        {
            bool identical=Edit.SameGeometry(p.Incoming,p.Existing);
            if(fit!=null && p.Fits(pose))
            {
                matching.Add(p.Index,p.Existing);
                anchors.Add(p.Describe(pose));
            }
            else if((!identical && p.Incoming.Key!=p.Existing.Key && p.Error(default)<=.35) ||
                    (fit!=null && p.Error(pose)<=.75) || moved)
                conflicts.Add(p.Describe(pose));
        }
        if(!moved && conflicts.Count==0)return null;
        for(int i=0;i<incomingParts.Count;i++)
        {
            if(matching.TryGetValue(i,out var p))
                incomingParts[i]=incomingParts[i] with {Center=p.Center,Yaw=p.Yaw};
            else if(moved)incomingParts[i]=pose.Map(incomingParts[i]);
        }
        return new(conflicts.Count>0?"review_required":"aligned",pose.Yaw,pose.Offset.Array(),
            anchors.ToArray(),conflicts.ToArray());
    }
}
