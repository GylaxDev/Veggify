namespace Veggify.Models;

/// <summary>Identifies one terrain chunk on the absolute lattice. Cy grows northwards, Cx eastwards.</summary>
public readonly record struct ChunkKey(int Cx, int Cy, int CellM)
{
    public override string ToString() => $"({Cx},{Cy})@{CellM}m";
}

/// <summary>
/// Absolute sampling lattice shared by every analysis: lattice index i maps to degrees i * step, so chunks are
/// reusable across sessions and neighbouring chunks line up exactly. One degree = 111.32 km (lon scaled by ~1 %
/// at Indonesian latitudes is accepted).
/// </summary>
public static class Lattice
{
    public const int ChunkCells = 16;
    public const int ChunkSamples = ChunkCells + 1;
    public const double MetersPerDegree = 111_320.0;

    public static double StepDeg(int cellM) => cellM / MetersPerDegree;
    public static int LonIndex(double lon, int cellM) => (int)Math.Round(lon / StepDeg(cellM));
    public static int LatIndex(double lat, int cellM) => (int)Math.Round(lat / StepDeg(cellM));
    public static double Lon(int idx, int cellM) => idx * StepDeg(cellM);
    public static double Lat(int idx, int cellM) => idx * StepDeg(cellM);
    public static double ChunkKm(int cellM) => ChunkCells * cellM / 1000.0;
    public static int FloorDiv(int a, int b) => (int)Math.Floor(a / (double)b);

    public static ChunkKey ChunkOf(GeoPoint p, int cellM) =>
        new(FloorDiv(LonIndex(p.Longitude, cellM), ChunkCells), FloorDiv(LatIndex(p.Latitude, cellM), ChunkCells), cellM);
}

/// <summary>User-selectable terrain sampling: resolution and number of chunks per side of the analysed block.</summary>
public sealed record TerrainOptions(int CellMeters = 200, int ChunksPerSide = 3)
{
    public const int MaxChunksPerSide = 9;
    public static readonly IReadOnlyList<int> CellChoices = new[] { 100, 200, 400 };

    public int Chunks => ChunksPerSide * ChunksPerSide;
    public double ChunkKm => Lattice.ChunkKm(CellMeters);
    public double SideKm => ChunksPerSide * ChunkKm;
    public int SamplesPerChunk => Lattice.ChunkSamples * Lattice.ChunkSamples;
    public int RequestsPerChunk => (SamplesPerChunk + 99) / 100;
    public int EstimatedRequests => Chunks * RequestsPerChunk;

    public TerrainOptions Normalize() => this with
    {
        CellMeters = CellChoices.OrderBy(c => Math.Abs(c - CellMeters)).First(),
        ChunksPerSide = Math.Clamp(ChunksPerSide, 1, MaxChunksPerSide),
    };
}

public enum ChunkState { Queued, Loading, FromCache, Downloaded, Failed }

/// <summary>Progress notification for a single chunk plus overall counters.</summary>
public sealed record ChunkProgress(ChunkKey Key, ChunkState State, int Done, int Total, int Failed);

/// <summary>A square elevation tile of 17×17 samples (16×16 cells). Row 0 = north, column 0 = west.</summary>
public sealed class TerrainChunk
{
    private readonly Dictionary<double, ContourSet> _contours = new();
    private readonly object _gate = new();

    public TerrainChunk(ChunkKey key, double[,] heights)
    {
        if (heights.GetLength(0) != Lattice.ChunkSamples || heights.GetLength(1) != Lattice.ChunkSamples)
            throw new ArgumentException("Chunk must hold 17x17 samples.", nameof(heights));
        Key = key; Heights = heights;
        double min = double.MaxValue, max = double.MinValue, sum = 0;
        foreach (double v in heights) { min = Math.Min(min, v); max = Math.Max(max, v); sum += v; }
        Min = min; Max = max; Mean = sum / heights.Length;
    }

    public ChunkKey Key { get; }
    public double[,] Heights { get; }
    public double Min { get; }
    public double Max { get; }
    public double Mean { get; }

    public GeoPoint NorthWest => new(Lattice.Lat((Key.Cy + 1) * Lattice.ChunkCells, Key.CellM),
                                     Lattice.Lon(Key.Cx * Lattice.ChunkCells, Key.CellM));
    public GeoPoint Center => new(Lattice.Lat(Key.Cy * Lattice.ChunkCells + Lattice.ChunkCells / 2, Key.CellM),
                                  Lattice.Lon(Key.Cx * Lattice.ChunkCells + Lattice.ChunkCells / 2, Key.CellM));

    /// <summary>Contour lines for this chunk; computed lazily per interval and cached.</summary>
    public ContourSet GetContours(double interval)
    {
        lock (_gate)
        {
            if (!_contours.TryGetValue(interval, out var set))
                _contours[interval] = set = ContourGenerator.Generate(Heights, interval);
            return set;
        }
    }
}

/// <summary>A chunk positioned inside the stitched analysis grid (offsets in grid cells).</summary>
/// <param name="FromCache">True when this chunk was served from the memory or disk cache for this analysis.</param>
public sealed record ChunkPlacement(TerrainChunk Chunk, int Col0, int Row0, bool FromCache = false, bool Estimated = false);

/// <summary>Result of loading one chunk: the data plus where it came from.</summary>
public sealed record LoadedChunk(TerrainChunk Chunk, bool FromCache);

/// <summary>Describes how a <see cref="TerrainGrid"/> was assembled from chunks.</summary>
public sealed class ChunkMap
{
    public ChunkMap(int cellM, int chunksX, int chunksY, int originLonIdx, int originLatIdx, IReadOnlyList<ChunkPlacement> placements)
    {
        CellM = cellM; ChunksX = chunksX; ChunksY = chunksY;
        OriginLonIdx = originLonIdx; OriginLatIdx = originLatIdx; Placements = placements;
    }

    public int CellM { get; }
    public int ChunksX { get; }
    public int ChunksY { get; }
    /// <summary>Lattice longitude index of grid column 0 (west edge).</summary>
    public int OriginLonIdx { get; }
    /// <summary>Lattice latitude index of grid row 0 (north edge).</summary>
    public int OriginLatIdx { get; }
    public IReadOnlyList<ChunkPlacement> Placements { get; }
    public int CachedCount => Placements.Count(p => p.FromCache);
    /// <summary>Chunks that could not be downloaded and were filled with an interpolated estimate.</summary>
    public int EstimatedCount => Placements.Count(p => p.Estimated);

    public ChunkPlacement? PlacementAt(double col, double row)
    {
        int cc = (int)Math.Floor(col / Lattice.ChunkCells), cr = (int)Math.Floor(row / Lattice.ChunkCells);
        if (cc < 0 || cr < 0 || cc >= ChunksX || cr >= ChunksY) return null;
        return Placements[cr * ChunksX + cc];
    }

    /// <summary>Fractional grid coordinates (col, row) of a geographic point.</summary>
    public (double Col, double Row) ToGrid(GeoPoint p)
    {
        double step = Lattice.StepDeg(CellM);
        return (p.Longitude / step - OriginLonIdx, OriginLatIdx - p.Latitude / step);
    }
}
