using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

sealed partial class Mesh
{
    // Accuracy of the polygonal approximation on a principal circle, independent
    // of measured size uncertainty. Calculate in doubles before projecting to glTF.
    internal const double ChordTolerance = .0001;

    internal static int Sections(double[] body)
    {
        double radius = Math.Max(body[3], Math.Max(body[4], body[5]));
        double step = Math.Acos(Math.Clamp(1 - ChordTolerance / radius, 0, 1));
        return Math.Max(16, 4 * (int)Math.Ceiling(Math.PI / (4 * step)));
    }

    public static int TrianglesFor(Part part) =>
        part.Surface?.Indices.Length / 3 ?? part.Ellipsoids?.Sum(body => {
            int n = Sections(body);
            return n * (n - 2);
        }) ?? 12;

    void Ellipsoid(double[] body, Vector3 origin, Matrix4x4 turn, Vector3 color)
    {
        int n = Sections(body), half = n / 2, start = Vertices;
        void At(double x, double y, double z)
        {
            var v = new Vector3((float)(body[0]+x*body[3]), (float)(body[2]+z*body[5]), -(float)(body[1]+y*body[4]));
            Vertex(origin + Vector3.Transform(v, turn), color);
        }
        At(0,0,-1);
        for (int j = 1; j < half; j++)
        {
            var (s,c) = Math.SinCos(j * Math.PI / half - Math.PI / 2);
            for (int i=0; i<n; i++)
            {
                var (y,x) = Math.SinCos(i * 2 * Math.PI / n);
                At(c*x,c*y,s);
            }
        }
        int pole = Vertices;
        At(0,0,1);
        for (int i = 0; i < n; i++)
        {
            int next = (i+1)%n;
            Triangle(start, start+1+next, start+1+i);
            for (int k = start+1; k < pole-n; k += n)
                Quad(k+i, k+next, k+n+next, k+n+i);
            Triangle(pole, pole-n+i, pole-n+next);
        }
    }

    record FinishRange(string Kind, int Start, int Count, int First, int Length, Matrix4x4 Inverse, Vector3 Pivot);
    readonly List<FinishRange> finishes = [];

    // Assign UVs in the part's own unrotated metre frame. Split hard edges in
    // the authored mesh so each planar face can have its own projection.
    Vector2[] TextureCoordinates(Vector3[] normals)
    {
        var uv = new Vector2[Vertices];
        foreach (var range in finishes)
        for (int i = range.Start; i < range.Start + range.Count; i++)
        {
            var p = Vector3.Transform(positions[i] - range.Pivot, range.Inverse);
            var n = Vector3.Abs(Vector3.Transform(normals[i], range.Inverse));
            Vector2 st = n.Y >= n.Z && n.Y >= n.X ? new(p.X,p.Z) :
                n.X >= n.Z ? new(-p.Z,-p.Y) : new(p.X,-p.Y);
            uv[i] = st / Finishes.TileMetres;
        }
        return uv;
    }

    public byte[] Glb(Recipe r)
    {
        var normals = Normals();
        int stride = Vertices * 12, ib = triangles.Count * 4, nb = 3 * stride + ib;
        object View(int offset, int bytes, int target = 34962) => new { buffer = 0, byteOffset = offset, byteLength = bytes, target };
        object V(int id) => new { bufferView = id, componentType = 5126, count = Vertices, type = "VEC3" };
        float[] Vec(Vector3 v) => [v.X, v.Y, v.Z];
        List<object> views = [View(0,stride),View(stride,stride),View(2*stride,stride),View(3*stride,ib,34963)];
        List<object> accessors = [
            new {bufferView=0,componentType=5126,count=Vertices,type="VEC3",min=Vec(Min),max=Vec(Max)}, V(1), V(2)];
        List<object> primitives = [], materials = [], images = [], textures = [];
        List<byte[]> pngs = [];
        Vector2[]? uv = null;
        int[]? grouped = null;
        var batches = new Dictionary<string,List<(int First, int Count)>>();
        void Batch(string name, int first, int count)
        {
            if (count == 0) return;
            if (!batches.TryGetValue(name, out var list)) batches[name] = list = [];
            list.Add((first,count));
        }
        int cursor = 0;
        foreach (var item in finishes)
        {
            Batch("",cursor,item.First-cursor);
            Batch(item.Kind,item.First,item.Length);
            cursor = item.First + item.Length;
        }
        Batch("",cursor,triangles.Count-cursor);
        if (finishes.Count > 0)
        {
            uv = TextureCoordinates(normals);
            grouped = new int[triangles.Count];
            views.Add(View(nb,Vertices*8));
            nb += Vertices * 8;
            accessors.Add(new {bufferView=4,componentType=5126,count=Vertices,type="VEC2"});
        }
        cursor = 0;
        foreach (var (type, ranges) in batches)
        {
            int first = cursor;
            foreach (var item in ranges)
            {
                if (grouped != null) triangles.CopyTo(item.First,grouped,cursor,item.Count);
                cursor += item.Count;
            }
            int index = accessors.Count;
            accessors.Add(new {bufferView=3,byteOffset=first*4,componentType=5125,count=cursor-first,type="SCALAR"});
            var attributes = new Dictionary<string,int> { ["POSITION"]=0, ["NORMAL"]=1, ["COLOR_0"]=2 };
            primitives.Add(new { attributes, indices=index, material=materials.Count });
            if (type.Length == 0)
            {
                materials.Add(new { doubleSided=true, pbrMetallicRoughness=new { metallicFactor=0, roughnessFactor=1 } });
                continue;
            }
            attributes["TEXCOORD_0"] = 3;
            var pixels = Finishes.Get(type);
            pngs.Add(pixels);
            materials.Add(new { name=type, doubleSided=true, pbrMetallicRoughness=new {
                baseColorTexture=new { index=textures.Count }, metallicFactor=0, roughnessFactor=.86 } });
            textures.Add(new { source=images.Count });
            images.Add(new { bufferView=views.Count, mimeType="image/png", name=type });
            views.Add(new { buffer=0, byteOffset=nb, byteLength=pixels.Length });
            nb += (pixels.Length+3)&~3;
        }
        // glTF reorders primitives by finish. Keep a face-to-source map in
        // the exported order so a renderer can distinguish observed surfaces.
        var countSources = r.SourceCounter();
        var coverage = r.Parts?.GroupBy(p => p.Finish ?? "").SelectMany(group => group.Select(p => new {
            key=p.Key, detail=p.Detail, views=countSources(p), triangles=TrianglesFor(p)
        })).ToArray();
        if (coverage != null && coverage.Sum(range => range.triangles) != Faces)
            throw new InvalidDataException("Part ranges differ from exported geometry");
        var doc = new
        {
            asset = new { version = "2.0", generator = "Earth Assets" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            nodes = new[]{new {name=r.Id,mesh=0,extras=new {
                id=r.Id,version=r.Version,unit="m",kind=r.Kind,lat=r.Lat,lon=r.Lon,km=r.Km,tile=r.Tile,coverage,
                ground=GroundField?.Stats(r),
                axes=r.Kind=="planet"?"ECEF X,Z,-Y":"east,up,south",source=r.Source,sourceUrl=r.SourceUrl,license=r.License}}},
            meshes = new[] { new { primitives } }, materials,
            images = images.Count > 0 ? images : null, textures = textures.Count > 0 ? textures : null,
            buffers = new[] { new { byteLength = nb } }, bufferViews = views, accessors
        };
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException();
        var json = JsonSerializer.SerializeToUtf8Bytes(doc, new JsonSerializerOptions{DefaultIgnoreCondition=JsonIgnoreCondition.WhenWritingNull});
        int padded = (json.Length + 3) & ~3, total = 28 + padded + nb;
        using var stream = new MemoryStream(total); using var file = new BinaryWriter(stream);
        file.Write(0x46546C67); file.Write(2); file.Write(total);
        file.Write(padded); file.Write(0x4E4F534A); file.Write(json);
        for (int i = json.Length; i < padded; i++) file.Write((byte)0x20);
        file.Write(nb); file.Write(0x004E4942);
        file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(positions)));
        file.Write(MemoryMarshal.AsBytes(normals.AsSpan()));
        file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(colors)));
        file.Write(MemoryMarshal.AsBytes(grouped == null ? CollectionsMarshal.AsSpan(triangles) : grouped.AsSpan()));
        if (uv != null) file.Write(MemoryMarshal.AsBytes(uv.AsSpan()));
        foreach (var png in pngs)
        {
            file.Write(png);
            while (stream.Position % 4 != 0) file.Write((byte)0);
        }
        if (stream.Length != total) throw new InvalidDataException("Unexpected GLB size");
        return stream.GetBuffer();
    }
}
