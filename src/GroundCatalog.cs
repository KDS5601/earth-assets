// Look up ground contributions by footprint across model IDs. Never copy a
// neighbour into the edited recipe or include the base revision a second time.
sealed class GroundCatalog
{
    readonly Recipe[] layers;
    readonly Dictionary<string,double> targets=new(StringComparer.Ordinal);

    // Store a layer's target height against its own uncorrected grid once.
    // A neighbouring model may use a different DEM or lattice spacing.
    public GroundCatalog(IEnumerable<Recipe> models)
    {
        layers=models.Where(r=>r.Kind=="terrain" && r.Corrections!=null).OrderBy(r=>r.Id,StringComparer.Ordinal).ToArray();
        if(layers.Length==0)return;
        var empty=new GroundCatalog([]);
        foreach(var layer in layers)
        {
            var field=Mesh.Field(layer with {Corrections=null},empty);
            foreach(var control in layer.Corrections!)
                targets.Add(layer.Id+"/"+control.Key,control.ElevationM??
                    field.Height(control.Center[0],control.Center[1])+control.DeltaM!.Value);
        }
    }

    public IEnumerable<GroundControl> For(Recipe target)
    {
        double half=target.Km!.Value*500;
        foreach(var layer in layers)
        {
            if(layer.Id==target.Id)continue;
            var state=target.GroundAt==null?layer:Ground.AsOf(layer,target.GroundAt);
            foreach(var c in Ground.Active(state))
            {
                Relief.offset(layer.Lat!.Value,layer.Lon!.Value,c.Center[0],c.Center[1],out double lat,out double lon);
                var local=Relief.Local(target.Lat!.Value,target.Lon!.Value,lat,lon);
                if(local==null)continue;
                var (east,north)=local.Value;
                double dx=Math.Max(0,Math.Abs(east)-half),dy=Math.Max(0,Math.Abs(north)-half);
                if(dx*dx+dy*dy>=c.RadiusM*c.RadiusM)continue;
                yield return c with { Key=layer.Id+"@"+layer.Version+"/"+c.Key,
                    ElevationM=targets[layer.Id+"/"+c.Key],DeltaM=null,
                    Center=[Math.Round(east,5),Math.Round(north,5)] };
            }
        }
    }
}
