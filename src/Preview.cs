using System.Numerics;

// Offline image only. Never serialize a model, a camera or provenance into the preview.
static class Preview
{
    internal const int Width = 1280, Height = 896;
    const int W = Width * 2, H = Height * 2;
    static readonly Vector3 Paper = new(.89f,.875f,.84f);

    public static byte[] Render(Mesh mesh, Recipe recipe) => Raster(mesh,recipe,null);

    internal static byte[] Raster(Mesh mesh, Recipe recipe, int[]? owners)
    {
        // Use the first part's frame so turning the whole building on Earth
        // does not change the review angle. Look down the local +north axis.
        float yaw = (float)(((recipe.Parts?.FirstOrDefault()?.Yaw ?? 0) % 360) * Math.PI/180);
        var turn = Matrix4x4.CreateRotationY(yaw);
        var eye = Vector3.Transform(Vector3.Normalize(new Vector3(.43f,.86f,1)),turn);
        var right = Vector3.Normalize(Vector3.Cross(Vector3.UnitY,eye));
        var up = Vector3.Cross(eye,right);
        var sun = Vector3.Transform(Vector3.Normalize(new Vector3(-.58f,1,.43f)),turn);
        var xy = new Vector3[mesh.Vertices];
        var shaded = new Vector3[mesh.Vertices];
        var normal = mesh.Normals();
        var lo = new Vector3(float.PositiveInfinity);
        var hi = new Vector3(float.NegativeInfinity);
        for (int i=0; i<xy.Length; i++)
        {
            var pos = mesh.Positions[i];
            xy[i] = new(Vector3.Dot(pos,right),-Vector3.Dot(pos,up),Vector3.Dot(pos,eye));
            lo = Vector3.Min(xy[i],lo);
            hi = Vector3.Max(xy[i],hi);
            float light = .55f + .62f * Math.Max(0,Vector3.Dot(normal[i],sun));
            shaded[i] = mesh.Colors[i]*light;
        }
        var mid = (hi+lo)*.5f;
        float scale = .93f*Math.Min(W/(hi.X-lo.X),H/(hi.Y-lo.Y));
        if (!float.IsFinite(scale)) throw new RecipeError("invalid_geometry","", "Preview bounds are too small.");
        for (int i=0; i<xy.Length; i++)
            xy[i] = (xy[i]-mid)*scale + new Vector3(W*.5f,H*.5f,0);
        var depth = new float[W*H];
        var pixels = owners==null ? new Vector3[depth.Length] : [];
        Array.Fill(depth,float.NegativeInfinity);
        Array.Fill(pixels,Paper);
        var indices=mesh.Indices;
        int owner=0,end=0;
        long pixelBudget = 512L * W * H;
        for (int i=0; i<indices.Count; i+=3)
        {
            if(owners!=null && i==end)
                end+=Mesh.TrianglesFor(recipe.Parts![owner++])*3;
            int a=indices[i], b=indices[i+1], c=indices[i+2];
            var p=xy[a]; var u=xy[b]-p; var v=xy[c]-p;
            float det = u.X*v.Y-u.Y*v.X;
            if (MathF.Abs(det)<1e-7f) continue;
            int left = Math.Max(0,(int)MathF.Ceiling(Math.Min(p.X,Math.Min(xy[b].X,xy[c].X))));
            int top = Math.Max(0,(int)MathF.Ceiling(Math.Min(p.Y,Math.Min(xy[b].Y,xy[c].Y))));
            int lastX = Math.Min(W-1,(int)Math.Max(p.X,Math.Max(xy[b].X,xy[c].X)));
            int lastY = Math.Min(H-1,(int)Math.Max(p.Y,Math.Max(xy[b].Y,xy[c].Y)));
            pixelBudget -= (long)Math.Max(0,lastX-left+1) * Math.Max(0,lastY-top+1);
            if (pixelBudget < 0) throw new RecipeError("invalid_geometry","", "Excessive overlapping surfaces in the preview. Split the scene.");
            for (int y=top; y<=lastY; y++)
            for (int x=left; x<=lastX; x++)
            {
                float s=((x-p.X)*v.Y-(y-p.Y)*v.X)/det;
                float t=((y-p.Y)*u.X-(x-p.X)*u.Y)/det;
                if (s<0 || t<0 || s+t>1) continue;
                float z=p.Z+s*u.Z+t*v.Z;
                int k=y*W+x;
                if(z<=depth[k]) continue;
                depth[k]=z;
                if(owners!=null){owners[k]=owner; continue;}
                pixels[k]=shaded[a]*(1-s-t)+shaded[b]*s+shaded[c]*t;
            }
        }
        if(owners!=null)return [];
        var data = new byte[Width*Height*3];
        static byte Srgb(float v) => (byte)Math.Clamp((int)(255*(v<=.0031308f ? v*12.92f : 1.055f*MathF.Pow(v,1/2.4f)-.055f)+.5f),0,255);
        for (int y=0; y<Height; y++)
        for (int x=0; x<Width; x++)
        {
            int k = 2*y*W+2*x, dst = 3*(y*Width+x);
            var color = (pixels[k]+pixels[k+1]+pixels[k+W]+pixels[k+W+1])*.25f;
            data[dst]=Srgb(color.X); data[dst+1]=Srgb(color.Y); data[dst+2]=Srgb(color.Z);
        }
        return Png.Encode(data,Width,Height,3);
    }
}
