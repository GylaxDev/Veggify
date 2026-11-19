using Veggify.Models;
using Veggify.Services;

public static class WorldFn
{
    // two volcano-like peaks + ridge noise + crater on an absolute lat/lon basis
    public static double Elev(double lat, double lon)
    {
        double kx = 111.32 * Math.Cos(-7.9 * Math.PI / 180), ky = 111.32;
        double x = (lon - 112.953) * kx, y = (lat - -7.9425) * ky;
        double d1 = Math.Sqrt(x * x + y * y), d2 = Math.Sqrt((x - 5) * (x - 5) + (y + 4) * (y + 4));
        double h = 600 + 2100 * Math.Exp(-Math.Pow(d1 / 5.5, 2)) + 1100 * Math.Exp(-Math.Pow(d2 / 3.2, 2))
                 + 140 * Math.Sin(x * 1.7) * Math.Cos(y * 1.3) + 12 * y;
        h -= 450 * Math.Exp(-Math.Pow(d1 / 0.9, 2));
        return Math.Max(0, Math.Round(h * 10) / 10);
    }
}

public sealed class FakeSource : IElevationSource
{
    public int Requests; public int MaxBatch; public Func<GeoPoint, bool>? FailIf;
    public int RequestCount => Requests;
    public Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> pts, CancellationToken ct = default)
    {
        for (int i = 0; i < pts.Count; i += 100) { Interlocked.Increment(ref Requests); MaxBatch = Math.Max(MaxBatch, Math.Min(100, pts.Count - i)); }
        if (FailIf is not null && pts.Any(FailIf)) throw new HttpRequestException("boom");
        return Task.FromResult(pts.Select(p => (double)(float)WorldFn.Elev(p.Latitude, p.Longitude)).ToArray());
    }
}
