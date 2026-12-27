using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text.Json;

record Part(double[] Center, double[] Size, double Yaw = 0);
record Recipe(string Id, string Kind, int Version, string Title, string Unit, string Source,
    string SourceUrl, string License, double? Lat = null, double? Lon = null, int Segments = 0,
    double? Km = null, string? Scope = null, Part[]? Parts = null, double[][]? Points = null, double? Width = null, string? Title_en = null)
{
    public void Check()
    {
        bool Vec(double[]? a) => a is { Length: 3 } && a.All(x => double.IsFinite(x) && Math.Abs(x) <= 1000000);
        if (Id is null || !System.Text.RegularExpressions.Regex.IsMatch(Id, @"\A[a-z0-9][a-z0-9-]{0,63}\z") ||
           Version < 1 || Unit != "m" || string.IsNullOrWhiteSpace(Title) || string.IsNullOrWhiteSpace(Source) ||
           string.IsNullOrWhiteSpace(License) || !Uri.TryCreate(SourceUrl, UriKind.Absolute, out var link) || link.Scheme != "https")
            throw new InvalidDataException("Invalid id, version, unit, source or rights");
        if (Kind != "planet" && !(Lat is >= -90 and <= 90 && Lon is >= -180 and <= 180))
            throw new InvalidDataException("Invalid geographic anchor");
        bool valid = Kind switch
        {
            "planet" => Segments is 360 or 1080 or 2160,
            "terrain" => Km is > 0 and <= 1000,
            "building" => (Scope is "exterior" or "shared") && Parts is { Length: > 0 and <= 2048 }
                && Parts.All(p => Vec(p.Center) && Vec(p.Size) && p.Size.All(d => d > 0) && double.IsFinite(p.Yaw)),
            "road" => Width is > 0 and <= 500 && Points is { Length: >= 2 and <= 16384 } && Points.All(Vec),
            _ => false
        };
        if (!valid) throw new InvalidDataException("Invalid geometry or unsupported kind: " + Id);
    }
}

sealed class Mesh
{
    readonly List<Vector3> positions = new(), colors = new();
    readonly List<int> triangles = new();
    public int Vertices => positions.Count;
    public int Faces => triangles.Count / 3;
    public Vector3 Min => positions.Aggregate(Vector3.Min);
    public Vector3 Max => positions.Aggregate(Vector3.Max);
    public IReadOnlyList<Vector3> Positions => positions;

    static short[] Grid(string name, int width, int height, int rows)
    {
        var values = new short[width * height];
        for (int y = 0; y < height; y += rows)
        {
            using var input = File.OpenRead(Path.Combine("grids", $"{name}-{y / rows}.bin"));
            using var decoded = new GZipStream(input, CompressionMode.Decompress);
            var bytes = new byte[Math.Min(rows, height - y) * width * 2];
            decoded.ReadExactly(bytes);
            if (decoded.ReadByte() != -1) throw new InvalidDataException("Wrong grid dimensions");
            int value = 0;
            for (int i = 0; i < bytes.Length / 2; i++)
            {
                if (i % width == 0) value = 0;
                value += BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i * 2, 2));
                if (value < -12000 || value > 9000) throw new InvalidDataException("Invalid elevation");
                values[y * width + i] = (short)value;
            }
        }
        return values;
    }

    static readonly Lazy<short[]> world = new(() => Grid("world", 2160, 1081, 136));
    static readonly Lazy<short[]> korea = new(() => Grid("korea", 600, 600, 300));
    static Vector3 Linear(int rgb)
    {
        float F(int x) { float v = (x & 255) / 255f; return v <= .04045f ? v / 12.92f : MathF.Pow((v + .055f) / 1.055f, 2.4f); }
        return new Vector3(F(rgb >> 16), F(rgb >> 8), F(rgb));
    }
    static readonly (int H, Vector3 C)[] ramp = [
        (-11000,Linear(0x102845)),(-4600,Linear(0x194c75)),(-1000,Linear(0x236e88)),
        (-1,Linear(0x47a6b5)),(0,Linear(0x97bc83)),(400,Linear(0x68966c)),(1100,Linear(0xb2b879)),
        (1950,Linear(0xe2c595)),(3100,Linear(0xb69077)),(4500,Linear(0xc1aca0)),(5900,Linear(0xf1f5f6))];
    static Vector3 Tint(double h)
    {
        int k = 1; while (k < ramp.Length - 1 && h > ramp[k].H) k++;
        var (lo, a) = ramp[k - 1]; var (hi, b) = ramp[k];
        return Vector3.Lerp(a, b, (float)Math.Clamp((h - lo) / (hi - lo), 0, 1));
    }
    static Vector3 Point(double[] enu) => new((float)enu[0], (float)enu[2], -(float)enu[1]);
    void Vertex(Vector3 v, Vector3 color) { positions.Add(v); colors.Add(color); }
    void Triangle(int a, int b, int c) { triangles.Add(a); triangles.Add(b); triangles.Add(c); }
    void Quad(int a, int b, int c, int d) { Triangle(a, b, d); Triangle(d, b, c); }

    void Surface(Recipe r)
    {
        bool global = r.Kind == "planet";
        var spacing = r.Lat is >= 29 and <= 43 && r.Lon is >= 121 and <= 135 ? 1.6 : 10;
        int n = global ? r.Segments : Math.Clamp((int)Math.Ceiling(r.Km!.Value / spacing / 2) * 2, 24, 320);
        int count = global ? 2 + n * (n / 2 - 1) : (n + 1) * (n + 1);
        double[] data = new double[count * 4];
        int written = global ? Relief.EarthVertices(world.Value, korea.Value, n, data, count) :
            Relief.RegionVertices(world.Value, korea.Value, n, r.Lat!.Value, r.Lon!.Value, r.Km!.Value, data, count);
        if (written != count) throw new InvalidDataException("Invalid grid size");
        positions.EnsureCapacity(count); colors.EnsureCapacity(count); triangles.EnsureCapacity(count * 6);
        for (int p = 0; p < data.Length; p += 4) Vertex(new Vector3((float)data[p], (float)data[p + 1], (float)data[p + 2]), Tint(data[p + 3]));
        if (!global)
        {
            for (int j = 0; j < n; j++) for (int i = 0; i < n; i++)
            {
                int k = j * (n + 1) + i; Quad(k, k + n + 1, k + n + 2, k + 1);
            }
            return;
        }
        for (int i = 0; i < n; i++)
        {
            int next = (i + 1) % n;
            Triangle(0, 1 + i, 1 + next);
            for (int j = 0; j < n / 2 - 2; j++)
            {
                int l = 1 + j * n + i, rit = 1 + j * n + next;
                Quad(l, l + n, rit + n, rit);
            }
            int end = count - 1 - n;
            Triangle(end + i, count - 1, end + next);
        }
    }

    void Buildings(Recipe recipe)
    {
        foreach (var part in recipe.Parts!)
        {
            var size = Point(part.Size); var center = Point(part.Center);
            var turn = Matrix4x4.CreateRotationY((float)(part.Yaw * Math.PI / 180));
            var vertices = new Vector3[8];
            for (int i = 0; i < 8; i++)
            {
                var pt = new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1);
                vertices[i] = center + Vector3.Transform(Vector3.Abs(size) * pt * .5f, turn);
            }
            int[][] sides = [[0, 2, 3, 1], [4, 5, 7, 6], [0, 4, 6, 2], [1, 3, 7, 5], [0, 1, 5, 4], [2, 6, 7, 3]];
            foreach (var side in sides)
            {
                int k = Vertices;
                foreach (var i in side) Vertex(vertices[i], Linear(0xd8d2c4));
                Quad(k, k + 1, k + 2, k + 3);
            }
        }
    }

    void Roads(Recipe r)
    {
        Vector3[] p = r.Points!.Select(Point).ToArray();
        Vector3 Normal(int i)
        {
            var d = p[i + 1] - p[i]; d.Y = 0;
            if (d.Length() < .001f) throw new InvalidDataException("Repeated road point");
            return Vector3.Normalize(Vector3.Cross(d, Vector3.UnitY));
        }
        for (int i = 0; i < p.Length; i++)
        {
            var a = Normal(Math.Max(0, i - 1)); var b = Normal(Math.Min(p.Length - 2, i));
            if (Vector3.Dot(a, b) < -.95f) throw new InvalidDataException("Road doubles back");
            var m = Vector3.Normalize(a + b);
            var side = m * (float)(r.Width!.Value * .5) / Vector3.Dot(m, a);
            int k = Vertices;
            Vertex(p[i] - side, Linear(0x77808b)); Vertex(p[i] + side, Linear(0x77808b));
            if (i != 0) Quad(k - 2, k - 1, k + 1, k);
        }
    }
    public static Mesh Create(Recipe r)
    {
        r.Check();
        var m = new Mesh();
        switch (r.Kind)
        {
            case "building": m.Buildings(r); break;
            case "road": m.Roads(r); break;
            default: m.Surface(r); break;
        }
        return m;
    }

    public byte[] Glb(Recipe r)
    {
        var normals = new Vector3[Vertices];
        for (int i = 0; i < triangles.Count; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            var face = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            if (!(face.LengthSquared() > 0)) throw new InvalidDataException("Degenerate triangle");
            normals[a] += face; normals[b] += face; normals[c] += face;
        }
        for (int i = 0; i < Vertices; i++)
        {
            if (!(normals[i].LengthSquared() > 0)) throw new InvalidDataException("Invalid normal");
            normals[i] = Vector3.Normalize(normals[i]);
        }
        int stride = Vertices * 12, ib = triangles.Count * 4, nb = 3 * stride + ib;
        object View(int offset, int bytes, int target = 34962) => new { buffer = 0, byteOffset = offset, byteLength = bytes, target };
        object V(int id) => new { bufferView = id, componentType = 5126, count = Vertices, type = "VEC3" };
        float[] Vec(Vector3 v) => [v.X, v.Y, v.Z];
        var doc = new
        {
            asset = new { version = "2.0", generator = "Earth Assets" },
            scene = 0,
            scenes = new[] { new { nodes = new[] { 0 } } },
            nodes = new[]{new {name=r.Id,mesh=0,extras=new {
             id=r.Id,version=r.Version,unit="m",kind=r.Kind,lat=r.Lat,lon=r.Lon,km=r.Km,
             axes=r.Kind=="planet"?"ECEF X,Z,-Y":"east,up,south",source=r.Source,sourceUrl=r.SourceUrl,license=r.License}}},
            meshes = new[] { new { primitives = new[] { new { attributes = new { POSITION = 0, NORMAL = 1, COLOR_0 = 2 }, indices = 3, material = 0 } } } },
            materials = new[] { new { doubleSided = true, pbrMetallicRoughness = new { metallicFactor = 0, roughnessFactor = 1 } } },
            buffers = new[] { new { byteLength = nb } },
            bufferViews = new[] { View(0, stride), View(stride, stride), View(2 * stride, stride), View(3 * stride, ib, 34963) },
            accessors = new object[]{
             new {bufferView=0,componentType=5126,count=Vertices,type="VEC3",min=Vec(Min),max=Vec(Max)},
             V(1),V(2),new {bufferView=3,componentType=5125,count=triangles.Count,type="SCALAR"}}
        };
        if (!BitConverter.IsLittleEndian) throw new PlatformNotSupportedException();
        var json = JsonSerializer.SerializeToUtf8Bytes(doc);
        int padded = (json.Length + 3) & ~3, total = 28 + padded + nb;
        using var stream = new MemoryStream(total); using var file = new BinaryWriter(stream);
        file.Write(0x46546C67); file.Write(2); file.Write(total);
        file.Write(padded); file.Write(0x4E4F534A); file.Write(json);
        for (int i = json.Length; i < padded; i++) file.Write((byte)0x20);
        file.Write(nb); file.Write(0x004E4942);
        file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(positions)));
        file.Write(MemoryMarshal.AsBytes(normals.AsSpan()));
        file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(colors)));
        file.Write(MemoryMarshal.AsBytes(CollectionsMarshal.AsSpan(triangles)));
        return stream.GetBuffer();
    }
}
