using System.Numerics;

sealed partial class Mesh
{
    // Sample centres form the regular mesh. Reuse the next tile's first row and
    // column on its neighbour, wrapping longitude. Cap each polar fan once.
    void GlobeTile(int col, int row)
    {
        var grid = new WorldGrid();
        const int n = WorldGrid.Side, pitch = n+1;
        const double a = 6378137, f = 1/298.257223563, e2 = f*(2-f);
        int north = row*n, last = Math.Min(north+n,WorldGrid.Height-1);
        positions.EnsureCapacity(pitch*pitch+1);
        colors.EnsureCapacity(pitch*pitch+1);
        triangles.EnsureCapacity(n*n*6+3*n);
        var meridians = new (double Sin,double Cos)[pitch];
        for(int x=0;x<=n;x++)
            meridians[x]=Math.SinCos((((col*n+x)%WorldGrid.Width+.5)/60-180)*Math.PI/180);
        for(int j=north;j<=last;j++)
        {
            var (s,c) = Math.SinCos((90-(j+.5)/60)*Math.PI/180);
            double radius = a/Math.Sqrt(1-e2*s*s);
            for(int x=0;x<=n;x++)
            {
                double h = grid.At(col*n+x,j);
                var (sn,cs) = meridians[x];
                double horizontal = (radius+h)*c;
                Vertex(new Vector3((float)(horizontal*cs),(float)((radius*(1-e2)+h)*s),(float)(-horizontal*sn)),Tint(h));
            }
        }
        for(int y=0;y<last-north;y++) for(int x=0;x<n;x++)
        {
            int i=y*pitch+x;
            Quad(i,i+pitch,i+pitch+1,i+1);
        }
        if(row is 0 or 11)
        {
            double elevation = grid.At(0,row==0 ? 0 : WorldGrid.Height-1);
            int pole = Vertices, start = row==0 ? 0 : (last-north)*pitch;
            Vertex(new Vector3(0,(float)((row==0?1:-1)*(a*(1-f)+elevation)),0),Tint(elevation));
            for(int i=start;i<start+n;i++)
                if(row==0) Triangle(pole,i,i+1); else Triangle(pole,i+1,i);
        }
    }
}
