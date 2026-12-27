using System.Numerics;

// Directed boundaries on the same sample grid as the paired PNG. Walk with
// the visible part on the right. Shared vertices use right turns so diagonally
// adjacent islands remain separate. Holes have the opposite winding.
static class Outlines
{
    public static readonly System.Text.Json.JsonSerializerOptions Output = new(System.Text.Json.JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public static object Project(Recipe source, string? key, PreviewOptions options = default,
        CancellationToken ct = default)
    {
        if(source.Kind!="building") throw new RecipeError("invalid_kind","/kind","Choose a building for outlines.");
        if(key!=null)
        {
            var match=source.Parts!.SingleOrDefault(p=>p.Key==key);
            if(match==null) throw new RecipeError("unknown_part","/part","Unknown part key.");
            source=source with {Parts=[match],History=null};
        }
        var mesh=Translation.Prepare(source);
        int W=options.Width, H=options.Height, pitch=W+1;
        int[] step=[1,pitch,-1,-pitch];
        var parts=source.Parts!;
        var owners=new int[W*H];
        Preview.Raster(mesh,source,options,owners,ct);
        var edges=parts.Select(p=>new Dictionary<int,byte>()).ToArray();
        // A contour's unit edges grow with the linear grid size, not with its area.
        int edgeLimit=(int)(700_000L * W / 1280), total=0;
        void Add(int item,int pt,int direction)
        {
            if(++total>edgeLimit)throw new RecipeError("invalid_geometry","/parts","Too many visible contours. Isolate one part.");
            var map=edges[item-1];
            map[pt]=(byte)(map.GetValueOrDefault(pt)|(1<<direction));
        }
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)
        {
            int i=y*W+x,id=owners[i],p=y*pitch+x;
            if(id==0)continue;
            if(y==0||owners[i-W]!=id)Add(id,p,0);
            if(x==W-1||owners[i+1]!=id)Add(id,p+1,1);
            if(y==H-1||owners[i+W]!=id)Add(id,p+pitch+1,2);
            if(x==0||owners[i-1]!=id)Add(id,p+pitch,3);
        }
        var result=new List<object>();
        var count=source.SourceCounter();
        for(int i=0;i<parts.Length;i++)
        {
            var part=parts[i];
            var paths=Trace(edges[i],pitch,step);
            result.Add(new {
                index=i,part.Key,part.Detail,part.Center,part.Yaw,visible=paths.Count>0,
                basis=AgentApi.Basis(part,count(part)),sourceCount=count(part),
                projectionSource="model",paths,observations=part.Evidence??[]
            });
        }
        var tokens=parts.SelectMany(p=>p.Evidence??[]).Select(o=>o.View).ToHashSet();
        return new {
            modelId=source.Id,source.Version,width=W,height=H,origin="top-left",units="px",
            projection="preview-orthographic",view=options.IsFront(source)?"front":"oblique",closed=true,fillRule="even-odd",isolated=key!=null,
            captures=source.Captures?.Where(c=>tokens.Contains(c.View)).ToArray()??[],
            parts=result
        };
    }

    static List<int[]> Trace(Dictionary<int,byte> map,int pitch,int[] step)
    {
        List<int[]> paths=[];
        foreach(var start in map.Keys.ToArray())
        while(map[start]!=0)
        {
            var line=new List<int>();
            int p=start,d=BitOperations.TrailingZeroCount((uint)map[p]);
            do
            {
                int mask=map[p], next=p==start?d:(d+1)%4;
                if((mask&(1<<next))==0)next=d;
                if((mask&(1<<next))==0)next=(d+3)%4;
                if((mask&(1<<next))==0)throw new InvalidDataException("Open contour");
                if(p==start || d!=next) {line.Add(p%pitch);line.Add(p/pitch);}
                map[p]=(byte)(mask&~(1<<next));
                d=next;
                p+=step[d];
            }while(p!=start);
            paths.Add(line.ToArray());
        }
        return paths;
    }
}
