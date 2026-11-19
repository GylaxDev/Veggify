# Veggify – Data Structures

## Core structures

| Structure | Type | Shape | Purpose |
|-----------|------|-------|---------|
| Elevation raster | `double[16,16]` inside `TerrainGrid` | row 0 = north, col 0 = west | O(1) cell lookup, slope by central differences, quad mesh for 3D |
| Climate normal | `IReadOnlyList<MonthlyClimate>` (exactly 12) | index = month − 1 | Monthly mean temp (°C) and rainfall (mm) |
| Crop tolerance | `Tolerance` (`readonly record struct`, 4 doubles) | AbsMin ≤ OptMin ≤ OptMax ≤ AbsMax | Trapezoid membership function → score 0..1 |
| Crop catalog | `IReadOnlyList<Crop>` (11 items) | polymorphic list | Iterated by the planner |
| Rule set | `IReadOnlyList<ISuitabilityRule>` | 4 rules, weights sum to 1.0 | Weighted scoring |
| Ranking | `IReadOnlyList<SuitabilityResult>` | sorted descending by score | Grades card, list |
| Forecast | `IReadOnlyList<MonthlyForecast>` (12) | (Month, Score, Yield) | Forecast chart |
| Inventory | `ObservableCollection<InventoryItem>` | insertion order | Bound to `ListView` |
| 3D scene | `Point[n,n]` + `List<Quad>` sorted by depth | (n−1)² quads | Painter's algorithm |

## Records / classes

```mermaid
erDiagram
    TERRAINGRID ||--o{ CELL : contains
    TERRAINGRID { GeoPoint Center  double SideKm  int Size  double MinElev  double MaxElev  double MeanSlope }
    CLIMATEPROFILE ||--|{ MONTHLYCLIMATE : "12 months"
    MONTHLYCLIMATE { int Month  double MeanTempC  double RainfallMm }
    CROP { string Name  string LocalName  Tolerance Elevation  Tolerance Temperature  Tolerance Rainfall  double MaxSlopeDeg  int DaysToHarvest  double Yield  double Price  double Cost }
    CROP ||--o{ SUITABILITYRESULT : "evaluated as"
    SUITABILITYRESULT ||--|{ RULEOUTCOME : has
    SUITABILITYRESULT { double Score  Grade Grade }
    CROP ||--|{ MONTHLYFORECAST : "predicted by"
    INVENTORYITEM { string Name  string Category  double Quantity  string Unit  double UnitCost }
```

## Algorithms

* **Lapse-rate correction:** `T(h) = T_ref − 0.0065 · (h − h_ref)`; `h_ref` is the elevation of the weather-model grid cell returned by the API.
* **Tolerance score:** 0 outside `[AbsMin, AbsMax]`, 1 inside `[OptMin, OptMax]`, linear in between.
* **Suitability:** `weighted = Σ wᵢ·sᵢ / Σ wᵢ`; `score = 0` if any `sᵢ = 0`, else `weighted · (0.6 + 0.4·min sᵢ)` (law of the minimum).
* **Grades:** A ≥ 0.80, B ≥ 0.60, C ≥ 0.40, D ≥ 0.20, E < 0.20.
* **Planting forecast:** for start month *m* and window `⌈days/30⌉` months, average temperature and annualised rainfall over the window, re-evaluate, yield = `potential · score^1.3`.
* **Climate type (simplified Köppen):** 0 dry months (<60 mm) = Af, 1–3 = Am, ≥4 = Aw.
* **3D projection:** yaw/pitch rotation, orthographic projection, quads sorted by mean depth (far → near), Lambert shading from the NW.
* **Complexity:** ranking O(crops × rules); per-cell suitability map O(n² × rules); render O(n² log n).

## Data sources

| Data | Source |
|------|--------|
| Place search | OpenStreetMap Nominatim |
| Elevation | Open-Meteo Elevation API (Copernicus DEM GLO-90) |
| Climate normals | Open-Meteo Historical API (last 3 full years) |
| Current weather | Open-Meteo Forecast API |

## Chunking and contours (v1.1)
| Structure | Purpose |
|---|---|
| `Lattice` | Absolute sampling lattice: index i = i * cell / 111.32 km degrees; chunk = 16x16 cells (17x17 samples, shared borders) |
| `ChunkKey(Cx, Cy, CellM)` | Identity of a chunk; also the cache file name |
| `TerrainChunk` | 17x17 `double[,]` heights, min/max/mean, lazily cached `ContourSet` per interval |
| `ChunkMap` / `ChunkPlacement` | Layout of chunks inside the stitched `TerrainGrid` (column/row offsets, cache origin) |
| `ChunkManager` | Memory (`ConcurrentDictionary`) -> disk (`IChunkStore`) -> network; bounded concurrency, progress events |
| `ContourSet` / `ContourLine` | Polylines per level; marching squares + edge-id chaining + Chaikin smoothing that keeps open end points |
| `WeatherReport` | Current + 168 `HourlyPoint` + 7 `DailyPoint` (soil, ET0, VPD, UV, radiation) |
