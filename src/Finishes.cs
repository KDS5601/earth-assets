using System.Buffers.Binary;
using System.IO.Compression;

// RGB previews and repeatable grayscale base-color maps. No input images or URIs.
static class Png
{
    static readonly uint[] Table = Enumerable.Range(0,256).Select(i => {
        uint c = (uint)i;
        for (int n = 0; n < 8; n++) c = (c>>1) ^ ((c&1)==0 ? 0u : 0xedb88320u);
        return c;
    }).ToArray();

    public static byte[] Encode(byte[] data, int w, int h, int channels)
    {
        using var result = new MemoryStream();
        result.Write([137,80,78,71,13,10,26,10]);
        void Word(uint v)
        {
            Span<byte> b = stackalloc byte[4];
            BinaryPrimitives.WriteUInt32BigEndian(b,v);
            result.Write(b);
        }
        void Chunk(ReadOnlySpan<byte> name, ReadOnlySpan<byte> bytes)
        {
            Word((uint)bytes.Length);
            result.Write(name);
            result.Write(bytes);
            uint c = uint.MaxValue;
            foreach(byte b in name) c = (c>>8)^Table[(c^b)&255];
            foreach(byte b in bytes) c = (c>>8)^Table[(c^b)&255];
            Word(~c);
        }
        byte[] header = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(header,w);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4),h);
        header[8] = 8;
        header[9] = channels == 3 ? (byte)2 : (byte)0;
        Chunk("IHDR"u8,header);
        using var deflated = new MemoryStream();
        using (var z = new ZLibStream(deflated, CompressionLevel.Fastest,true))
        {
            for (int y=0; y<h; y++)
            {
                z.WriteByte(0);
                z.Write(data, y*w*channels,w*channels);
            }
        }
        Chunk("IDAT"u8,deflated.GetBuffer().AsSpan(0,(int)deflated.Length));
        Chunk("IEND"u8,[]);
        return result.ToArray();
    }
}

static class Finishes
{
    internal const int Resolution = 8192;
    internal const float TileMetres = 4.096f;
    // Only three approved tiles can enter this process-local cache.
    static readonly Lazy<byte[]> Brick = new(() => Bake("brick"));
    static readonly Lazy<byte[]> Timber = new(() => Bake("timber"));
    static readonly Lazy<byte[]> Stone = new(() => Bake("stone"));
    public static byte[] Get(string kind) => kind switch
    {
        "brick" => Brick.Value, "timber" => Timber.Value, "stone" => Stone.Value,
        _ => throw new ArgumentException("Unsupported procedural finish.")
    };

    static byte[] Bake(string type)
    {
        const int n = Resolution;
        var table = new float[256*256];
        var random = new Random(35241);
        for (int i=0; i<table.Length; i++) table[i] = random.NextSingle() * 2 - 1;
        float Noise(int x,int y) => table[((y&255)<<8)+(x&255)];
        byte[] pixels = new byte[n*n];
        bool wood = type == "timber", brick = type == "brick";
        Parallel.For(0,n, new ParallelOptions { MaxDegreeOfParallelism = 6 }, () => new float[n], (y,_,row) => {
            Array.Clear(row);
            // Integer periods make the edges meet when the sampler repeats.
            void Layer(int width, int height, float amp, int salt)
            {
                int v = y/height, count = n/height;
                float t = (y%height)/(float)height;
                t = t*t*(3-2*t);
                float Value(int x) => amp*((1-t)*Noise(x+salt,v+salt) + t*Noise(x+salt,(v+1)%count+salt));
                float a = Value(0);
                for (int x=0; x<n; x+=width)
                {
                    float b = Value(((x+width)%n)/width);
                    float delta = (b-a)/width;
                    for (int k=0; k<width; k++) row[x+k] += a + delta*k;
                    a = b;
                }
            }
            if (wood)
            {
                Layer(128,1024,17,29);
                Layer(16,512,13,147);
                Layer(4,256,11,121);
                Layer(2,32,7,71);
            }
            else
            {
                Layer(512,512,14,0);
                Layer(128,128,10,61);
                Layer(32,32,9,47);
                Layer(8,8,6,97);
                Layer(2,2,5,183);
            }
            for (int x=0; x<n; x++)
            {
                float tone = 232 + row[x];
                if (brick)
                {
                    int course = y/128, u = (x+(course%2)*256)%n;
                    int seam = Math.Min(Math.Min(u%512,511-u%512),Math.Min(y%128,127-y%128));
                    tone += 14 * Noise(u/512,course);
                    if (seam<8) tone = 172+row[x]*.65f;
                    else if (seam<12) tone += 10;
                }
                pixels[y*n+x] = (byte)(Math.Clamp((int)tone,0,255) & 0xfc);
            }
            return row;
        }, _ => { });
        return Png.Encode(pixels,n,n,1);
    }
}
