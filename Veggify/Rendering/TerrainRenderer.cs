using Veggify.Models;

namespace Veggify.Rendering;

public enum ViewMode { Surface3D, TopoMap }

/// <summary>Camera / interaction state owned by the viewer control.</summary>
public sealed class ViewState
{
    public ViewMode Mode { get; set; } = ViewMode.Surface3D;
    public double Yaw { get; set; } = 0.6;
    public double Pitch { get; set; } = 0.95;
    public double Zoom { get; set; } = 1.0;
    /// <summary>Pan as a fraction of the viewport width / height (resolution independent).</summary>
    public double PanX { get; set; }
    public double PanY { get; set; }

    public const double MapPitch = Math.PI / 2;

    public void Reset()
    {
        Zoom = 1; PanX = 0; PanY = 0;
        if (Mode == ViewMode.TopoMap) { Yaw = 0; Pitch = MapPitch; } else { Yaw = 0.6; Pitch = 0.95; }
    }

    public void SetMode(ViewMode mode)
    {
        Mode = mode;
        Reset();
    }
}

public sealed class RenderOptions
{
    public bool ShowContours { get; set; } = true;
    /// <summary>Contour interval in metres; 0 = automatic.</summary>
    public double ContourInterval { get; set; }
    public bool ShowChunkBorders { get; set; }
    public bool ShowLabels { get; set; } = true;
    public bool Wireframe { get; set; }
    /// <summary>Mesh decimation (1 = every vertex). Used while dragging for responsiveness.</summary>
    public int Lod { get; set; } = 1;
    public bool CollectLabels { get; set; } = true;
}

public sealed record ContourLabel(float X, float Y, string Text);
public sealed record RenderStats(double ContourInterval, int Triangles, int ContourPolylines, int ContourPoints, IReadOnlyList<ContourLabel> Labels);

public sealed record PickInfo(double Col, double Row, double ElevationM, double SlopeDeg, double AspectDeg, ChunkKey? Chunk);

/// <summary>
/// Orthographic software renderer for a <see cref="TerrainGrid"/>: Gouraud-shaded hillshade mesh, contour lines
/// draped on the surface (taken from the per-chunk contour cache), chunk borders, and elevation labels.
/// </summary>
public sealed class TerrainRenderer
{
    private TerrainGrid? _t;
    private Func<int, int, uint>? _colorizer;
    private uint[,]? _base;      // per-vertex base colour
    private float[,]? _shade;    // per-vertex hillshade factor
    private double _exag = 3;
    private double _bias = 0.003;

    // last camera (for projection queries after Render)
    private double _cx, _cy, _scale, _cyaw, _syaw, _cp, _sp;
    private int _fw, _fh;

    public uint Background { get; set; } = Px.Rgb(244, 246, 243);
    /// <summary>3-D view backdrop: soft cream at the top fading to sage.</summary>
    public uint BackdropTop { get; set; } = Px.Rgb(247, 245, 238);
    public uint BackdropBottom { get; set; } = Px.Rgb(222, 232, 222);
    /// <summary>Metres represented by one frame pixel in the top-down map (valid after <see cref="Render"/>).</summary>
    public double MetersPerFramePixel => _t is null || _scale <= 0 ? 0 : _t.SideKm * 1000.0 / _scale;
    /// <summary>On-screen angle (degrees clockwise from up) of geographic north. Valid after <see cref="Render"/>.</summary>
    public double NorthAngleDeg => Math.Atan2(-_syaw, _cyaw * _sp) * 180 / Math.PI;
    public uint ContourColor { get; set; } = Px.Rgb(78, 52, 30);
    public uint IndexContourColor { get; set; } = Px.Rgb(52, 32, 16);

    public TerrainGrid? Terrain => _t;

    public void SetTerrain(TerrainGrid? t)
    {
        _t = t;
        RebuildColors();
        RebuildShade();
    }

    public void SetColorizer(Func<int, int, uint>? f)
    {
        _colorizer = f;
        RebuildColors();
    }

    public void SetExaggeration(double e)
    {
        _exag = Math.Max(0.1, e);
        RebuildShade();
    }

    // ---------- precomputation ----------
    private void RebuildColors()
    {
        if (_t is null) { _base = null; return; }
        int n = _t.Size;
        _base = new uint[n, n];
        double range = Math.Max(_t.ReliefMeters, 1);
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                if (_colorizer is null) { _base[r, c] = Ramps.Height((_t[r, c] - _t.MinElevation) / range); continue; }
                // average the (up to four) cells touching this vertex
                int sr = 0, sg = 0, sb = 0, k = 0;
                for (int dr = -1; dr <= 0; dr++)
                    for (int dc = -1; dc <= 0; dc++)
                    {
                        int rr = r + dr, cc = c + dc;
                        if (rr < 0 || cc < 0 || rr > n - 2 || cc > n - 2) continue;
                        uint px = _colorizer(rr, cc);
                        sr += Px.R(px); sg += Px.G(px); sb += Px.B(px); k++;
                    }
                _base[r, c] = k == 0 ? Px.Rgb(128, 128, 128) : Px.Rgb(sr / k, sg / k, sb / k);
            }
    }

    private void RebuildShade()
    {
        if (_t is null) { _shade = null; return; }
        int n = _t.Size;
        _shade = new float[n, n];
        double cell = _t.CellMeters;
        // light from the north-west, 45° elevation-ish
        double lx = -0.5, ly = -0.5, lz = 0.7;
        double ll = Math.Sqrt(lx * lx + ly * ly + lz * lz);
        lx /= ll; ly /= ll; lz /= ll;
        double sumAbs = 0; int cnt = 0;
        for (int r = 0; r < n; r++)
            for (int c = 0; c < n; c++)
            {
                int r0 = Math.Max(r - 1, 0), r1 = Math.Min(r + 1, n - 1), c0 = Math.Max(c - 1, 0), c1 = Math.Min(c + 1, n - 1);
                double dzdx = (_t[r, c1] - _t[r, c0]) / ((c1 - c0) * cell) * _exag;
                double dzdy = (_t[r1, c] - _t[r0, c]) / ((r1 - r0) * cell) * _exag; // y grows southwards
                double nl = Math.Sqrt(dzdx * dzdx + dzdy * dzdy + 1);
                double dot = (-dzdx * lx + -dzdy * ly + lz) / nl;
                _shade[r, c] = (float)(0.50 + 0.72 * Math.Pow(Math.Max(0, dot), 0.9));
                if (c < n - 1) { sumAbs += Math.Abs(_t[r, c + 1] - _t[r, c]); cnt++; }
            }
        double avgDelta = cnt > 0 ? sumAbs / cnt : 0;
        _bias = 0.002 + 2.5 * avgDelta * _exag / (_t.SideKm * 1000.0);
    }

    // ---------- projection ----------
    private void SetCamera(ViewState v, int w, int h)
    {
        _fw = w; _fh = h;
        bool map = v.Mode == ViewMode.TopoMap;
        double yaw = map ? 0 : v.Yaw, pitch = map ? ViewState.MapPitch : v.Pitch;
        _cyaw = Math.Cos(yaw); _syaw = Math.Sin(yaw); _cp = Math.Cos(pitch); _sp = Math.Sin(pitch);
        _scale = (map ? Math.Min(w, h) * 0.92 : Math.Min(w, h * 1.3) * 0.82) * v.Zoom;
        _cx = w / 2.0 + v.PanX * w; _cy = h / 2.0 + v.PanY * h;   // pan is stored as a fraction of the frame
    }

    private (float X, float Y, float Z) Proj(double col, double row, double heightM)
    {
        var t = _t!;
        int n = t.Size;
        double u = col / (n - 1.0) - 0.5, v = row / (n - 1.0) - 0.5;
        double y = (heightM - t.MeanElevation) / (t.SideKm * 1000.0) * _exag;
        double x1 = u * _cyaw + v * _syaw;
        double z1 = -u * _syaw + v * _cyaw;
        double y2 = y * _cp - z1 * _sp;
        double z2 = y * _sp + z1 * _cp;
        return ((float)(_cx + x1 * _scale), (float)(_cy - y2 * _scale), (float)z2);
    }

    /// <summary>Screen position (frame pixels) of a grid coordinate at its terrain height. Valid after <see cref="Render"/>.</summary>
    public (float X, float Y) ProjectGrid(double col, double row)
    {
        if (_t is null) return (0, 0);
        var p = Proj(col, row, _t.ElevationAt(col, row));
        return (p.X, p.Y);
    }

    /// <summary>Inverse mapping for the top-down map: frame pixel → terrain sample. Null outside the map or in 3-D mode.</summary>
    public PickInfo? Pick(ViewState v, double px, double py, int w, int h)
    {
        if (_t is null || v.Mode != ViewMode.TopoMap) return null;
        SetCamera(v, w, h);
        double x1 = (px - _cx) / _scale, z1 = (py - _cy) / _scale;   // pitch = 90°, yaw = 0
        double u = x1 * _cyaw - z1 * _syaw, vv = x1 * _syaw + z1 * _cyaw;
        int n = _t.Size;
        double col = (u + 0.5) * (n - 1), row = (vv + 0.5) * (n - 1);
        if (col < 0 || row < 0 || col > n - 1 || row > n - 1) return null;
        int rc = (int)Math.Round(row), cc = (int)Math.Round(col);
        var pl = _t.Chunks?.PlacementAt(Math.Min(col, n - 1.001), Math.Min(row, n - 1.001));
        return new PickInfo(col, row, _t.ElevationAt(col, row), _t.SlopeDeg(rc, cc), _t.AspectDeg(rc, cc), pl?.Chunk.Key);
    }

    // ---------- rendering ----------
    public RenderStats Render(PixelFrame f, ViewState view, RenderOptions opt)
    {
        bool is3d = view.Mode == ViewMode.Surface3D;
        if (is3d) f.ClearGradient(BackdropTop, BackdropBottom); else f.Clear(Background);
        if (_t is null || _base is null || _shade is null) return new RenderStats(0, 0, 0, 0, Array.Empty<ContourLabel>());
        SetCamera(view, f.Width, f.Height);

        int n = _t.Size;
        double floorM = _t.MinElevation - Math.Max(0.18 * _t.ReliefMeters, 0.04 * _t.SideKm * 1000.0 / _exag);
        if (is3d) DrawGroundShadow(f, floorM);
        int step = Math.Max(1, opt.Lod);
        var idx = new List<int>();
        for (int i = 0; i < n - 1; i += step) idx.Add(i);
        idx.Add(n - 1);
        int m = idx.Count;

        var verts = new Vtx[m, m];
        for (int a = 0; a < m; a++)
            for (int b = 0; b < m; b++)
            {
                int r = idx[a], c = idx[b];
                var p = Proj(c, r, _t[r, c]);
                float s = _shade[r, c];
                uint col = _base[r, c];
                // warm highlights, cool shadows
                float k = Math.Clamp((s - 0.85f) / 0.45f, -1f, 1f);
                float rr = Px.R(col) * s * (1 + 0.04f * k), gg = Px.G(col) * s, bb = Px.B(col) * s * (1 - 0.05f * k) + (k < 0 ? -k * 12f : 0f);
                verts[a, b] = new Vtx(p.X, p.Y, p.Z, rr, gg, bb);
            }

        int tris = 0;
        for (int a = 0; a < m - 1; a++)
            for (int b = 0; b < m - 1; b++)
            {
                Raster.FillTriangle(f, verts[a, b], verts[a, b + 1], verts[a + 1, b + 1]);
                Raster.FillTriangle(f, verts[a, b], verts[a + 1, b + 1], verts[a + 1, b]);
                tris += 2;
            }

        if (is3d) DrawWalls(f, idx, floorM);

        bool map = view.Mode == ViewMode.TopoMap;
        bool depth = !map;           // in the top-down map nothing can hide a line
        float bias = (float)_bias;

        if (opt.Wireframe) DrawWireframe(f, verts, m);

        double interval = opt.ContourInterval > 0 ? opt.ContourInterval : ContourGenerator.AutoInterval(_t.ReliefMeters);
        int polylines = 0, points = 0;
        var labels = new List<ContourLabel>();

        if (opt.ShowContours && _t.Chunks is { } cmap)
        {
            var taken = new HashSet<(int, int)>();
            foreach (var pl in cmap.Placements)
            {
                foreach (var line in pl.Chunk.GetContours(interval).Lines)
                {
                    var pts = line.Points;
                    uint color = line.IsIndex ? IndexContourColor : ContourColor;
                    float alpha = line.IsIndex ? 0.85f : 0.36f;
                    var prev = Proj(pl.Col0 + pts[0].X, pl.Row0 + pts[0].Y, line.Level);
                    for (int i = 1; i < pts.Length; i++)
                    {
                        var cur = Proj(pl.Col0 + pts[i].X, pl.Row0 + pts[i].Y, line.Level);
                        Raster.Line(f, prev.X, prev.Y, prev.Z, cur.X, cur.Y, cur.Z, color, alpha, bias, depth, line.IsIndex);
                        prev = cur;
                    }
                    polylines++; points += pts.Length;

                    if (opt.CollectLabels && opt.ShowLabels && line.IsIndex && pts.Length >= 10 && labels.Count < 70)
                    {
                        var mid = pts[pts.Length / 2];
                        var lp = Proj(pl.Col0 + mid.X, pl.Row0 + mid.Y, line.Level);
                        int ix = (int)lp.X, iy = (int)lp.Y;
                        bool inside = ix > 14 && iy > 10 && ix < f.Width - 14 && iy < f.Height - 10;
                        bool visible = inside && (!depth || lp.Z + bias >= f.Z[iy * f.Width + ix]);
                        if (visible && taken.Add((ix / 64, iy / 40)))
                            labels.Add(new ContourLabel(lp.X, lp.Y, line.Level.ToString("0")));
                    }
                }
            }
        }

        if (opt.ShowChunkBorders && _t.Chunks is { } map2) DrawChunkBorders(f, map2, depth, bias);
        return new RenderStats(interval, tris, polylines, points, labels);
    }

    /// <summary>Soft drop shadow under the terrain block (drawn first; blends into the backdrop only).</summary>
    private void DrawGroundShadow(PixelFrame f, double floorM)
    {
        int n = _t!.Size;
        var corners = new[] { Proj(0, 0, floorM), Proj(n - 1, 0, floorM), Proj(n - 1, n - 1, floorM), Proj(0, n - 1, floorM) };
        float minX = corners.Min(c => c.X), maxX = corners.Max(c => c.X), minY = corners.Min(c => c.Y), maxY = corners.Max(c => c.Y);
        float cx = (minX + maxX) / 2, cy = (minY + maxY) / 2 + (maxY - minY) * 0.10f;
        float rx = (maxX - minX) / 2 * 1.12f, ry = (maxY - minY) / 2 * 1.18f;
        if (rx < 8 || ry < 8) return;
        int x0 = Math.Max(0, (int)(cx - rx)), x1 = Math.Min(f.Width - 1, (int)(cx + rx));
        int y0 = Math.Max(0, (int)(cy - ry)), y1 = Math.Min(f.Height - 1, (int)(cy + ry));
        uint dark = Px.Rgb(40, 52, 44);
        for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                float dx = (x - cx) / rx, dy = (y - cy) / ry, d = dx * dx + dy * dy;
                if (d >= 1) continue;
                float a = 0.26f * (1 - d) * (1 - d);
                int i = y * f.Width + x;
                f.Px[i] = Px.Blend(f.Px[i], dark, a);
            }
    }

    /// <summary>Earth-coloured side walls so the terrain reads as a solid block.</summary>
    private void DrawWalls(PixelFrame f, List<int> idx, double floorM)
    {
        var t = _t!;
        int n = t.Size;
        uint bottom = Px.Rgb(74, 56, 44);

        Vtx Top(int r, int c, float lit)
        {
            var p = Proj(c, r, t[r, c]);
            uint col = Px.Lerp(_base![r, c], Px.Rgb(120, 92, 70), 0.55);
            return new Vtx(p.X, p.Y, p.Z, Px.R(col) * lit, Px.G(col) * lit, Px.B(col) * lit);
        }
        Vtx Bot(int r, int c, float lit)
        {
            var p = Proj(c, r, floorM);
            return new Vtx(p.X, p.Y, p.Z, Px.R(bottom) * lit, Px.G(bottom) * lit, Px.B(bottom) * lit);
        }
        void Strip(Func<int, (int R, int C)> at, float lit)
        {
            for (int i = 0; i < idx.Count - 1; i++)
            {
                var (r0, c0) = at(idx[i]); var (r1, c1) = at(idx[i + 1]);
                Vtx a = Top(r0, c0, lit), b = Top(r1, c1, lit), c = Bot(r1, c1, lit), d = Bot(r0, c0, lit);
                Raster.FillTriangle(f, a, b, c);
                Raster.FillTriangle(f, a, c, d);
            }
        }
        // light comes from the north-west: north and west faces are lit, south and east faces are in shade
        Strip(i => (0, i), 1.00f);          // north
        Strip(i => (n - 1, i), 0.72f);      // south
        Strip(i => (i, 0), 0.92f);          // west
        Strip(i => (i, n - 1), 0.66f);      // east
    }

    private void DrawWireframe(PixelFrame f, Vtx[,] v, int m)
    {
        uint c = Px.Rgb(40, 40, 40);
        for (int a = 0; a < m; a++)
            for (int b = 0; b < m; b++)
            {
                if (b < m - 1) Raster.Line(f, v[a, b].X, v[a, b].Y, v[a, b].Z, v[a, b + 1].X, v[a, b + 1].Y, v[a, b + 1].Z, c, 0.25f, 0.003f, true);
                if (a < m - 1) Raster.Line(f, v[a, b].X, v[a, b].Y, v[a, b].Z, v[a + 1, b].X, v[a + 1, b].Y, v[a + 1, b].Z, c, 0.25f, 0.003f, true);
            }
    }

    private void DrawChunkBorders(PixelFrame f, ChunkMap map, bool depth, float bias)
    {
        var t = _t!;
        int n = t.Size;
        uint color = Px.Rgb(255, 255, 255), shadow = Px.Rgb(20, 20, 20);
        int cells = Lattice.ChunkCells;

        void Seg(double c0, double r0, double c1, double r1)
        {
            var p0 = Proj(c0, r0, t[(int)r0, (int)c0]);
            var p1 = Proj(c1, r1, t[(int)r1, (int)c1]);
            Raster.Line(f, p0.X + 1, p0.Y + 1, p0.Z, p1.X + 1, p1.Y + 1, p1.Z, shadow, 0.30f, bias, depth);
            Raster.Line(f, p0.X, p0.Y, p0.Z, p1.X, p1.Y, p1.Z, color, 0.70f, bias, depth);
        }

        for (int k = 0; k <= map.ChunksX; k++)
        {
            int col = k * cells;
            for (int r = 0; r < n - 1; r++) Seg(col, r, col, r + 1);
        }
        for (int k = 0; k <= map.ChunksY; k++)
        {
            int row = k * cells;
            for (int c = 0; c < n - 1; c++) Seg(c, row, c + 1, row);
        }
    }
}
