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

    const int W = Preview.Width, H = Preview.Height, Pitch = W+1;
    static readonly int[] Step = [1,Pitch,-1,-Pitch];

    public static object Project(Recipe source,string? key)
    {
        if(source.Kind!="building") throw new RecipeError("invalid_kind","/kind","Choose a building for outlines.");
        if(key!=null)
        {
            var match=source.Parts!.SingleOrDefault(p=>p.Key==key);
            if(match==null) throw new RecipeError("unknown_part","/part","Unknown part key.");
            source=source with {Parts=[match],History=null};
        }
        var mesh=Translation.Prepare(source);
        var samples=new int[W*H*4];
        Preview.Raster(mesh,source,samples);
        var parts=source.Parts!;
        var owners=new int[W*H];
        for(int i=0;i<owners.Length;i++)
        {
            int k=(i/W)*4*W+(i%W)*2;
            int a=samples[k],b=samples[k+1],c=samples[k+W*2],d=samples[k+W*2+1];
            owners[i]=a==b||a==c||a==d?a:b==c||b==d?b:c==d?c:a;
        }
        var edges=parts.Select(p=>new Dictionary<int,byte>()).ToArray();
        int total=0;
        void Add(int item,int pt,int direction)
        {
            if(++total>700000)throw new RecipeError("invalid_geometry","/parts","Too many visible contours. Isolate one part.");
            var map=edges[item-1];
            map[pt]=(byte)(map.GetValueOrDefault(pt)|(1<<direction));
        }
        for(int y=0;y<H;y++)for(int x=0;x<W;x++)
        {
            int i=y*W+x,id=owners[i],p=y*Pitch+x;
            if(id==0)continue;
            if(y==0||owners[i-W]!=id)Add(id,p,0);
            if(x==W-1||owners[i+1]!=id)Add(id,p+1,1);
            if(y==H-1||owners[i+W]!=id)Add(id,p+Pitch+1,2);
            if(x==0||owners[i-1]!=id)Add(id,p+Pitch,3);
        }
        var result=new List<object>();
        for(int i=0;i<parts.Length;i++)
        {
            var part=parts[i];
            var paths=Trace(edges[i]);
            result.Add(new {
                index=i,part.Key,part.Detail,part.Center,part.Yaw,visible=paths.Count>0,
                basis=part.Detail==0?"inferred":part.Detail==1?"observed-outline":part.Evidence!.Length>1?"multiple-views":"single-view",
                projectionSource="model",paths,observations=part.Evidence??[]
            });
        }
        var tokens=parts.SelectMany(p=>p.Evidence??[]).Select(o=>o.View).ToHashSet();
        return new {
            modelId=source.Id,source.Version,width=W,height=H,origin="top-left",units="px",
            projection="preview-orthographic",closed=true,fillRule="even-odd",isolated=key!=null,
            captures=source.Captures?.Where(c=>tokens.Contains(c.View)).ToArray()??[],
            parts=result
        };
    }

    static List<int[]> Trace(Dictionary<int,byte> map)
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
                if(p==start || d!=next) {line.Add(p%Pitch);line.Add(p/Pitch);}
                map[p]=(byte)(mask&~(1<<next));
                d=next;
                p+=Step[d];
            }while(p!=start);
            paths.Add(line.ToArray());
        }
        return paths;
    }
}
