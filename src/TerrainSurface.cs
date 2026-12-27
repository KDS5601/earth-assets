// A height field in the same east/up/south frame as the GLB. Keep the original
// lattice, insert local control samples and use the exporter's triangle diagonal.
sealed class TerrainSurface
{
    readonly record struct Target(GroundControl Control, double East, double South, double Height, double Offset);
    readonly Target[] controls;
    public readonly float[] East, South;
    public readonly float[] Heights;
    readonly float[] basis;
    readonly int n;
    readonly double side;
    public double MaximumDelta { get; }
    public int ModifiedVertices { get; }

    public TerrainSurface(Recipe recipe,short[] world,short[] inset,GroundCatalog catalog)
    {
        bool native=recipe.Grid==Ground.Native;
        double km=recipe.Km!.Value;
        side=km*1000;
        double spacing = native || recipe.Lat is >= 29 and <= 43 && recipe.Lon is >= 121 and <= 135 ? 1.6 : 10;
        n=Math.Clamp((int)Math.Ceiling(km / spacing / 2) * 2,24,native?640:320);
        int count=(n+1)*(n+1);
        double[] data=new double[count*4];
        if(Relief.RegionVertices(world,inset,n,recipe.Lat!.Value,recipe.Lon!.Value,km,data,count,native ? new WorldGrid() : null)!=count)
            throw new InvalidDataException("Invalid terrain lattice.");
        basis=new float[count];
        for(int i=0;i<count;i++)basis[i]=(float)data[4*i+1];
        var east=new SortedSet<float>();
        var south=new SortedSet<float>();
        for(int i=0;i<=n;i++){
            east.Add((float)data[i*4]);
            south.Add((float)data[i*(n+1)*4+2]);
        }
        if(east.Count!=n+1||south.Count!=n+1)
            throw new RecipeError("invalid_geometry","/km","Cannot represent this patch in metres.");
        var targets=new List<Target>();
        foreach(var c in Ground.Active(recipe).Concat(catalog.For(recipe)))
        {
            if(targets.Count>=Ground.MaxActive)
                throw new RecipeError("invalid_recipe","/km","More than 64 controls in this area. Query a smaller patch.");
            float x=(float)c.Center[0],z=-(float)c.Center[1];
            double baseHeight=Base(x,z),target=c.ElevationM??(baseHeight+c.DeltaM!.Value);
            var point=new Target(c,x,z,target,target-baseHeight);
            foreach(var other in targets)
            {
                if(other.East!=x||other.South!=z)continue;
                if(Math.Abs(other.Height-point.Height)>other.Control.UncertaintyM+c.UncertaintyM)
                    throw new RecipeError("evidence_conflict","/corrections","Incompatible heights at the same point. Check the datum, uncertainty and timestamps.");
                if(other.Control.Slope!=null && c.Slope!=null)
                {
                    double dx=other.Control.Slope[0]-c.Slope[0],dy=other.Control.Slope[1]-c.Slope[1];
                    if(Math.Sqrt(dx*dx+dy*dy)*Math.Min(other.Control.RadiusM,c.RadiusM)>other.Control.UncertaintyM+c.UncertaintyM)
                        throw new RecipeError("evidence_conflict","/corrections","Incompatible gradients at the same point.");
                }
            }
            targets.Add(point);
            // Include the actual centre, four rings per side and a near-centre
            // sample to represent the slope even on a very coarse base patch.
            foreach(double t in new[]{-1,-.75,-.5,-.25,-.05,0,.05,.25,.5,.75,1})
            {
                east.Add((float)Math.Clamp(c.Center[0]+t*c.RadiusM,-side/2,side/2));
                south.Add((float)Math.Clamp(-c.Center[1]+t*c.RadiusM,-side/2,side/2));
            }
        }
        controls=targets.ToArray();
        East=east.ToArray();
        South=south.ToArray();
        if(controls.Length==0){Heights=basis;return;}
        Heights=new float[East.Length*South.Length];
        int pos=0,changed=0;
        double peak=0;
        foreach(float z in South)foreach(float x in East)
        {
            double h=Base(x,z);
            double v=Correct(x,z,h);
            if(!double.IsFinite(v)||v is < -12000 or > 9000)
                throw new RecipeError("invalid_geometry","/corrections","Corrected elevation outside the model range.");
            Heights[pos++]=(float)v;
            double shift=Math.Abs(v-h);
            if(shift>.00001)changed++;
            peak=Math.Max(peak,shift);
        }
        MaximumDelta=peak;
        ModifiedVertices=changed;
    }

    // Smooth compact support. Blend measurements at a shared point by inverse
    // variance, then fade the displacement back to the unmodified DEM.
    double Correct(double x,double z,double height)
    {
        double weighted=0,weights=0,fade=0;
        bool centered=false;
        foreach(var p in controls)
        {
            var c=p.Control;
            double dx=x-p.East, dn=p.South-z;
            double d2=dx*dx+dn*dn;
            double t=d2/(c.RadiusM*c.RadiusM);
            if(t>=1 || (centered && d2!=0))continue;
            if(!centered && d2==0){centered=true; weighted=weights=0;}
            double k=(1-t)*(1-t);
            double w=k/(c.UncertaintyM*c.UncertaintyM*(d2==0?1:d2));
            double change=c.Slope!=null ? p.Height+c.Slope[0]*dx+c.Slope[1]*dn-height :
                p.Offset;
            weighted+=w*change;
            weights+=w;
            fade=Math.Max(fade,k);
        }
        return weights==0?height:height+fade*weighted/weights;
    }

    static double Triangle(float[] grid,int width,int x,int y,double a,double b)
    {
        int i=x+y*width;
        return a+b<=1 ? (1-a-b)*grid[i]+a*grid[i+1]+b*grid[i+width]
            : (a+b-1)*grid[i+width+1]+(1-a)*grid[i+width]+(1-b)*grid[i+1];
    }

    double Base(double x,double z)
    {
        double u=Math.Clamp((x/side+.5)*n,0,n),v=Math.Clamp((z/side+.5)*n,0,n);
        int i=Math.Min((int)u,n-1),j=Math.Min((int)v,n-1);
        return Triangle(basis,n+1,i,j,u-i,v-j);
    }

    public double Height(double east,double north)
    {
        static (int index,double weight) Locate(float[] axis,float coordinate)
        {
            int k=Array.BinarySearch(axis,coordinate);
            int i=Math.Clamp(k<0?~k-1:k,0,axis.Length-2);
            return (i,Math.Clamp(((double)coordinate-axis[i])/(axis[i+1]-axis[i]),0,1));
        }
        var (x,a)=Locate(East,(float)east);
        var (y,b)=Locate(South,-(float)north);
        return Triangle(Heights,East.Length,x,y,a,b);
    }

    public object Probe(double east,double north)
    {
        double h=Height(east,north), raw=Base((float)east,-(float)north);
        double limit=side/2;
        double step=Math.Min(.1,side/100);
        double left=Math.Max(-limit,east-step),right=Math.Min(limit,east+step);
        double bottom=Math.Max(-limit,north-step),top=Math.Min(limit,north+step);
        double a=(Height(right,north)-Height(left,north))/(right-left);
        double b=(Height(east,top)-Height(east,bottom))/(top-bottom);
        return new {
            center=new[]{east,north},baseElevationM=raw,elevationM=h,deltaM=h-raw,
            slope=new[]{a,b},inclinationDeg=Math.Atan(Math.Sqrt(a*a+b*b))*180/Math.PI,
            controls=controls.Where(p=>Math.Pow(p.East-east,2)+Math.Pow(p.South+north,2)<Math.Pow(p.Control.RadiusM,2))
                .Select(p=>p.Control.Key).ToArray()
        };
    }

    public object Stats(Recipe r)=>new {
        verticalDatum=Ground.Datum,grid=r.Grid??"regional-v1",columns=East.Length,rows=South.Length,
        activeControls=controls.Length,archivedControls=(r.Corrections?.Length??0)-Ground.Active(r).Length,
        sharedControls=controls.Select(p=>p.Control.Key).Where(key=>key.Contains('/')).ToArray(),
        modifiedVertices=ModifiedVertices,maxAbsDeltaM=MaximumDelta
    };
}
