# Veggify – Use Case Model

**Actor:** Farmer / Planner (primary). **External systems:** OpenStreetMap Nominatim (place search), Open-Meteo (Copernicus DEM elevation, climate archive, current weather).

```mermaid
flowchart LR
    F(["👤 Farmer / Planner"])
    subgraph Veggify
        UC1([UC1 Search / choose location])
        UC2([UC2 Analyze terrain])
        UC3([UC3 View 3D terrain])
        UC4([UC4 View climate trends])
        UC5([UC5 Rank suitable crops])
        UC6([UC6 Predict planting month])
        UC7([UC7 Estimate finance])
        UC8([UC8 Manage inventory])
        UC9([UC9 Generate report])
        UC10([UC10 View weather])
    end
    OSM[["OpenStreetMap Nominatim"]]
    OM[["Open-Meteo API"]]

    F --> UC1 & UC2 & UC3 & UC5 & UC6 & UC8 & UC9 & UC4 & UC7 & UC10
    UC1 -.uses.-> OSM
    UC2 -.uses.-> OM
    UC4 -.uses.-> OM
    UC10 -.uses.-> OM
    UC2 -. include .-> UC4
    UC5 -. include .-> UC2
    UC6 -. include .-> UC5
    UC7 -. include .-> UC6
    UC3 -. extend: colour by suitability .-> UC5
```

## Use case descriptions

| ID | Use case | Main flow | Result |
|----|----------|-----------|--------|
| UC1 | Search / choose location | Type a place name (Nominatim) or pick a preset | Target `GeoPoint` + label |
| UC2 | Analyze terrain | Sample 16×16 elevation lattice, download climate normals, adjust temperature by lapse rate (6.5 °C/km) | `TerrainGrid`, `ClimateProfile`, `SiteConditions` |
| UC3 | View 3D terrain | Orbit (drag), zoom (wheel), set height exaggeration, optional suitability overlay | Rendered mesh |
| UC4 | View climate trends | Monthly rainfall bars, climate class (Af/Am/Aw) | Dashboard "Data Trends" |
| UC5 | Rank suitable crops | Evaluate every `Crop` with the rule set → grade A–E | Ranked list, "Grades" card |
| UC6 | Predict planting month | For each start month, average temp/rain over the crop's growth window and re-score | 12-month forecast |
| UC7 | Estimate finance | Yield × price − cost per hectare, cycles per year | "Finance" card |
| UC8 | Manage inventory | Add / remove seeds, fertiliser, tools | Stock list + total value |
| UC9 | Generate report | Build text report, copy or save to Documents | `.txt` report |
| UC10 | View weather | Current temperature + condition | Weather card |

**Alternative flows:** network error → status text shows the failure, previous data stays; place not found → "No place found."

## v1.1 use cases
- **View weather details**: actor Farmer; shows current conditions, 48 h charts, 7-day forecast, soil and advisories.
- **Choose terrain resolution and chunk count**: actor Farmer; trade detail against download size.
- **Inspect topography**: actor Farmer; contour lines, topo map hover (elevation, slope, aspect).
- **Manage chunk cache**: actor Farmer; see cache statistics and clear the cache.
