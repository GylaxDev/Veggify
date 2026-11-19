namespace Veggify.Models;

public sealed class InventoryItem
{
    public InventoryItem(string name, string category, double quantity, string unit, double unitCost)
    {
        Name = name; Category = category; Quantity = quantity; Unit = unit; UnitCost = unitCost;
    }

    public string Name { get; }
    public string Category { get; }
    public double Quantity { get; }
    public string Unit { get; }
    public double UnitCost { get; }

    public double TotalValue => Quantity * UnitCost;
    /// <summary>Lucide icon for the category (see Views/Controls/LucideData.cs).</summary>
    public string IconName => Category switch
    {
        "Seed" => "sprout", "Fertilizer" => "flask-conical", "Pesticide" => "bug", "Tool" => "wrench", _ => "package",
    };
    public string Subtitle => $"{Category} · {Quantity:N0} {Unit}";
    public string ValueText => Fmt.Money(TotalValue);

    public static IEnumerable<InventoryItem> Defaults() => new[]
    {
        new InventoryItem("Chili seed", "Seed", 400, "g", 1500),
        new InventoryItem("Shallot bulbs", "Seed", 250, "kg", 40000),
        new InventoryItem("NPK 16-16-16", "Fertilizer", 300, "kg", 14000),
        new InventoryItem("Organic compost", "Fertilizer", 1000, "kg", 1500),
        new InventoryItem("Hand sprayer 16 L", "Tool", 4, "pcs", 250000),
    };
}
