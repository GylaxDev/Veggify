# Veggify – Class Diagram

```mermaid
classDiagram
direction TB

class Crop {
  <<abstract>>
  +string Name
  +string LocalName
  +Tolerance Elevation
  +Tolerance Temperature
  +Tolerance Rainfall
  +double MaxSlopeDeg
  +int DaysToHarvest
  +double PotentialYieldTonPerHa
  +double PricePerKg
  +double CostPerHa
  +string Category*
  +int CyclesPerYear
  +SlopeScore(slope) double
  +EstimateYieldTon(suitability) double
}
class VegetableCrop
class CerealCrop {
  +CyclesPerYear
  +SlopeScore(slope)
}
class PlantationCrop {
  +CyclesPerYear
  +EstimateYieldTon(s)
}
Crop <|-- VegetableCrop
Crop <|-- CerealCrop
Crop <|-- PlantationCrop
Crop *-- Tolerance
CropCatalog ..> Crop : creates

class Tolerance {
  <<record struct>>
  +AbsMin, OptMin, OptMax, AbsMax
  +Score(v) double
  +Describe(unit) string
}

class ISuitabilityRule {
  <<interface>>
  +Name
  +Weight
  +Evaluate(crop, site) RuleOutcome
}
class RangeRule {
  <<abstract>>
  #ToleranceOf(crop)*
  #ValueOf(site)*
  +Evaluate(crop, site)
}
ISuitabilityRule <|.. RangeRule
ISuitabilityRule <|.. SlopeRule
RangeRule <|-- ElevationRule
RangeRule <|-- TemperatureRule
RangeRule <|-- RainfallRule

class SuitabilityEvaluator {
  -rules : List~ISuitabilityRule~
  +Evaluate(crop, site) SuitabilityResult
}
SuitabilityEvaluator o-- ISuitabilityRule
SuitabilityEvaluator ..> SuitabilityResult
class SuitabilityResult {
  +Crop
  +Score
  +Grade
  +LimitingFactor
  +Outcomes
}
SuitabilityResult --> Crop

class PlantingPlanner {
  +Rank(site) List~SuitabilityResult~
  +Forecast(crop, climate, site) List~MonthlyForecast~
  +Estimate(crop, score) FinancialEstimate
}
PlantingPlanner o-- Crop
PlantingPlanner --> SuitabilityEvaluator

class TerrainGrid {
  -double[,] heights
  +Size
  +Min/Mean/MaxElevation
  +MeanSlopeDeg
  +SlopeDeg(r,c)
}
class ClimateProfile {
  +Months : 12 x MonthlyClimate
  +ReferenceElevationM
  +AdjustTo(elevation)
  +Type : ClimateType
}

class ITerrainProvider { <<interface>> +GetTerrainAsync() }
class IClimateProvider { <<interface>> +GetAnnualProfileAsync() +GetCurrentAsync() }
class IGeocoder { <<interface>> +SearchAsync() }
ITerrainProvider <|.. OpenMeteoTerrainProvider
IClimateProvider <|.. OpenMeteoClimateProvider
IGeocoder <|.. NominatimGeocoder
OpenMeteoTerrainProvider ..> TerrainGrid
OpenMeteoClimateProvider ..> ClimateProfile

class PlanningSession {
  +Terrain, SiteClimate, Weather, Site
  +Ranking, SelectedCrop, Forecast, Finance
  +Inventory : ObservableCollection~InventoryItem~
  +AnalyzeAsync()
  +SelectCrop(crop)
  +CellScores(crop) double[,]
}
PlanningSession --> ITerrainProvider
PlanningSession --> IClimateProvider
PlanningSession --> IGeocoder
PlanningSession --> PlantingPlanner
PlanningSession o-- InventoryItem
PlanningSession o-- TerrainGrid
PlanningSession o-- ClimateProfile

class InventoryItem
class ReportBuilder { +Build(session) string }
ReportBuilder ..> PlanningSession

class HomePage
class PlantsPage
class InventoryPage
class ReportsPage
class TerrainViewer { +SetTerrain() +SetColorizer() +SetExaggeration() }
HomePage ..> PlanningSession
PlantsPage ..> PlanningSession
PlantsPage *-- TerrainViewer
InventoryPage ..> PlanningSession
ReportsPage ..> ReportBuilder
```

## OOP concepts applied

| Concept | Where |
|---------|-------|
| **Abstraction** | `Crop`, `RangeRule` (abstract); `ITerrainProvider`, `IClimateProvider`, `IGeocoder`, `ISuitabilityRule` (interfaces) |
| **Encapsulation** | `TerrainGrid` hides its `double[,]` (immutable, cloned in ctor); `Crop` exposes read-only properties over a `CropProfile`; `PlanningSession` has private setters |
| **Inheritance** | `VegetableCrop` / `CerealCrop` / `PlantationCrop` : `Crop`; `ElevationRule` / `TemperatureRule` / `RainfallRule` : `RangeRule` |
| **Polymorphism** | `CyclesPerYear`, `SlopeScore`, `EstimateYieldTon` overridden per crop type; `SuitabilityEvaluator` calls rules through `ISuitabilityRule`; `TerrainViewer` colour strategy via `Func<int,int,Color>` |
| **Composition / aggregation** | `SuitabilityEvaluator` aggregates rules; `PlantingPlanner` aggregates crops; `PlantsPage` owns a `TerrainViewer` |
| **Design patterns** | Strategy (rules, colorizer), Template Method (`RangeRule`), Dependency Inversion (providers), Observer (`Updated` / `StatusChanged` / `CropSelected` events), Factory (`CropCatalog`) |

## v1.1 additions
`ChunkedTerrainProvider` implements `ITerrainProvider` using `ChunkManager` (depends on `IElevationSource` and `IChunkStore`).
`OpenMeteoParser` (pure mapping) is used by `OpenMeteoClimateProvider`. `WeatherInsights` turns a `WeatherReport` into `Advisory` items.
`TerrainRenderer` (software rasteriser) is owned by the `TerrainViewer` control; `ChartPanel` is a reusable chart control.
