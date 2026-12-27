using System.Text.Json;

record TerrainQuery(string? ModelId=null,int? BaseVersion=null,JsonElement? Model=null,
    double? Lat=null,double? Lon=null,double? Km=null,double[][]? Points=null);

static class GroundReview
{
    public static object Compare(Recipe before,Recipe after,TerrainSurface? ready=null)
    {
        var original=Mesh.Field(before);
        var candidate=ready??Mesh.Field(after);
        var added=after.Corrections!.Skip(before.Corrections?.Length??0).ToArray();
        var views=(after.Captures??[]).ToDictionary(c=>c.View);
        var related=added.SelectMany(c=>c.Evidence??[]).Select(o=>o.View).ToHashSet();
        var captures=views.Values.Where(c=>related.Contains(c.View)).ToArray();
        return new {
            modelId=after.Id,baseVersion=before.Version,proposedVersion=after.Version,
            reviewRequired=true,autoMerge=false,kind="terrain",after.Lat,after.Lon,after.Km,
            after.Source,after.SourceUrl,after.License,unit="m",ground=candidate.Stats(after),captures,
            missingCaptureTimes=captures.Where(c=>c.CapturedAt==null).Select(c=>c.View).ToArray(),
            edits=added.Select(c=>{
                double x=c.Center[0],y=c.Center[1];
                Relief.offset(after.Lat!.Value,after.Lon!.Value,x,y,out double lat,out double lon);
                double shift=candidate.Height(x,y)-original.Height(x,y);
                var refs=c.Evidence??[];
                return new {
                    operation="corrections",key=c.Key,control=c,lat,lon,
                    previous=original.Probe(x,y),proposed=candidate.Probe(x,y),
                    shiftM=shift,geometryChanged=true,materialChanged=false,
                    newViews=refs.Select(o=>o.View).ToArray(),
                    sourceCount=c.Method=="photo"?refs.Select(o=>Video.Source(o,views)).Distinct().Count():1
                };
            }).ToArray()
        };
    }

    static Recipe Window(double lat,double lon,double km)
    {
        string key=FormattableString.Invariant($"ground-{Math.Round((lat+90)*10000000)}-{Math.Round((lon+180)*10000000)}-{Math.Round(km*1000000)}");
        return new Recipe(key,"terrain",1,"Local terrain","m",
            "NOAA ETOPO 2022 ice surface, 60 arc seconds. Interpolated ground, local estimates require review.",
            "https://doi.org/10.25921/fd45-gt74","NOAA ETOPO 2022, free use and redistribution. Not for legal use.",
            Lat:lat,Lon:lon,Km:km,Grid:Ground.Native);
    }

    public static object Sample(JsonElement input,IReadOnlyDictionary<string,Recipe> registry,string? at)
    {
        var q=AgentApi.Read<TerrainQuery>(input);
        bool coordinates=q.Lat!=null || q.Lon!=null;
        bool registered=q.ModelId!=null || q.BaseVersion!=null;
        if((registered?1:0)+(coordinates?1:0)+(q.Model.HasValue?1:0)!=1)
            throw new RecipeError("invalid_recipe","","Choose a model reference, a terrain recipe, or a WGS84 position.");
        Recipe terrain;
        bool seed=false;
        if(coordinates)
        {
            if(q.Lat is not (>=-90 and <=90))throw new RecipeError("invalid_recipe","/lat","Supply the target latitude.");
            if(q.Lon is not (>=-180 and <=180))throw new RecipeError("invalid_recipe","/lon","Supply the target longitude.");
            terrain=Window(q.Lat.Value,q.Lon.Value,q.Km??.1);
            seed=true;
        }
        else
        {
            if(registered && (q.ModelId==null || q.BaseVersion==null))
                throw new RecipeError("required","/baseVersion","Provide modelId and baseVersion together.");
            var source=q.Model.HasValue?Recipe.Parse(q.Model.Value):AgentApi.Resolve(registry,q.ModelId!,q.BaseVersion!.Value);
            if(source.Kind=="terrain")
            {
                if(q.Km!=null)throw new RecipeError("unexpected_field","/km","Use the terrain model's own extent.");
                terrain=source;
            }
            else if (source.Kind is "building" or "road")
            {
                terrain=Window(source.Lat!.Value,source.Lon!.Value,q.Km??.1);
                seed=true;
            }
            else throw new RecipeError("invalid_kind","/modelId","Use a local model or an explicit WGS84 position.");
        }
        if(seed && registry.TryGetValue(terrain.Id,out var existing))
        {
            if(existing.Kind!="terrain" || existing.Lat!=terrain.Lat || existing.Lon!=terrain.Lon || existing.Km!=terrain.Km)
                throw new RecipeError("revision_conflict","/modelId","Resolve the existing ID or use a different area.");
            terrain=existing;
            seed=false;
        }
        terrain.Check();
        if(at!=null)terrain=Ground.AsOf(terrain,at);
        double half=terrain.Km!.Value*500;
        double[][] points=q.Points??[[0,0]];
        if(points.Length is <1 or >256)throw new RecipeError("invalid_recipe","/points","Use 1–256 local [east,north] pairs.");
        for(int i=0;i<points.Length;i++)
            if(points[i] is not {Length:2} || !points[i].All(d=>double.IsFinite(d)&&Math.Abs(d)<=half))
                throw new RecipeError("invalid_recipe",$"/points/{i}","Point outside this patch.");
        var field=Mesh.Field(terrain);
        return new {
            modelId=terrain.Id,baseVersion=terrain.Version,terrain.Lat,terrain.Lon,terrain.Km,
            unit="m",frame="east-north-up",ground=field.Stats(terrain),
            anchorElevationM=field.Height(0,0),samples=points.Select(p=>field.Probe(p[0],p[1])).ToArray(),
            model=seed?JsonSerializer.SerializeToElement(terrain,Recipe.Options):(JsonElement?)null
        };
    }
}
