using System.Numerics;

// Only named, bounded outputs are accepted. The raster and contours use the same frame.
readonly record struct PreviewOptions(bool Compact = false, bool? Front = null)
{
    public int Width => Compact ? 1280 : 4000;
    public int Height => Width * 7 / 10;
    public bool IsFront(Recipe recipe) => Front ?? (!Compact && recipe.Scope=="shared");
    public object Dimensions => new { width=Width, height=Height };

    internal static PreviewOptions FromQuery(IQueryCollection query)
    {
        string Read(string key, params string[] choices)
        {
            if (!query.TryGetValue(key, out var values)) return choices[0];
            if (values.Count == 1 && choices.Contains(values[0])) return values[0]!;
            throw new RecipeError("invalid_recipe", "/" + key, $"Supply one of {string.Join(", ",choices)} exactly once.");
        }
        return new(Read("resolution","full","compact")=="compact",
            Read("view","auto","oblique","front") switch { "oblique"=>false, "front"=>true, _=>null });
    }
}

// Offline pixels only. Never embed the model, source images or camera metadata.
static class Preview
{
    const int BandRows = 64;
    // Keep the existing absolute overdraw ceiling even for the larger frame.
    const long PixelBudget = 512L * (1280 * 2) * (896 * 2);
    static readonly Vector3 Paper = new(.89f,.875f,.84f);

    public static byte[] Render(Mesh mesh, Recipe recipe, PreviewOptions options = default,
        CancellationToken ct = default) => Raster(mesh,recipe,options,null,ct);

    internal static byte[] Raster(Mesh mesh, Recipe recipe, PreviewOptions options, int[]? owners,
        CancellationToken ct = default)
    {
        int width = options.Width, height = options.Height;
        int w = width * 2, h = height * 2;
        // Use the first part's frame so georeferencing the model preserves the local view.
        float yaw = (float)(((recipe.Parts?.FirstOrDefault()?.Yaw ?? 0) % 360) * Math.PI/180);
        var turn = Matrix4x4.CreateRotationY(yaw);
        bool front=options.IsFront(recipe);
        var eye = Vector3.Transform(front ? Vector3.UnitZ : Vector3.Normalize(new Vector3(.43f,.86f,1)),turn);
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY,eye));
        var up = Vector3.Cross(eye,right);
        var sun = Vector3.Transform(Vector3.Normalize(new Vector3(-.58f,1,.43f)),turn);
        var xy = new Vector3[mesh.Vertices];
        var shaded = owners == null ? new Vector3[mesh.Vertices] : [];
        var normal = owners == null ? mesh.Normals() : null;
        var lo = new Vector3(float.PositiveInfinity);
        var hi = new Vector3(float.NegativeInfinity);
        for (int i=0; i<xy.Length; i++)
        {
            var pos = mesh.Positions[i];
            xy[i] = new(Vector3.Dot(pos,right),-Vector3.Dot(pos,up),Vector3.Dot(pos,eye));
            lo = Vector3.Min(xy[i],lo);
            hi = Vector3.Max(xy[i],hi);
            if (normal != null)
            {
                float light = .55f + .62f * Math.Max(0,Vector3.Dot(normal[i],sun));
                shaded[i] = mesh.Colors[i]*light;
            }
        }
        var mid = (hi+lo)*.5f;
        float scale = .93f*Math.Min(w/(hi.X-lo.X),h/(hi.Y-lo.Y));
        if (!float.IsFinite(scale)) throw new RecipeError("invalid_geometry","", "Preview bounds are too small.");
        // Sample the centre of each subpixel. Preserve the old sample origin
        // for clients explicitly requesting the original compact projection.
        float offset = options.Compact && !front ? 0 : .5f;
        var origin = new Vector3(w*.5f-offset,h*.5f-offset,0);
        for (int i=0; i<xy.Length; i++)
            xy[i] = (xy[i]-mid)*scale + origin;

        // Remember each triangle's vertical extent once. A tall triangle still uses a
        // single entry. Traverse in source order in every band to preserve depth ties.
        var indices=mesh.Indices;
        var spans=new (ushort Top, ushort Bottom)[mesh.Faces];
        for (int i=0; i<indices.Count; i+=3)
        {
            float a=xy[indices[i]].Y, b=xy[indices[i+1]].Y, c=xy[indices[i+2]].Y;
            spans[i/3]=((ushort)Math.Clamp(MathF.Ceiling(Math.Min(a,Math.Min(b,c))),0,h),
                (ushort)Math.Clamp(Math.Max(a,Math.Max(b,c)),0,h-1));
        }

        // The depth buffer and all four samples per output pixel are band-local.
        // Resolve as we go. No full-frame 8000 x 5600 sample arrays are retained.
        var depth = new float[w * BandRows * 2];
        var pixels = owners == null ? new Vector3[depth.Length] : [];
        var samples = owners == null ? [] : new int[depth.Length];
        var data = owners == null ? new byte[width*height*3] : [];
        long budget = PixelBudget;
        for (int start=0; start<h; start+=BandRows*2)
        {
            ct.ThrowIfCancellationRequested();
            int stop=Math.Min(start+BandRows*2,h);
            Array.Fill(depth,float.NegativeInfinity);
            if(owners==null)Array.Fill(pixels,Paper);
            else Array.Clear(samples);
            int owner=0,end=0;
            for (int i=0; i<indices.Count; i+=3)
            {
                if(owners!=null && i==end)
                    end+=Mesh.TrianglesFor(recipe.Parts![owner++])*3;
                var span=spans[i/3];
                if(span.Top>=stop || span.Bottom<start) continue;
                int a=indices[i], b=indices[i+1], c=indices[i+2];
                var p=xy[a]; var u=xy[b]-p; var v=xy[c]-p;
                float det = u.X*v.Y-u.Y*v.X;
                if (MathF.Abs(det)<1e-7f) continue;
                int left = Math.Max(0,(int)MathF.Ceiling(Math.Min(p.X,Math.Min(xy[b].X,xy[c].X))));
                int top = Math.Max(start,(int)span.Top);
                int lastX = Math.Min(w-1,(int)Math.Max(p.X,Math.Max(xy[b].X,xy[c].X)));
                int lastY = Math.Min(stop-1,(int)span.Bottom);
                // For long, thin triangles the bounding box can cover thousands
                // of times their area. Intersect the scanline with the two active
                // edges first, keeping a guard sample for floating point rounding.
                var low=p; var middle=xy[b]; var high=xy[c];
                if(low.Y>middle.Y)(low,middle)=(middle,low);
                if(middle.Y>high.Y)(middle,high)=(high,middle);
                if(low.Y>middle.Y)(low,middle)=(middle,low);
                for (int y=top; y<=lastY; y++)
                {
                    int first=left,last=lastX;
                    if (lastX-left>12)
                    {
                        float x0=Edge(low,high,y);
                        float x1=y<middle.Y || middle.Y==high.Y ? Edge(low,middle,y) : Edge(middle,high,y);
                        first=Math.Max(first,(int)MathF.Ceiling(Math.Min(x0,x1))-1);
                        last=Math.Min(last,(int)Math.Max(x0,x1)+1);
                    }
                    budget -= Math.Max(1,last-first+1);
                    if (budget < 0) throw new RecipeError("invalid_geometry","", "Excessive overlapping surfaces in the preview. Split the scene.");
                    for (int x=first; x<=last; x++)
                    {
                        float s=((x-p.X)*v.Y-(y-p.Y)*v.X)/det;
                        float t=((y-p.Y)*u.X-(x-p.X)*u.Y)/det;
                        if (s<0 || t<0 || s+t>1) continue;
                        float z=p.Z+s*u.Z+t*v.Z;
                        int k=(y-start)*w+x;
                        if(z<=depth[k]) continue;
                        depth[k]=z;
                        if(owners!=null){samples[k]=owner; continue;}
                        pixels[k]=shaded[a]*(1-s-t)+shaded[b]*s+shaded[c]*t;
                    }
                }
            }
            for (int y=start; y<stop; y+=2)
            for (int x=0; x<w; x+=2)
            {
                int k=(y-start)*w+x, dst=(y/2)*width+x/2;
                if (owners!=null)
                {
                    int a=samples[k],b=samples[k+1],c=samples[k+w],d=samples[k+w+1];
                    owners[dst]=a==b||a==c||a==d?a:b==c||b==d?b:c==d?c:a;
                    continue;
                }
                var color = (pixels[k]+pixels[k+1]+pixels[k+w]+pixels[k+w+1])*.25f;
                data[dst*3]=Srgb(color.X); data[dst*3+1]=Srgb(color.Y); data[dst*3+2]=Srgb(color.Z);
            }
        }
        return owners==null ? Png.Encode(data,width,height,3) : [];
    }

    static float Edge(Vector3 a,Vector3 b,int y) => a.X+(b.X-a.X)*((y-a.Y)/(b.Y-a.Y));
    static byte Srgb(float v) => (byte)Math.Clamp((int)(255*(v<=.0031308f ? v*12.92f : 1.055f*MathF.Pow(v,1/2.4f)-.055f)+.5f),0,255);
}
