using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

// Offline importer for the pinned NOAA ice-surface raster. Only the CLI opens
// the supplied local TIFF. The service never accepts a URL, file or TIFF input.
sealed class WorldGrid
{
    public const int Width=21600, Height=10800, Side=900;
    const string Expected = "9D27D4B8EA8E76977E2988BCA667D7C8FA68B927355FEFFCDDD6B4875A7FD08E";
    const string Root = "grids/relief60";
    public static string FileName(int x, int y) => $"{Root}/{x}-{y}.bin";
    public static void Import(string file)
    {
        if (!BitConverter.IsLittleEndian || new FileInfo(file).Length != 465969062)
            throw new InvalidDataException("Use the pinned ETOPO 2022 60-second surface GeoTIFF on a little-endian machine.");
        using var stream = File.OpenRead(file);
        if (Convert.ToHexString(SHA256.HashData(stream)) != Expected)
            throw new InvalidDataException("The file differs from the documented NOAA raster.");
        stream.Position = 0;
        var header = new byte[32768];
        stream.ReadExactly(header);
        int Field(int tag)
        {
            int start=BitConverter.ToInt32(header,4);
            for (int j=0;j<BitConverter.ToUInt16(header,start);j++)
            {
                int entry = start+2+12*j;
                if (BitConverter.ToUInt16(header,entry)==tag) return BitConverter.ToInt32(header,entry+8);
            }
            throw new InvalidDataException("Missing TIFF field");
        }
        int bytes=Field(325), offsets=Field(324);
        if (Field(256)!=Width || Field(257)!=Height || Field(317)!=3 || Field(259)!=8 || Field(322)!=256 || Field(323)!=256)
            throw new InvalidDataException("Unexpected grid format");
        var grid=new short[Width*Height];
        var chunk=new byte[256*256*4];
        int cols=(Width+255)/256, rows=(Height+255)/256;
        for (int ty=0; ty<rows; ty++) for (int tx=0; tx<cols; tx++)
        {
            int i=ty*cols+tx;
            stream.Position=BitConverter.ToUInt32(header,offsets+4*i);
            byte[] compressed=new byte[BitConverter.ToUInt32(header,bytes+4*i)];
            stream.ReadExactly(compressed);
            using var zip=new ZLibStream(new MemoryStream(compressed),CompressionMode.Decompress);
            zip.ReadExactly(chunk);
            // TIFF predictor 3 accumulates unsigned differences across all four byte planes.
            for(int y=0; y<Math.Min(256,Height-ty*256);y++)
            {
                Span<byte> row=chunk.AsSpan(y*1024,1024);
                for(int k=1;k<1024;k++) row[k]+=row[k-1];
                for(int x=0;x<Math.Min(256,Width-tx*256);x++)
                {
                    int raw=(row[x]<<24)|(row[x+256]<<16)|(row[x+512]<<8)|row[x+768];
                    float z=BitConverter.Int32BitsToSingle(raw);
                    if(!float.IsFinite(z) || z is < -12000 or > 9000) throw new InvalidDataException("Out-of-range relief.");
                    grid[(ty*256+y)*Width+tx*256+x]=(short)MathF.Round(z);
                }
            }
        }
        if (Directory.Exists(Root) && Directory.EnumerateFileSystemEntries(Root).Any())
            throw new IOException("The destination already contains a grid. Use a clean export directory.");
        Directory.CreateDirectory(Root);
        Parallel.For(0,288,new ParallelOptions{MaxDegreeOfParallelism=5}, i=>{
            int x=i%24,y=i/24;
            var patch=new short[Side*Side];
            for(int j=0;j<Side;j++)
            {
                int offset=(y*Side+j)*Width+x*Side;
                patch[j*Side]=grid[offset];
                for(int k=1;k<Side;k++) patch[j*Side+k]=(short)(grid[offset+k]-grid[offset+k-1]);
            }
            string path=FileName(x,y);
            using(var zipped=new GZipStream(File.Create(path+".tmp"),CompressionLevel.Optimal))
                zipped.Write(MemoryMarshal.AsBytes(patch.AsSpan()));
            File.Move(path+".tmp",path);
        });
        Console.WriteLine($"Imported {grid.Length:N0} samples into 24 × 12 tiles. Range {grid.Min()}..{grid.Max()} m.");
    }

    readonly Dictionary<(int,int), short[]> cache = new();
    public double Sample(double lat, double lon)
    {
        double u = (lon+180)*60-.5, v = (90-lat)*60-.5;
        int x=(int)Math.Floor(u), y=(int)Math.Floor(v);
        double t=u-x, s=v-y;
        return (1-s)*((1-t)*At(x,y)+t*At(x+1,y)) + s*((1-t)*At(x,y+1)+t*At(x+1,y+1));
    }

    public short At(int col, int row)
    {
        col=((col%Width)+Width)%Width;
        row=Math.Clamp(row,0,Height-1);
        int x=col/Side,y=row/Side;
        if(!cache.TryGetValue((x,y),out var tile))
        {
            tile=new short[Side*Side];
            using var input = File.OpenRead(FileName(x,y));
            using var decoder = new GZipStream(input,CompressionMode.Decompress);
            var bytes=new byte[2*tile.Length];
            decoder.ReadExactly(bytes);
            if(decoder.ReadByte()!=-1)throw new InvalidDataException("Wrong tile length.");
            int value=0;
            for(int i=0;i<tile.Length;i++){
                if(i%Side==0)value=0;
                value+=BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(i*2,2));
                if(value is < -12000 or > 9000)throw new InvalidDataException("Wrong tile data.");
                tile[i]=(short)value;
            }
            cache.Add((x,y),tile);
        }
        return tile[(row%Side)*Side+col%Side];
    }
}
