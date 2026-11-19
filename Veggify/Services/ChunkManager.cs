using System.Collections.Concurrent;
using Veggify.Models;

namespace Veggify.Services;

/// <summary>Persistent chunk cache (best-effort: IO failures never break an analysis).</summary>
public interface IChunkStore
{
    bool TryLoad(ChunkKey key, out double[,] heights);
    void Save(ChunkKey key, double[,] heights);
    void Clear();
    (int Files, long Bytes) Usage();
}

/// <summary>Binary files under %LOCALAPPDATA%\Veggify\chunks\{cellM}\{cx}_{cy}.bin (17×17 float32 + header).</summary>
public sealed class DiskChunkStore : IChunkStore
{
    private const int Magic = 0x31434756; // "VGC1"
    private readonly string _root;

    public DiskChunkStore(string? root = null)
    {
        _root = root ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veggify", "chunks");
    }

    private string PathOf(ChunkKey k) => Path.Combine(_root, k.CellM.ToString(), $"{k.Cx}_{k.Cy}.bin");

    public bool TryLoad(ChunkKey key, out double[,] heights)
    {
        heights = null!;
        try
        {
            string path = PathOf(key);
            if (!File.Exists(path)) return false;
            using var br = new BinaryReader(File.OpenRead(path));
            if (br.ReadInt32() != Magic || br.ReadInt32() != Lattice.ChunkSamples) return false;
            var h = new double[Lattice.ChunkSamples, Lattice.ChunkSamples];
            for (int r = 0; r < Lattice.ChunkSamples; r++)
                for (int c = 0; c < Lattice.ChunkSamples; c++) h[r, c] = br.ReadSingle();
            heights = h;
            return true;
        }
        catch { return false; }
    }

    public void Save(ChunkKey key, double[,] heights)
    {
        try
        {
            string path = PathOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            string tmp = path + ".tmp";
            using (var bw = new BinaryWriter(File.Create(tmp)))
            {
                bw.Write(Magic); bw.Write(Lattice.ChunkSamples);
                for (int r = 0; r < Lattice.ChunkSamples; r++)
                    for (int c = 0; c < Lattice.ChunkSamples; c++) bw.Write((float)heights[r, c]);
            }
            File.Move(tmp, path, true);
        }
        catch { /* cache is optional */ }
    }

    public void Clear()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    public (int Files, long Bytes) Usage()
    {
        try
        {
            if (!Directory.Exists(_root)) return (0, 0);
            var files = new DirectoryInfo(_root).GetFiles("*.bin", SearchOption.AllDirectories);
            return (files.Length, files.Sum(f => f.Length));
        }
        catch { return (0, 0); }
    }
}

public sealed class ChunkLoadException : Exception
{
    public ChunkLoadException(IReadOnlyList<ChunkKey> failed, int total, Exception? inner)
        : base($"{failed.Count} of {total} terrain chunks could not be downloaded ({Reason(inner)}). Loaded chunks are cached, so retrying only fetches the missing ones.", inner)
    {
        Failed = failed;
    }
    public IReadOnlyList<ChunkKey> Failed { get; }

    public static string Reason(Exception? ex) => ex switch
    {
        null => "unknown error",
        HttpRequestException { StatusCode: System.Net.HttpStatusCode.TooManyRequests } => "rate limited by Open-Meteo (HTTP 429)",
        HttpRequestException { StatusCode: { } code } => $"HTTP {(int)code}",
        HttpRequestException => "network unreachable",
        TaskCanceledException => "request timed out",
        _ => ex.Message,
    };
}

/// <summary>Outcome of loading a block of chunks; failures are data, not exceptions, so partial results stay usable.</summary>
public sealed record ChunkLoadResult(IReadOnlyDictionary<ChunkKey, LoadedChunk> Loaded, IReadOnlyList<ChunkKey> Failed, Exception? FirstError);

/// <summary>Counters surfaced in the UI status bar.</summary>
public sealed class ChunkStats
{
    public int MemoryHits, DiskHits, Downloads, Failures;
    public int CachedTotal => MemoryHits + DiskHits;
}

/// <summary>
/// Chunk loader: memory cache → disk cache → network. Chunks are fetched concurrently (bounded) and reported one by
/// one so the UI can show a live chunk map. Failed chunks do not abort the others; they are reported together.
/// </summary>
public sealed class ChunkManager
{
    private readonly IElevationSource _source;
    private readonly IChunkStore? _store;
    private readonly ConcurrentDictionary<ChunkKey, TerrainChunk> _memory = new();
    private readonly SemaphoreSlim _slots = new(2);   // chunks downloading at once

    public ChunkManager(IElevationSource source, IChunkStore? store = null)
    {
        _source = source; _store = store;
    }

    public ChunkStats Stats { get; } = new();
    public int ApiRequests => _source.RequestCount;
    public int MemoryCount => _memory.Count;
    public IChunkStore? Store => _store;

    public void ClearMemory() => _memory.Clear();

    public async Task<ChunkLoadResult> LoadAsync(
        IReadOnlyList<ChunkKey> keys, IProgress<ChunkProgress>? progress = null, CancellationToken ct = default)
    {
        int total = keys.Count, done = 0, failed = 0;
        foreach (var k in keys) progress?.Report(new ChunkProgress(k, ChunkState.Queued, 0, total, 0));

        Exception? firstError = null;
        var failedKeys = new ConcurrentBag<ChunkKey>();
        var loaded = new ConcurrentDictionary<ChunkKey, LoadedChunk>();

        async Task One(ChunkKey key)
        {
            try
            {
                var res = await LoadOneAsync(key, progress, total, () => Volatile.Read(ref done), ct);
                loaded[key] = res;
                int d = Interlocked.Increment(ref done);
                progress?.Report(new ChunkProgress(key, res.FromCache ? ChunkState.FromCache : ChunkState.Downloaded, d, total, Volatile.Read(ref failed)));
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                firstError ??= ex;
                failedKeys.Add(key);
                Interlocked.Increment(ref Stats.Failures);
                int f = Interlocked.Increment(ref failed);
                int d = Interlocked.Increment(ref done);
                progress?.Report(new ChunkProgress(key, ChunkState.Failed, d, total, f));
            }
        }

        await Task.WhenAll(keys.Select(One));
        return new ChunkLoadResult(loaded, failedKeys.ToList(), firstError);
    }

    private async Task<LoadedChunk> LoadOneAsync(ChunkKey key, IProgress<ChunkProgress>? progress, int total, Func<int> done, CancellationToken ct)
    {
        if (_memory.TryGetValue(key, out var cached))
        {
            Interlocked.Increment(ref Stats.MemoryHits);
            return new LoadedChunk(cached, true);
        }
        if (_store is not null && _store.TryLoad(key, out var fromDisk))
        {
            Interlocked.Increment(ref Stats.DiskHits);
            var c = new TerrainChunk(key, fromDisk);
            _memory[key] = c;
            return new LoadedChunk(c, true);
        }

        await _slots.WaitAsync(ct);
        try
        {
            progress?.Report(new ChunkProgress(key, ChunkState.Loading, done(), total, 0));
            var points = SamplePoints(key);
            var flat = await _source.GetElevationsAsync(points, ct);
            var h = new double[Lattice.ChunkSamples, Lattice.ChunkSamples];
            for (int r = 0; r < Lattice.ChunkSamples; r++)
                for (int c = 0; c < Lattice.ChunkSamples; c++) h[r, c] = flat[r * Lattice.ChunkSamples + c];
            _store?.Save(key, h);
            Interlocked.Increment(ref Stats.Downloads);
            var chunk = new TerrainChunk(key, h);
            _memory[key] = chunk;
            return new LoadedChunk(chunk, false);
        }
        finally { _slots.Release(); }
    }

    /// <summary>Lattice sample positions of one chunk in row-major order (row 0 = north edge).</summary>
    public static List<GeoPoint> SamplePoints(ChunkKey key)
    {
        var pts = new List<GeoPoint>(Lattice.ChunkSamples * Lattice.ChunkSamples);
        int lat0 = key.Cy * Lattice.ChunkCells;   // south edge index
        int lon0 = key.Cx * Lattice.ChunkCells;   // west edge index
        for (int r = 0; r < Lattice.ChunkSamples; r++)
            for (int c = 0; c < Lattice.ChunkSamples; c++)
                pts.Add(new GeoPoint(Lattice.Lat(lat0 + (Lattice.ChunkCells - r), key.CellM), Lattice.Lon(lon0 + c, key.CellM)));
        return pts;
    }
}

/// <summary>Builds a stitched <see cref="TerrainGrid"/> from a square block of chunks around the requested centre.</summary>
public sealed class ChunkedTerrainProvider : ITerrainProvider
{
    public ChunkedTerrainProvider(ChunkManager manager) => Chunks = manager;
    public ChunkManager Chunks { get; }

    /// <summary>Chunks of the analysed block in row-major order (north-west first) plus the chunk containing the centre.</summary>
    public static (List<ChunkKey> Keys, ChunkKey Middle) PlanKeys(GeoPoint center, TerrainOptions options)
    {
        options = options.Normalize();
        int k = options.ChunksPerSide, cell = options.CellMeters;
        var mid = Lattice.ChunkOf(center, cell);
        int cx0 = mid.Cx - (k - 1) / 2;       // west-most column of chunks
        int cyTop = mid.Cy + (k - 1) / 2;     // north-most row of chunks
        var keys = new List<ChunkKey>(k * k);
        for (int row = 0; row < k; row++)
            for (int col = 0; col < k; col++)
                keys.Add(new ChunkKey(cx0 + col, cyTop - row, cell));
        return (keys, mid);
    }

    public async Task<TerrainGrid> GetTerrainAsync(GeoPoint center, TerrainOptions options,
                                                   IProgress<ChunkProgress>? progress = null, CancellationToken ct = default)
    {
        options = options.Normalize();
        int k = options.ChunksPerSide, cell = options.CellMeters;
        var (keys, mid) = PlanKeys(center, options);
        int cx0 = keys[0].Cx, cyTop = keys[0].Cy;   // keys[0] is the north-west chunk

        // Load the chunks nearest to the centre first so the middle of the map appears early.
        var order = keys.OrderBy(q => Math.Abs(q.Cx - mid.Cx) + Math.Abs(q.Cy - mid.Cy)).ToList();
        var result = await Chunks.LoadAsync(order, progress, ct);
        var loaded = result.Loaded;
        if (loaded.Count == 0) throw new ChunkLoadException(result.Failed, keys.Count, result.FirstError);

        // Partial failure: fill each missing chunk with an inverse-distance estimate from the chunks that did load,
        // so the dashboard still works. Estimated chunks are flagged and re-fetched on the next retry (the rest is cached).
        var estimated = new Dictionary<ChunkKey, TerrainChunk>();
        foreach (var miss in result.Failed)
        {
            double wSum = 0, vSum = 0;
            foreach (var (k2, lc) in loaded)
            {
                double dist = Math.Max(1, Math.Sqrt(Math.Pow(k2.Cx - miss.Cx, 2) + Math.Pow(k2.Cy - miss.Cy, 2)));
                double w = 1.0 / (dist * dist);
                wSum += w; vSum += w * lc.Chunk.Mean;
            }
            double mean = vSum / wSum;
            var flat = new double[Lattice.ChunkSamples, Lattice.ChunkSamples];
            for (int r = 0; r < Lattice.ChunkSamples; r++)
                for (int c = 0; c < Lattice.ChunkSamples; c++) flat[r, c] = mean;
            estimated[miss] = new TerrainChunk(miss, flat);
        }

        int size = k * Lattice.ChunkCells + 1;
        var grid = new double[size, size];
        var placements = new List<ChunkPlacement>(k * k);
        foreach (var key in keys)   // row-major, north-west first
        {
            bool isEstimate = estimated.TryGetValue(key, out var est);
            TerrainChunk chunk; bool fromCache;
            if (isEstimate) { chunk = est!; fromCache = false; }
            else { var lc = loaded[key]; chunk = lc.Chunk; fromCache = lc.FromCache; }
            int col0 = (key.Cx - cx0) * Lattice.ChunkCells;
            int row0 = (cyTop - key.Cy) * Lattice.ChunkCells;
            for (int r = 0; r < Lattice.ChunkSamples; r++)
                for (int c = 0; c < Lattice.ChunkSamples; c++)
                    grid[row0 + r, col0 + c] = chunk.Heights[r, c];
            placements.Add(new ChunkPlacement(chunk, col0, row0, fromCache, isEstimate));
        }

        int originLon = cx0 * Lattice.ChunkCells;
        int originLat = cyTop * Lattice.ChunkCells + Lattice.ChunkCells;
        var map = new ChunkMap(cell, k, k, originLon, originLat, placements);
        return new TerrainGrid(center, options.SideKm, grid, map);
    }
}
