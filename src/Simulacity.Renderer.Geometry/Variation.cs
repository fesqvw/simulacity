namespace Simulacity.Renderer.Geometry;

/// <summary>Repeatable "random" numbers from a place, so decoration looks the same every time it is built.</summary>
public static class Variation
{
    /// <summary>A number from 0 (included) to 1 (not), fixed by the three values.</summary>
    public static double At(int x, int y, int salt)
    {
        unchecked
        {
            uint h = ((uint)x * 0x8da6b343u) ^ ((uint)y * 0xd8163841u) ^ ((uint)salt * 0xcb1ab31fu);
            h = (h ^ (h >> 16)) * 0x7feb352du;
            h = (h ^ (h >> 15)) * 0x846ca68bu;
            h ^= h >> 16;
            return h / 4294967296.0;
        }
    }

    /// <summary>Smooth noise from 0 to 1 that changes over distances of about one unit.</summary>
    public static double Noise(double x, double y, int salt)
    {
        int i = (int)Math.Floor(x), j = (int)Math.Floor(y);
        double u = x - i, v = y - j;
        u = u * u * (3 - (2 * u));
        v = v * v * (3 - (2 * v));
        double south = At(i, j, salt) + ((At(i + 1, j, salt) - At(i, j, salt)) * u);
        double north = At(i, j + 1, salt) + ((At(i + 1, j + 1, salt) - At(i, j + 1, salt)) * u);
        return south + ((north - south) * v);
    }
}
