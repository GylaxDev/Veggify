# Veggify (WinUI 3)

Crop planting planner based on elevation and climate, with a chunked 3D terrain viewer, topographic contour lines, detailed Open-Meteo weather and planting-month prediction.

## What's in 1.1
- **Chunked terrain**: the analysed area is a block of 16x16-cell chunks on an absolute lat/lon lattice (100 / 200 / 400 m cells, 1-9 chunks per side). Chunks load in parallel, are cached in memory and on disk (`%LOCALAPPDATA%\\Veggify\\chunks`), so panning or re-analysing only downloads missing chunks. A live chunk map shows cached / downloaded / failed state.
- **Topography lines**: marching-squares contours computed per chunk with global levels, so lines are continuous across chunk borders. Auto or fixed interval (10-500 m), index contours with elevation labels, chunk-border overlay.
- **Views**: 3D surface (orbit / pan / zoom) and top-down topo map with hover readout (elevation, slope, aspect, chunk). Rendered by a z-buffered software rasteriser, so 20k+ cells stay interactive.
- **Weather page**: current conditions, 48 h charts (temperature, rain, wind, humidity/VPD, UV, soil temperature and moisture, ET0/radiation), 7-day forecast, soil by depth, water balance, growing degree-days, spray windows, farm advisories and monthly climate normals (max/min, ET0, rainy days).
- **Richer Home / Plants UI**: KPI strip, charts with hover tooltips, area-coverage by suitability grade, rule-score bars, status bar with cache statistics.

## Tests
`dotnet run --project tests/Veggify.Core.Tests` runs headless checks of chunk stitching, caching, retry, contour continuity, Open-Meteo parsing, advisories and the renderer (works on any OS with .NET 8).

## Build
Requirements: Windows 10 1809+, Visual Studio 2022 17.12+ (or 2026) with the **Windows application development** workload (WinUI 3 / Windows App SDK) and .NET 8 SDK.

1. Open `Veggify.slnx` in Visual Studio.
2. Choose platform `x64` and press F5.

CLI: `dotnet build Veggify/Veggify.csproj -p:Platform=x64`

Internet access is needed at runtime (Nominatim + Open-Meteo).

## Optional
Put a field photo at `Veggify/Assets/field.jpg` and replace the gradient in `MainWindow.xaml` with an `ImageBrush` to match the mockup.
