namespace Veggify.Rendering;

/// <summary>Packed 0xAARRGGBB pixel helpers (BGRA8 byte order in memory, i.e. what WriteableBitmap expects).</summary>
public static class Px
{
    public static uint Rgb(int r, int g, int b) =>
        0xFF000000u | ((uint)Math.Clamp(r, 0, 255) << 16) | ((uint)Math.Clamp(g, 0, 255) << 8) | (uint)Math.Clamp(b, 0, 255);

    public static int R(uint c) => (int)((c >> 16) & 0xFF);
    public static int G(uint c) => (int)((c >> 8) & 0xFF);
    public static int B(uint c) => (int)(c & 0xFF);

    public static uint Lerp(uint a, uint b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Rgb((int)(R(a) + (R(b) - R(a)) * t), (int)(G(a) + (G(b) - G(a)) * t), (int)(B(a) + (B(b) - B(a)) * t));
    }

    public static uint Scale(uint c, double k) => Rgb((int)(R(c) * k), (int)(G(c) * k), (int)(B(c) * k));

    public static uint Blend(uint dst, uint src, float alpha)
    {
        if (alpha >= 0.999f) return src;
        if (alpha <= 0.001f) return dst;
        float ia = 1 - alpha;
        return Rgb((int)(R(dst) * ia + R(src) * alpha), (int)(G(dst) * ia + G(src) * alpha), (int)(B(dst) * ia + B(src) * alpha));
    }
}

/// <summary>Colour ramps used by the terrain views (independent of WinUI).</summary>
public static class Ramps
{
    private static readonly (double At, uint C)[] HeightStops =
    {
        (0.00, Px.Rgb(58, 138, 96)),    // deep valley green
        (0.20, Px.Rgb(126, 184, 100)),  // fresh green
        (0.42, Px.Rgb(226, 212, 128)),  // sand
        (0.64, Px.Rgb(200, 156, 100)),  // clay
        (0.82, Px.Rgb(160, 128, 108)),  // rock
        (1.00, Px.Rgb(246, 243, 236)),  // snow
    };

    /// <summary>Hypsometric tint for t = 0 (lowest) … 1 (highest).</summary>
    public static uint Height(double t)
    {
        t = Math.Clamp(t, 0, 1);
        for (int i = 1; i < HeightStops.Length; i++)
            if (t <= HeightStops[i].At)
                return Px.Lerp(HeightStops[i - 1].C, HeightStops[i].C, (t - HeightStops[i - 1].At) / (HeightStops[i].At - HeightStops[i - 1].At));
        return HeightStops[^1].C;
    }

    /// <summary>Red (0) → amber (0.5) → green (1).</summary>
    public static uint Score(double s)
    {
        s = Math.Clamp(s, 0, 1);
        uint red = Px.Rgb(198, 40, 40), amber = Px.Rgb(249, 200, 37), green = Px.Rgb(46, 125, 50);
        return s < 0.5 ? Px.Lerp(red, amber, s / 0.5) : Px.Lerp(amber, green, (s - 0.5) / 0.5);
    }
}

/// <summary>Colour + depth buffer. Larger Z = nearer to the camera.</summary>
public sealed class PixelFrame
{
    public PixelFrame(int width, int height)
    {
        Width = Math.Max(1, width); Height = Math.Max(1, height);
        Px = new uint[Width * Height];
        Z = new float[Width * Height];
    }

    public int Width { get; }
    public int Height { get; }
    public uint[] Px { get; }
    public float[] Z { get; }

    public void Clear(uint color)
    {
        Array.Fill(Px, color);
        Array.Fill(Z, float.NegativeInfinity);
    }

    /// <summary>Vertical gradient backdrop (top → bottom) instead of a flat colour.</summary>
    public void ClearGradient(uint top, uint bottom)
    {
        for (int y = 0; y < Height; y++)
            Array.Fill(Px, Veggify.Rendering.Px.Lerp(top, bottom, y / (double)Math.Max(1, Height - 1)), y * Width, Width);
        Array.Fill(Z, float.NegativeInfinity);
    }

    /// <summary>Makes the four corners transparent (anti-aliased) so the bitmap matches a rounded card.</summary>
    public void RoundCorners(int radius)
    {
        int r = Math.Min(radius, Math.Min(Width, Height) / 2);
        if (r < 2) return;
        for (int cy = 0; cy < r; cy++)
            for (int cx = 0; cx < r; cx++)
            {
                double dx = r - cx - 0.5, dy = r - cy - 0.5;
                double d = Math.Sqrt(dx * dx + dy * dy);
                if (d <= r - 1) continue;
                double a = Math.Clamp(r - d, 0, 1);      // coverage: 1 inside, 0 outside, soft edge
                Fade(cx, cy, a); Fade(Width - 1 - cx, cy, a); Fade(cx, Height - 1 - cy, a); Fade(Width - 1 - cx, Height - 1 - cy, a);
            }
    }

    private void Fade(int x, int y, double a)
    {
        int i = y * Width + x;
        uint c = Px[i];
        // WriteableBitmap is premultiplied BGRA: scale colour channels together with alpha
        int R = (int)(Veggify.Rendering.Px.R(c) * a), G = (int)(Veggify.Rendering.Px.G(c) * a), B = (int)(Veggify.Rendering.Px.B(c) * a);
        Px[i] = ((uint)(a * 255) << 24) | ((uint)R << 16) | ((uint)G << 8) | (uint)B;
    }
}

public readonly record struct Vtx(float X, float Y, float Z, float R, float G, float B);

/// <summary>Software rasteriser: Gouraud triangles with z-buffer, anti-aliased depth-tested lines.</summary>
public static class Raster
{
    public static void FillTriangle(PixelFrame f, in Vtx a, in Vtx b, in Vtx c)
    {
        float minXf = MathF.Min(a.X, MathF.Min(b.X, c.X)), maxXf = MathF.Max(a.X, MathF.Max(b.X, c.X));
        float minYf = MathF.Min(a.Y, MathF.Min(b.Y, c.Y)), maxYf = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
        int minX = Math.Max(0, (int)MathF.Floor(minXf)), maxX = Math.Min(f.Width - 1, (int)MathF.Ceiling(maxXf));
        int minY = Math.Max(0, (int)MathF.Floor(minYf)), maxY = Math.Min(f.Height - 1, (int)MathF.Ceiling(maxYf));
        if (minX > maxX || minY > maxY) return;

        float area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (MathF.Abs(area) < 1e-6f) return;
        float inv = 1f / area;

        // barycentric weights: w0 for a, w1 for b, w2 for c; each is linear in (x, y)
        float w0dx = (b.Y - c.Y) * inv, w0dy = (c.X - b.X) * inv;
        float w1dx = (c.Y - a.Y) * inv, w1dy = (a.X - c.X) * inv;
        const float eps = -1e-4f;

        for (int y = minY; y <= maxY; y++)
        {
            float py = y + 0.5f, px0 = minX + 0.5f;
            float w0 = w0dx * (px0 - c.X) + w0dy * (py - c.Y);
            float w1 = w1dx * (px0 - c.X) + w1dy * (py - c.Y);
            int row = y * f.Width;
            for (int x = minX; x <= maxX; x++, w0 += w0dx, w1 += w1dx)
            {
                float w2 = 1f - w0 - w1;
                if (w0 < eps || w1 < eps || w2 < eps) continue;
                float z = w0 * a.Z + w1 * b.Z + w2 * c.Z;
                int i = row + x;
                if (z <= f.Z[i]) continue;
                f.Z[i] = z;
                int r = (int)(w0 * a.R + w1 * b.R + w2 * c.R);
                int g = (int)(w0 * a.G + w1 * b.G + w2 * c.G);
                int bl = (int)(w0 * a.B + w1 * b.B + w2 * c.B);
                f.Px[i] = Veggify.Rendering.Px.Rgb(r, g, bl);
            }
        }
    }

    /// <summary>Wu anti-aliased line. Hidden when behind the z-buffer unless <paramref name="depthTest"/> is false.</summary>
    public static void Line(PixelFrame f, float x0, float y0, float z0, float x1, float y1, float z1,
                            uint color, float alpha, float zBias, bool depthTest, bool thick = false)
    {
        if (!Clip(f, ref x0, ref y0, ref z0, ref x1, ref y1, ref z1)) return;
        WuLine(f, x0, y0, z0, x1, y1, z1, color, alpha, zBias, depthTest);
        if (thick)
        {
            bool steep = MathF.Abs(y1 - y0) > MathF.Abs(x1 - x0);
            float ox = steep ? 1 : 0, oy = steep ? 0 : 1;
            WuLine(f, x0 + ox, y0 + oy, z0, x1 + ox, y1 + oy, z1, color, alpha, zBias, depthTest);
        }
    }

    private static void WuLine(PixelFrame f, float x0, float y0, float z0, float x1, float y1, float z1,
                               uint color, float alpha, float zBias, bool depthTest)
    {
        bool steep = MathF.Abs(y1 - y0) > MathF.Abs(x1 - x0);
        if (steep) { (x0, y0) = (y0, x0); (x1, y1) = (y1, x1); }
        if (x0 > x1) { (x0, x1) = (x1, x0); (y0, y1) = (y1, y0); (z0, z1) = (z1, z0); }
        float dx = x1 - x0, dy = y1 - y0;
        float grad = dx < 1e-6f ? 0 : dy / dx;
        int xs = (int)MathF.Floor(x0), xe = (int)MathF.Ceiling(x1);
        for (int x = xs; x <= xe; x++)
        {
            float t = dx < 1e-6f ? 0 : Math.Clamp((x - x0) / dx, 0f, 1f);
            float y = y0 + grad * (x - x0);
            float z = z0 + (z1 - z0) * t;
            int yi = (int)MathF.Floor(y);
            float fr = y - yi;
            if (steep) { Plot(f, yi, x, z, color, alpha * (1 - fr), zBias, depthTest); Plot(f, yi + 1, x, z, color, alpha * fr, zBias, depthTest); }
            else { Plot(f, x, yi, z, color, alpha * (1 - fr), zBias, depthTest); Plot(f, x, yi + 1, z, color, alpha * fr, zBias, depthTest); }
        }
    }

    private static void Plot(PixelFrame f, int x, int y, float z, uint color, float a, float zBias, bool depthTest)
    {
        if ((uint)x >= (uint)f.Width || (uint)y >= (uint)f.Height || a <= 0.01f) return;
        int i = y * f.Width + x;
        if (depthTest && z + zBias < f.Z[i]) return;
        f.Px[i] = Veggify.Rendering.Px.Blend(f.Px[i], color, a);
    }

    /// <summary>Liang–Barsky clipping against the frame (with a 2 px margin); interpolates z.</summary>
    private static bool Clip(PixelFrame f, ref float x0, ref float y0, ref float z0, ref float x1, ref float y1, ref float z1)
    {
        float xmin = -2, ymin = -2, xmax = f.Width + 2, ymax = f.Height + 2;
        float dx = x1 - x0, dy = y1 - y0, dz = z1 - z0;
        float t0 = 0, t1 = 1;
        bool Test(float p, float q)
        {
            if (MathF.Abs(p) < 1e-9f) return q >= 0;
            float r = q / p;
            if (p < 0) { if (r > t1) return false; if (r > t0) t0 = r; }
            else { if (r < t0) return false; if (r < t1) t1 = r; }
            return true;
        }
        if (!Test(-dx, x0 - xmin) || !Test(dx, xmax - x0) || !Test(-dy, y0 - ymin) || !Test(dy, ymax - y0)) return false;
        float nx0 = x0 + t0 * dx, ny0 = y0 + t0 * dy, nz0 = z0 + t0 * dz;
        float nx1 = x0 + t1 * dx, ny1 = y0 + t1 * dy, nz1 = z0 + t1 * dz;
        x0 = nx0; y0 = ny0; z0 = nz0; x1 = nx1; y1 = ny1; z1 = nz1;
        return true;
    }
}
