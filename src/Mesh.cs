using System.Buffers.Binary;
using System.IO.Compression;
using System.Numerics;

sealed partial class Mesh
{
    readonly List<Vector3> positions = new(), colors = new();
    readonly List<int> triangles = new();
    public int Vertices => positions.Count;
    public int Faces => triangles.Count / 3;
    public Vector3 Min => positions.Aggregate(Vector3.Min);
    public Vector3 Max => positions.Aggregate(Vector3.Max);
    public IReadOnlyList<Vector3> Positions => positions;
    internal IReadOnlyList<Vector3> Colors => colors;
    internal IReadOnlyList<int> Indices => triangles;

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

    internal TerrainSurface? GroundField {get; private set;}
    internal static GroundCatalog RegisteredGround {get; set;} = new([]);
    internal static TerrainSurface Field(Recipe r, GroundCatalog? catalog=null) =>
        new(r,world.Value,korea.Value,catalog??RegisteredGround);

    void Surface(Recipe r)
    {
        if (r.Tile is [int col, int row]) { GlobeTile(col,row); return; }
        if(r.Kind=="terrain")
        {
            GroundField=Field(r);
            int pitch=GroundField.East.Length,rows=GroundField.South.Length;
            int length=pitch*rows;
            positions.EnsureCapacity(length); colors.EnsureCapacity(length);
            triangles.EnsureCapacity((pitch-1)*(rows-1)*6);
            int index=0;
            foreach(float z in GroundField.South)foreach(float x in GroundField.East)
            {
                float y=GroundField.Heights[index++];
                Vertex(new Vector3(x,y,z),Tint(y));
            }
            for (int j=0;j<rows-1;j++)for(int i=0;i<pitch-1;i++)
            {
                int k=j*pitch+i; Quad(k,k+pitch,k+pitch+1,k+1);
            }
            return;
        }
        int n=r.Segments;
        int count=2+n*(n/2-1);
        double[] data=new double[count*4];
        if(Relief.EarthVertices(world.Value,korea.Value,n,data,count)!=count)throw new InvalidDataException("Invalid grid size");
        positions.EnsureCapacity(count); colors.EnsureCapacity(count); triangles.EnsureCapacity(count*6);
        for (int p = 0; p < data.Length; p += 4) Vertex(new Vector3((float)data[p], (float)data[p + 1], (float)data[p + 2]), Tint(data[p + 3]));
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
        for (int partIndex = 0; partIndex < recipe.Parts!.Length; partIndex++)
        {
            var part = recipe.Parts[partIndex];
            var color = Linear(part.Color == null ? 0xd8d2c4 : Convert.ToInt32(part.Color[1..], 16));
            var center = Point(part.Center);
            var turn = Matrix4x4.CreateRotationY((float)((part.Yaw % 360) * Math.PI / 180));
            if (part.Finish != null)
                finishes.Add(new FinishRange(part.Finish, Vertices, part.Surface?.Vertices.Length / 3 ?? 24,
                    triangles.Count, part.Surface?.Indices.Length ?? 36, Matrix4x4.Transpose(turn), center));
            if (part.Ellipsoids is { } bodies)
            {
                foreach (var body in bodies) Ellipsoid(body, center, turn, color);
                continue;
            }
            if (part.Surface is { } s)
            {
                int start = Vertices;
                for (int j = 0; j < s.Vertices.Length; j += 3)
                {
                    var v = new Vector3((float)s.Vertices[j], (float)s.Vertices[j+2], -(float)s.Vertices[j+1]);
                    Vertex(center + Vector3.Transform(v, turn), color);
                }
                for (int j = 0; j < s.Indices.Length; j += 3)
                {
                    int a = start + s.Indices[j], b = start + s.Indices[j+1], c = start + s.Indices[j+2];
                    var normal = Vector3.Cross(positions[b]-positions[a], positions[c]-positions[a]);
                    if (!(normal.LengthSquared() > 0) || !float.IsFinite(normal.LengthSquared()))
                        throw new RecipeError("invalid_geometry", $"/parts/{partIndex}/surface/indices/{j}", "Collapsed surface triangle.");
                    Triangle(a,b,c);
                }
                continue;
            }
            var size = Point(part.Size!);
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
                foreach (var i in side) Vertex(vertices[i], color);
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
            if (d.Length() < .001f) throw new RecipeError("invalid_geometry", $"/points/{i + 1}", "Consecutive road points need at least 1 mm of horizontal separation.");
            return Vector3.Normalize(Vector3.Cross(d, Vector3.UnitY));
        }
        for (int i = 0; i < p.Length; i++)
        {
            var a = Normal(Math.Max(0, i - 1)); var b = Normal(Math.Min(p.Length - 2, i));
            if (Vector3.Dot(a, b) < -.95f) throw new RecipeError("invalid_geometry", $"/points/{i}", "Split a road that doubles back into separate segments.");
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

    Vector3[]? checkedNormals;
    public Vector3[] Normals()
    {
        if (checkedNormals is not null) return checkedNormals;
        var normals = new Vector3[Vertices];
        for (int i = 0; i < triangles.Count; i += 3)
        {
            int a = triangles[i], b = triangles[i + 1], c = triangles[i + 2];
            var face = Vector3.Cross(positions[b] - positions[a], positions[c] - positions[a]);
            if (!(face.LengthSquared() > 0) || !float.IsFinite(face.LengthSquared())) throw new InvalidDataException("Degenerate triangle");
            normals[a] += face; normals[b] += face; normals[c] += face;
        }
        for (int i = 0; i < Vertices; i++)
        {
            if (!(normals[i].LengthSquared() > 0) || !float.IsFinite(normals[i].LengthSquared())) throw new InvalidDataException("Invalid normal");
            normals[i] = Vector3.Normalize(normals[i]);
        }
        return checkedNormals = normals;
    }

    // Stream OBJ instead of keeping a second large text copy of the planet in memory.
    public async Task WriteObj(Stream output, Recipe r, CancellationToken ct)
    {
        Normals();
        await using var writer = new StreamWriter(output, new System.Text.UTF8Encoding(false), 65536, leaveOpen: true);
        await writer.WriteLineAsync("# Earth Assets | metres | right-handed | Y up");
        await writer.WriteLineAsync($"o {r.Id}");
        foreach (var p in positions)
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(FormattableString.Invariant($"v {p.X:R} {p.Y:R} {p.Z:R}"));
        }
        await writer.WriteLineAsync("s 1");
        for (int i = 0; i < triangles.Count; i += 3)
        {
            ct.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(FormattableString.Invariant($"f {triangles[i] + 1} {triangles[i + 1] + 1} {triangles[i + 2] + 1}"));
        }
    }
}
