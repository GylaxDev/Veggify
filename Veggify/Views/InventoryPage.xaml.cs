using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Veggify.Models;

namespace Veggify.Views;

public sealed partial class InventoryPage : Page
{
    public InventoryPage()
    {
        InitializeComponent();
        ItemsList.ItemsSource = App.Session.Inventory;
        UpdateTotal();
    }

    private void UpdateTotal() =>
        TotalText.Text = "Total stock value: " + Fmt.Money(App.Session.Inventory.Sum(i => i.TotalValue));

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        string name = NameBox.Text.Trim();
        if (name.Length == 0) return;
        double qty = double.IsNaN(QtyBox.Value) ? 0 : QtyBox.Value;
        double cost = double.IsNaN(CostBox.Value) ? 0 : CostBox.Value;
        App.Session.Inventory.Add(new InventoryItem(name, CategoryBox.SelectedItem as string ?? "Seed", qty, UnitBox.Text.Trim(), cost));
        NameBox.Text = "";
        UpdateTotal();
    }

    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (ItemsList.SelectedItem is InventoryItem item) App.Session.Inventory.Remove(item);
        UpdateTotal();
    }
}
