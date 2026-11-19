using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Veggify.Services;
using Windows.ApplicationModel.DataTransfer;

namespace Veggify.Views;

public sealed partial class ReportsPage : Page
{
    private readonly ReportBuilder _builder = new();

    public ReportsPage()
    {
        InitializeComponent();
        Loaded += (_, _) => Build();
    }

    private void Build() => ReportBox.Text = _builder.Build(App.Session);

    private void Refresh_Click(object sender, RoutedEventArgs e) => Build();

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var package = new DataPackage();
        package.SetText(ReportBox.Text);
        Clipboard.SetContent(package);
        InfoText.Text = "Copied to clipboard.";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        string dir = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string path = Path.Combine(dir, $"Veggify_Report_{DateTime.Now:yyyyMMdd_HHmm}.txt");
        File.WriteAllText(path, ReportBox.Text);
        InfoText.Text = "Saved: " + path;
    }
}
