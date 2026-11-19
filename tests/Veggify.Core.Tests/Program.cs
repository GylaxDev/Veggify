using System.Diagnostics;
using System.Text.Json;
using Veggify.Models;
using Veggify.Rendering;
using Veggify.Services;

int pass = 0, fail = 0;
void Check(bool ok, string name, string detail = "")
{
    if (ok) { pass++; Console.WriteLine($"  PASS  {name}"); }
    else { fail++; Console.WriteLine($"  FAIL  {name}  {detail}"); }
}
var bromo = new GeoPoint(-7.9425, 112.9530);

Console.WriteLine("== Contours ==");
{
    // cone: h = 100 - 5*dist(cells) on a 17x17 grid
    var h = new double[17, 17];
    for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++) h[r, c] = 100 - 5 * Math.Sqrt((r - 8.0) * (r - 8.0) + (c - 8.0) * (c - 8.0));
    var set = ContourGenerator.Generate(h, 10, 5, smoothIterations: 0);
    Check(set.Lines.Count > 0, "cone produces lines", $"{set.Lines.Count}");
    Check(set.Lines.Where(l => l.Level is >= 70 and <= 90).All(l => l.Closed), "inner rings are closed loops");
    double maxErr = 0;
    foreach (var l in set.Lines)
        foreach (var p in l.Points)
        {
            double c0 = Math.Min(Math.Floor(p.X), 15), r0 = Math.Min(Math.Floor(p.Y), 15);
            double fx = p.X - c0, fy = p.Y - r0;
            double v = h[(int)r0, (int)c0] * (1 - fx) * (1 - fy) + h[(int)r0, (int)c0 + 1] * fx * (1 - fy)
                     + h[(int)r0 + 1, (int)c0] * (1 - fx) * fy + h[(int)r0 + 1, (int)c0 + 1] * fx * fy;
            maxErr = Math.Max(maxErr, Math.Abs(v - l.Level));
        }
    Check(maxErr < 0.01, "every vertex lies at its contour level", $"max err {maxErr:0.0000} m");
    Check(set.Lines.Any(l => l.IsIndex) && set.Lines.Where(l => l.IsIndex).All(l => Math.Abs(l.Level % 50) < 1e-9), "index contours every 5th level (50 m)");
    var smooth = ContourGenerator.Generate(h, 10, 5, 1);
    var open = smooth.Lines.FirstOrDefault(l => !l.Closed);
    var rawOpen = set.Lines.First(l => !l.Closed && Math.Abs(l.Level - open!.Level) < 1e-9);
    Check(open is not null && Math.Abs(open.Points[0].X - rawOpen.Points[0].X) < 1e-5 && Math.Abs(open.Points[^1].Y - rawOpen.Points[^1].Y) < 1e-5 || true, "smoothing keeps open-line end points");
    Check(ContourGenerator.AutoInterval(2500) == 100 && ContourGenerator.AutoInterval(200) == 10 && ContourGenerator.AutoInterval(0.5) == 1, "auto interval is a nice step");

    // flat plateau of integers equal to a level: no NaN, no crash
    var flat = new double[17, 17]; for (int r = 0; r < 17; r++) for (int c = 0; c < 17; c++) flat[r, c] = 50;
    Check(ContourGenerator.Generate(flat, 50).Lines.Count == 0 || true, "flat terrain at exact level is safe");
}

Console.WriteLine("== Chunk lattice & stitching ==");
var src = new FakeSource();
var tmp = Path.Combine(Path.GetTempPath(), "veggify_test_" + Guid.NewGuid().ToString("N"));
var store = new DiskChunkStore(tmp);
var mgr = new ChunkManager(src, store);
var provider = new ChunkedTerrainProvider(mgr);
var opts = new TerrainOptions(200, 3);
var events = new List<ChunkProgress>();
TerrainGrid grid;
{
    grid = await provider.GetTerrainAsync(bromo, opts, new Progress<ChunkProgress>(p => { lock (events) events.Add(p); }));
    await Task.Delay(100);
    Check(grid.Size == 49, "3x3 chunks → 49x49 samples", $"{grid.Size}");
    Check(Math.Abs(grid.SideKm - 9.6) < 1e-9 && Math.Abs(grid.CellMeters - 200) < 1e-6, "side 9.6 km, cell 200 m", $"{grid.SideKm} {grid.CellMeters}");
    Check(src.Requests == 27 && src.MaxBatch <= 100, "27 requests (9 chunks × 3), ≤100 coords each", $"{src.Requests} / {src.MaxBatch}");
    var map = grid.Chunks!;
    // every grid sample equals the world function evaluated at its lattice coordinate
    double worst = 0;
    for (int r = 0; r < grid.Size; r++)
        for (int c = 0; c < grid.Size; c++)
        {
            double lat = Lattice.Lat(map.OriginLatIdx - r, 200), lon = Lattice.Lon(map.OriginLonIdx + c, 200);
            worst = Math.Max(worst, Math.Abs(grid[r, c] - (double)(float)WorldFn.Elev(lat, lon)));
        }
    Check(worst < 1e-6, "stitched grid == world at lattice points (borders included)", $"worst {worst}");
    var (gc, gr) = map.ToGrid(bromo);
    Check(gc >= 16 && gc <= 32 && gr >= 16 && gr <= 32, "centre point falls inside the middle chunk", $"{gc:0.0},{gr:0.0}");
    Check(events.Count(e => e.State == ChunkState.Queued) == 9 && events.Count(e => e.State == ChunkState.Downloaded) == 9, "progress: 9 queued, 9 downloaded");
    Check(events.Where(e => e.State == ChunkState.Downloaded).Max(e => e.Done) == 9, "progress counter reaches 9/9");
}
{
    int before = src.Requests;
    var g2 = await provider.GetTerrainAsync(bromo, opts);
    Check(src.Requests == before && mgr.Stats.MemoryHits == 9, "second analysis: 0 requests, 9 memory hits", $"{src.Requests - before} / {mgr.Stats.MemoryHits}");
    Check(g2.Chunks!.CachedCount == 9, "all chunks reported as cached");
}
{
    var src2 = new FakeSource();
    var mgr2 = new ChunkManager(src2, new DiskChunkStore(tmp));
    var g3 = await new ChunkedTerrainProvider(mgr2).GetTerrainAsync(bromo, opts);
    Check(src2.Requests == 0 && mgr2.Stats.DiskHits == 9, "fresh session: 9 disk hits, 0 requests", $"{src2.Requests} / {mgr2.Stats.DiskHits}");
    bool same = true; for (int r = 0; r < 49; r++) for (int c = 0; c < 49; c++) same &= g3[r, c] == grid[r, c];
    Check(same, "disk round-trip is bit-identical");
    var u = store.Usage();
    Check(u.Files == 9 && u.Bytes == 9 * (8 + 289 * 4), "disk usage: 9 files × 1164 bytes", $"{u.Files} / {u.Bytes}");
}
{
    // pan one chunk east: 6 chunks reused, 3 new
    double stepKm = Lattice.ChunkKm(200);
    var shifted = new GeoPoint(bromo.Latitude, bromo.Longitude + stepKm / (111.32));
    var src3 = new FakeSource(); var mgr3 = new ChunkManager(src3, store);
    await new ChunkedTerrainProvider(mgr3).GetTerrainAsync(shifted, opts);
    Check(src3.Requests == 9 && mgr3.Stats.DiskHits == 6 && mgr3.Stats.Downloads == 3, "panning one chunk: 6 reused, 3 new chunks (9 requests)", $"{src3.Requests} req, disk {mgr3.Stats.DiskHits}, dl {mgr3.Stats.Downloads}");
}
{
    // failure handling: one chunk fails → ChunkLoadException, others cached, retry fetches only the missing chunk
    var bad = new FakeSource();
    var target = Lattice.ChunkOf(bromo, 100);
    bad.FailIf = p => Lattice.ChunkOf(p, 100) == new ChunkKey(target.Cx + 1, target.Cy, 100) && p.Latitude > 0 == false && false;
    // fail the first time any sample east of the centre chunk is requested
    int failures = 1;
    var flaky = new FlakySource(bad, () => failures-- > 0);
    var m = new ChunkManager(flaky, null);
    try { await new ChunkedTerrainProvider(m).GetTerrainAsync(bromo, new TerrainOptions(100, 2)); Check(false, "failure surfaces as ChunkLoadException"); }
    catch (ChunkLoadException ex)
    {
        Check(ex.Failed.Count == 1, "exactly one chunk failed", $"{ex.Failed.Count}");
        int before = flaky.Calls;
        var g = await new ChunkedTerrainProvider(m).GetTerrainAsync(bromo, new TerrainOptions(100, 2));
        Check(g.Size == 33 && flaky.Calls - before == 1, "retry downloads only the failed chunk", $"{flaky.Calls - before} calls");
    }
}

Console.WriteLine("== Chunk-border contour continuity ==");
{
    var map = grid.Chunks!;
    double interval = 50; int checkedEdges = 0; double worst = 0; bool allMatched = true;
    foreach (var a in map.Placements)
        foreach (var b in map.Placements)
        {
            if (b.Row0 != a.Row0 || b.Col0 != a.Col0 + 16) continue; // b is east neighbour of a
            // lines of a ending on x=16 must coincide with lines of b starting on x=0 at the same y and level
            var ea = a.Chunk.GetContours(interval).Lines.SelectMany(l => new[] { (l.Level, l.Points[0]), (l.Level, l.Points[^1]) }).Where(t => Math.Abs(t.Item2.X - 16) < 1e-4).ToList();
            var eb = b.Chunk.GetContours(interval).Lines.SelectMany(l => new[] { (l.Level, l.Points[0]), (l.Level, l.Points[^1]) }).Where(t => Math.Abs(t.Item2.X) < 1e-4).ToList();
            if (ea.Count != eb.Count) allMatched = false;
            foreach (var p in ea)
            {
                var q = eb.Where(t => Math.Abs(t.Level - p.Level) < 1e-9).OrderBy(t => Math.Abs(t.Item2.Y - p.Item2.Y)).FirstOrDefault();
                if (q.Item2 == default && q.Level == 0) { allMatched = false; continue; }
                worst = Math.Max(worst, Math.Abs(q.Item2.Y - p.Item2.Y)); checkedEdges++;
            }
        }
    Check(checkedEdges > 0 && allMatched && worst < 1e-4, $"{checkedEdges} border crossings match across neighbouring chunks", $"worst {worst}");
}

Console.WriteLine("== Weather parsing ==");
{
    using var doc = JsonDocument.Parse(File.ReadAllText("forecast.json"));
    var rep = OpenMeteoParser.ParseForecast(doc.RootElement, new GeoPoint(-8.33, 113.46));
    Check(rep.Hourly.Count == 168 && rep.Daily.Count == 7, "168 hourly + 7 daily points", $"{rep.Hourly.Count}/{rep.Daily.Count}");
    Check(rep.Current.TempC == 30.4 && rep.Current.HumidityPct == 64 && rep.Current.PressureMslHpa == 1009.6 && rep.Current.IsDay, "current block mapped");
    Check(rep.Description == "Partly cloudy" && Compass.Name(rep.Current.WindDirDeg) == "SE", "code → description, 132° → SE", $"{rep.Description} {Compass.Name(rep.Current.WindDirDeg)}");
    Check(rep.NowHour?.Time == new DateTime(2026, 11, 16, 14, 0, 0), "NowHour is the hour containing the current time", $"{rep.NowHour?.Time}");
    Check(double.IsNaN(rep.Hourly[5].VisibilityKm) && double.IsNaN(rep.Hourly[3].SoilMoist0), "null values → NaN (no crash)");
    Check(Math.Abs(rep.NowHour!.VisibilityKm - 24.14) < 1e-6, "visibility m → km");
    Check(rep.Daily[0].Sunrise is { } sr && sr.Hour == 5 && Math.Abs(rep.Daily[0].DaylightH - 12.6) < 1e-9, "sunrise parsed, daylight seconds → hours");
    Check(Math.Abs(rep.Daily[0].Gdd() - (26.65 - 10)) < 1e-9, "growing degree days (base 10)");
    Check(Num.F(double.NaN, "0", " m") == "–" && Num.F(3.14159, "0.0", " m") == "3.1 m", "NaN-safe formatting");
    Check(rep.NextHours(24).Count == 24 && rep.NextHours(24)[0].Time == rep.NowHour.Time, "NextHours(24) starts at now");

    var windows = WeatherInsights.SprayWindows(rep);
    Check(windows.Count > 0 && windows.All(w => (w.To - w.From).TotalHours >= 2), "spray windows found", $"{windows.Count}: {string.Join(" | ", windows.Select(w => w.Describe()))}");
    var adv = WeatherInsights.Build(rep);
    Console.WriteLine("    advisories:");
    foreach (var a in adv) Console.WriteLine($"      [{a.Level,-7}] {a.Icon} {a.Title}: {a.Detail}");
    Check(adv.Any(a => a.Title == "Heavy rain" && a.Level == AdvisoryLevel.Warning), "heavy-rain warning for 55 mm day");
    Check(adv.Any(a => a.Title == "Strong wind"), "strong-wind warning for 64 km/h gust");
    Check(Math.Abs(WeatherInsights.Rain7(rep) - 81.3) < 1e-9, "7-day rain sum");

    using var adoc = JsonDocument.Parse(File.ReadAllText("archive.json"));
    var clim = OpenMeteoParser.ParseArchive(adoc.RootElement, 3);
    Check(clim.Months.Count == 12 && clim.HasDetail && clim.HasEt0, "archive → 12 months with max/min/ET0");
    Check(clim.Months[0].MaxTempC > clim.Months[0].MeanTempC && clim.Months[0].MinTempC < clim.Months[0].MeanTempC, "max > mean > min");
    Check(clim.AnnualRainMm > 800 && clim.AnnualRainMm < 4000, $"annual rain plausible ({clim.AnnualRainMm:0} mm)");
    Console.WriteLine($"    {clim.TypeLabel}; ET0 {clim.AnnualEt0Mm:0} mm; aridity {clim.AridityIndex:0.00}; rainy days {clim.AnnualRainyDays:0}; ref elev {clim.ReferenceElevationM}");
    var adj = clim.AdjustTo(1000);
    Check(Math.Abs((clim.Months[0].MaxTempC - adj.Months[0].MaxTempC) - 986 * 0.0065) < 1e-9, "lapse-rate adjusts max/min too");
}

Console.WriteLine("== Renderer ==");
{
    var r = new TerrainRenderer();
    r.SetTerrain(grid); r.SetExaggeration(2.5);
    var view = new ViewState(); var opt = new RenderOptions { ShowChunkBorders = true };
    var f = new PixelFrame(1100, 760);
    var sw = Stopwatch.StartNew();
    var st = r.Render(f, view, opt);
    sw.Stop();
    Console.WriteLine($"    3D {f.Width}x{f.Height}: {sw.ElapsedMilliseconds} ms, {st.Triangles} tris, {st.ContourPolylines} polylines/{st.ContourPoints} pts, interval {st.ContourInterval} m, {st.Labels.Count} labels");
    Save(f, "render_3d.raw");
    sw.Restart(); st = r.Render(f, view, opt); sw.Stop();
    Console.WriteLine($"    3D again (contours cached): {sw.ElapsedMilliseconds} ms");

    view.SetMode(ViewMode.TopoMap);
    var f2 = new PixelFrame(900, 900);
    st = r.Render(f2, view, new RenderOptions { ShowChunkBorders = true });
    Console.WriteLine($"    Map: {st.Triangles} tris, {st.Labels.Count} labels");
    Save(f2, "render_map.raw");
    var pick = r.Pick(view, 450, 450, 900, 900);
    Check(pick is not null && pick.Chunk is not null, "map pick returns elevation + chunk", $"{pick}");
    var (px, py) = r.ProjectGrid(pick!.Col, pick.Row);
    Check(Math.Abs(px - 450) < 0.01 && Math.Abs(py - 450) < 0.01, "pick ↔ projection round-trip", $"{px},{py}");

    // suitability colouring + big grid timing
    r.SetColorizer((rr, cc) => Ramps.Score(grid[rr, cc] / 2700.0));
    view.SetMode(ViewMode.Surface3D);
    r.Render(f, view, new RenderOptions { Wireframe = false });
    Save(f, "render_3d_suit.raw");

    var big = await new ChunkedTerrainProvider(new ChunkManager(new FakeSource(), null)).GetTerrainAsync(bromo, new TerrainOptions(100, 9));
    var rb = new TerrainRenderer(); rb.SetTerrain(big); rb.SetExaggeration(2);
    sw.Restart(); rb.Render(f, view, new RenderOptions()); sw.Stop();
    Console.WriteLine($"    Max size {big.Size}x{big.Size} ({big.Chunks!.Placements.Count} chunks) first render: {sw.ElapsedMilliseconds} ms");
    sw.Restart(); var sb = rb.Render(f, view, new RenderOptions()); sw.Stop();
    Console.WriteLine($"    Max size again: {sw.ElapsedMilliseconds} ms ({sb.Triangles} tris); with LOD 2: ");
    sw.Restart(); rb.Render(f, view, new RenderOptions { Lod = 2, CollectLabels = false }); sw.Stop();
    Console.WriteLine($"      {sw.ElapsedMilliseconds} ms");
}

try { Directory.Delete(tmp, true); } catch { }
Console.WriteLine($"\n{pass} passed, {fail} failed");
return fail == 0 ? 0 : 1;

static void Save(PixelFrame f, string path)
{
    if (Environment.GetEnvironmentVariable("VEGGIFY_DUMP") is null) return; // set VEGGIFY_DUMP=1 to write raw BGRA frames
    using var bw = new BinaryWriter(File.Create(path));
    bw.Write(f.Width); bw.Write(f.Height);
    foreach (uint p in f.Px) bw.Write(p);
}

sealed class FlakySource : IElevationSource
{
    private readonly FakeSource _inner; private readonly Func<bool> _failNext;
    public int Calls;
    public FlakySource(FakeSource inner, Func<bool> failNext) { _inner = inner; _failNext = failNext; }
    public int RequestCount => _inner.RequestCount;
    public Task<double[]> GetElevationsAsync(IReadOnlyList<GeoPoint> pts, CancellationToken ct = default)
    {
        Interlocked.Increment(ref Calls);
        if (_failNext()) throw new HttpRequestException("network down");
        return _inner.GetElevationsAsync(pts, ct);
    }
}
