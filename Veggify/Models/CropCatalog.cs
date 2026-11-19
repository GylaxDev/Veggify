namespace Veggify.Models;

/// <summary>Common Indonesian crops with elevation (m), temperature (°C) and annual rainfall (mm) tolerances.</summary>
public static class CropCatalog
{
    public static IReadOnlyList<Crop> CreateDefault() => new Crop[]
    {
        // ---- Vegetables ----
        new VegetableCrop(new("Cabbage", "Kubis", new(500, 900, 1800, 2200), new(10, 15, 22, 26), new(800, 1200, 2500, 3500), 15, 90, 30, 6000, 45_000_000)),
        new VegetableCrop(new("Potato", "Kentang", new(700, 1200, 2200, 2800), new(8, 14, 20, 25), new(800, 1200, 2000, 3000), 20, 100, 20, 12000, 70_000_000)),
        new VegetableCrop(new("Tomato", "Tomat", new(100, 400, 1400, 1800), new(15, 20, 27, 32), new(600, 1000, 2000, 3000), 15, 110, 40, 7000, 60_000_000)),
        new VegetableCrop(new("Chili", "Cabai", new(0, 0, 1000, 1400), new(18, 24, 28, 33), new(600, 1000, 2000, 3000), 15, 120, 12, 35000, 75_000_000)),
        new VegetableCrop(new("Shallot", "Bawang merah", new(0, 0, 450, 1000), new(18, 25, 30, 34), new(300, 800, 1500, 2200), 10, 65, 10, 25000, 80_000_000)),
        new VegetableCrop(new("Spinach", "Bayam", new(0, 0, 1000, 1500), new(16, 20, 30, 35), new(500, 1000, 2500, 3500), 15, 30, 8, 5000, 20_000_000)),
        // ---- Cereals ----
        new CerealCrop(new("Rice", "Padi", new(0, 0, 650, 1500), new(18, 22, 29, 35), new(1000, 1500, 2500, 4000), 8, 120, 6, 6000, 30_000_000)),
        new CerealCrop(new("Maize", "Jagung", new(0, 50, 800, 1800), new(18, 23, 30, 35), new(500, 800, 1500, 2500), 15, 100, 8, 4500, 25_000_000)),
        // ---- Plantation ----
        new PlantationCrop(new("Arabica coffee", "Kopi arabika", new(700, 1000, 1800, 2200), new(14, 17, 22, 26), new(1200, 1500, 2500, 3000), 30, 270, 1, 90000, 35_000_000)),
        new PlantationCrop(new("Robusta coffee", "Kopi robusta", new(0, 300, 800, 1200), new(18, 22, 28, 32), new(1200, 1500, 2500, 3500), 30, 270, 1.2, 35000, 30_000_000)),
        new PlantationCrop(new("Tobacco", "Tembakau", new(0, 0, 500, 1000), new(18, 22, 30, 34), new(500, 800, 1500, 2000), 12, 100, 2, 60000, 50_000_000)),
    };
}
