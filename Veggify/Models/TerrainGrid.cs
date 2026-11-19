namespace Veggify.Models;

/// <summary>Immutable square elevation raster. Row 0 = north edge, column 0 = west edge.</summary>
public sealed class TerrainGrid
{
    private readonly double[,] _h;

    public TerrainGrid(GeoPoint center, double sideKm, double[,] heights, ChunkMap? chunks = null)
    {
        if (heights.GetLength(0) != heights.GetLength(1) || heights.GetLength(0) < 2)
            throw new ArgumentException("Height matrix must be square and at least 2x2.", nameof(heights));

        Center = center;
        SideKm = sideKm;
        Chunks = chunks;
        _h = (double[,])heights.Clone();
        Size = _h.GetLength(0);

        double min = double.MaxValue, max = double.MinValue, sum = 0, slopeSum = 0;
        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++)
            {
                double v = _h[r, c];
                min = Math.Min(min, v); max = Math.Max(max, v); sum += v;
            }
        MinElevation = min; MaxElevation = max; MeanElevation = sum / (Size * Size);

        for (int r = 0; r < Size; r++)
            for (int c = 0; c < Size; c++) slopeSum += SlopeDeg(r, c);
        MeanSlopeDeg = slopeSum / (Size * Size);
    }

    public GeoPoint Center { get; }
    /// <summary>Chunk layout this grid was stitched from (null for plain grids).</summary>
    public ChunkMap? Chunks { get; }
    public double SideKm { get; }
    public int Size { get; }
    public double MinElevation { get; }
    public double MaxElevation { get; }
    public double MeanElevation { get; }
    public double MeanSlopeDeg { get; }
    public double ReliefMeters => MaxElevation - MinElevation;
    public double CellMeters => SideKm * 1000.0 / (Size - 1);

    public double this[int row, int col] => _h[row, col];

    /// <summary>Slope in degrees via central differences.</summary>
    public double SlopeDeg(int r, int c)
    {
        int r0 = Math.Max(r - 1, 0), r1 = Math.Min(r + 1, Size - 1);
        int c0 = Math.Max(c - 1, 0), c1 = Math.Min(c + 1, Size - 1);
        double dzdx = (_h[r, c1] - _h[r, c0]) / ((c1 - c0) * CellMeters);
        double dzdy = (_h[r1, c] - _h[r0, c]) / ((r1 - r0) * CellMeters);
        return Math.Atan(Math.Sqrt(dzdx * dzdx + dzdy * dzdy)) * 180.0 / Math.PI;
    }
    /// <summary>Bilinear elevation at fractional grid coordinates.</summary>
    public double ElevationAt(double col, double row)
    {
        col = Math.Clamp(col, 0, Size - 1); row = Math.Clamp(row, 0, Size - 1);
        int c0 = Math.Min((int)col, Size - 2), r0 = Math.Min((int)row, Size - 2);
        double fc = col - c0, fr = row - r0;
        double top = _h[r0, c0] * (1 - fc) + _h[r0, c0 + 1] * fc;
        double bot = _h[r0 + 1, c0] * (1 - fc) + _h[r0 + 1, c0 + 1] * fc;
        return top * (1 - fr) + bot * fr;
    }

    /// <summary>Downhill direction in degrees clockwise from north (0 = faces north); NaN on flat ground.</summary>
    public double AspectDeg(int r, int c)
    {
        int r0 = Math.Max(r - 1, 0), r1 = Math.Min(r + 1, Size - 1);
        int c0 = Math.Max(c - 1, 0), c1 = Math.Min(c + 1, Size - 1);
        double dzdE = (_h[r, c1] - _h[r, c0]) / (c1 - c0);
        double dzdS = (_h[r1, c] - _h[r0, c]) / (r1 - r0);
        if (Math.Abs(dzdE) < 1e-9 && Math.Abs(dzdS) < 1e-9) return double.NaN;
        // downhill vector = (-dzdE east, +dzdS north)
        double deg = Math.Atan2(-dzdE, dzdS) * 180.0 / Math.PI;
        return (deg + 360) % 360;
    }

    /// <summary>Fractional grid coordinates of a geographic point (centre of the grid if no chunk map).</summary>
    public (double Col, double Row) GridOf(GeoPoint p) =>
        Chunks?.ToGrid(p) ?? ((Size - 1) / 2.0, (Size - 1) / 2.0);
}
