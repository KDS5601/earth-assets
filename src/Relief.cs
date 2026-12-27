// Generate glTF coordinates directly in metres. Longitude wraps, pole vertices are shared.
static class Relief
{
    const double rad = Math.PI / 180.0;
    const double a = 6378137.0;
    const double f = 1.0 / 298.257223563;
    const double e2 = f * (2 - f);
    static double Lerp(double left, double right, double t) => left + (right - left) * t;
    static double sample(short[] z, int width, int height, double x, double y)
    {
        int i = (int)x, j = (int)y, east = (i + 1) % width, south = Math.Min(j + 1, height - 1);
        double top = Lerp((double)(z[j * width + i]), (double)(z[j * width + east]), x - i);
        double bottom = Lerp((double)(z[south * width + i]), (double)(z[south * width + east]), x - i);
        return Lerp(top, bottom, y - j);
    }

    static double terrain(short[] world, short[] inset, double lat, double lon)
    {
        double x = (((lon + 180.0) % 360.0 + 360.0) % 360.0) * 6;
        if (x >= 2160.0) x = 0;
        double coarse = sample(world, 2160, 1081, x, Math.Clamp((90 - lat) * 6, 0.0, 1080.0));
        double margin = Math.Min(Math.Min(lon - 123.0, 133.0 - lon), Math.Min(lat - 31.0, 41.0 - lat));
        if (margin <= 0) return coarse;
        double fine = sample(inset, 600, 600, Math.Clamp((lon - 123) * 60 - .5, 0.0, 599.0),
                             Math.Clamp((41 - lat) * 60 - .5, 0.0, 599.0));
        return Lerp(coarse, fine, Math.Min(1.0, margin * 4));
    }

    // Direct geodesic on the reference ellipsoid. Offsets are bounded to 707.2 km.
    internal static void offset(double lat, double lon, double east, double north, out double y, out double x)
    {
        if (east == 0 && north == 0) { y = lat; x = lon; return; }
        const double b = a * (1 - f);
        double u = Math.Atan((1 - f) * Math.Tan(lat * rad)), su = Math.Sin(u), cu = Math.Cos(u);
        double course = Math.Atan2(east, north), sc = Math.Sin(course), cc = Math.Cos(course);
        double sigma1 = Math.Atan2(su, cu * cc), sa = cu * sc, c2 = 1 - sa * sa;
        double u2 = c2 * e2 / (1 - e2);
        double A = 1 + u2 / 16384 * (4096 + u2 * (-768 + u2 * (320 - 175 * u2)));
        double B = u2 / 1024 * (256 + u2 * (-128 + u2 * (74 - 47 * u2)));
        double distance = double.Hypot(east, north) / (b * A);
        double sigma = distance;
        for (int i = 0; i < 8; i++)
        {
            double cos2 = Math.Cos(2 * sigma1 + sigma), s = Math.Sin(sigma), c = Math.Cos(sigma);
            double next = distance + B * s * (cos2 + B / 4 * (c * (2 * cos2 * cos2 - 1) -
                B / 6 * cos2 * (4 * s * s - 3) * (4 * cos2 * cos2 - 3)));
            if (Math.Abs(sigma - next) < 1e-13) { sigma = next; break; }
            sigma = next;
        }
        double sn = Math.Sin(sigma), cs = Math.Cos(sigma), cosMid = Math.Cos(2 * sigma1 + sigma);
        double tmp = su * sn - cu * cs * cc, C = f / 16 * c2 * (4 + f * (4 - 3 * c2));
        double delta = Math.Atan2(sn * sc, cu * cs - su * sn * cc) - (1 - C) * f * sa *
            (sigma + C * sn * (cosMid + C * cs * (2 * cosMid * cosMid - 1)));
        y = Math.Atan2(su * cs + cu * sn * cc, (1 - f) * double.Hypot(sa, tmp)) / rad;
        x = Math.IEEERemainder(lon + delta / rad, 360.0);
    }

    // Inverse of the direct geodesic for neighbouring patches. Reject distant
    // anchors before iterating and wrap longitude across the date line.
    internal static (double East,double North)? Local(double lat,double lon,double y,double x)
    {
        const double b=a*(1-f);
        double u1=Math.Atan((1-f)*Math.Tan(lat*rad)),u2=Math.Atan((1-f)*Math.Tan(y*rad));
        var (s1,c1)=Math.SinCos(u1);
        var (s2,c2)=Math.SinCos(u2);
        double d=Math.IEEERemainder(x-lon,360)*rad;
        if(s1*s2+c1*c2*Math.Cos(d)<.96) return null;
        double lambda=d;
        for(int i=0;i<16;i++)
        {
            var (sl,cl)=Math.SinCos(lambda);
            double east=c2*sl, north=c1*s2-s1*c2*cl;
            double sn=Math.Sqrt(east*east+north*north);
            if(sn<1e-14)return (0,0);
            double cs=s1*s2+c1*c2*cl, sigma=Math.Atan2(sn,cs);
            double sa=c1*c2*sl/sn, ca=Math.Max(0,1-sa*sa);
            double mid=ca>1e-14 ? cs-2*s1*s2/ca : 0;
            double C=f/16*ca*(4+f*(4-3*ca));
            double next=d+(1-C)*f*sa*(sigma+C*sn*(mid+C*cs*(2*mid*mid-1)));
            if(Math.Abs(next-lambda)<1e-13)
            {
                double q=ca*e2/(1-e2);
                double A=1+q/16384*(4096+q*(-768+q*(320-175*q)));
                double B=q/1024*(256+q*(-128+q*(74-47*q)));
                double correction=B*sn*(mid+B/4*(cs*(-1+2*mid*mid)-B/6*mid*(-3+4*sn*sn)*(-3+4*mid*mid)));
                double scale=b*A*(sigma-correction)/sn;
                return (east*scale,north*scale);
            }
            lambda=next;
        }
        throw new InvalidDataException("Cannot resolve nearby terrain coordinates.");
    }

    // One packed XYZ + elevation in each output row. glTF X,Y,Z = ECEF X,Z,-Y.
    public static int EarthVertices(short[] world, short[] inset, int segments, double[] data, int count)
    {
        int cursor = 0;
        if (segments < 4 || segments > 2160 || segments % 2 != 0) return -1;
        int rows = segments / 2;
        if (count != 2 + segments * (rows - 1)) return -2;
        for (int j = 0; j <= rows; j++)
        {
            double lat = 90.0 - 180.0 * j / rows, phi = lat * rad, s = Math.Sin(phi), c = Math.Cos(phi);
            double N = a / Math.Sqrt(1 - e2 * s * s);
            for (int i = 0; i < ((j == 0 || j == rows) ? 1 : segments); i++)
            {
                double lon = i * 360.0 / segments - 180, h = terrain(world, inset, lat, lon);
                data[cursor++] = (N + h) * c * Math.Cos(lon * rad);
                data[cursor++] = (N * (1 - e2) + h) * s;
                data[cursor++] = -(N + h) * c * Math.Sin(lon * rad);
                data[cursor++] = h;
            }
        }
        return count;
    }

    public static int RegionVertices(short[] world, short[] inset, int n, double lat, double lon,
                            double km, double[] data, int count, WorldGrid? native = null)
    {
        int cursor = 0;
        if (n < 2 || n > 640 || count != (n + 1) * (n + 1) ||
            !double.IsFinite(lat) || !double.IsFinite(lon) || Math.Abs(lat) > 90 || Math.Abs(lon) > 180 ||
            !(km > 0 && km <= 1000)) return -1;
        for (int j = 0; j <= n; j++) for (int i = 0; i <= n; i++)
        {
            double east = 1000 * km * ((double)i / n - .5), north = 1000 * km * (.5 - (double)j / n);
            double y, x; offset(lat, lon, east, north, out y, out x);
            double h = native == null ? terrain(world, inset, y, x) : native.Sample(y, x);
            data[cursor++] = east; data[cursor++] = h; data[cursor++] = -north; data[cursor++] = h;
        }
        return count;
    }
}
