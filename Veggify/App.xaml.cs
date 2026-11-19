using Microsoft.UI.Xaml;
using Veggify.ViewModels;

namespace Veggify;

public partial class App : Application
{
    /// <summary>Single shared planning session (state holder) used by every page.</summary>
    // Fonts: App.xaml points ContentControlThemeFontFamily and the implicit TextBlock style at
    // ms-appx:///Assets/Fonts/Figtree_400Regular.ttf#Figtree. An unpackaged app (WindowsPackageType=None)
    // cannot resolve a folder font URI such as ms-appx:///Assets/Fonts/#Figtree, so the file-based form is required.
    public static PlanningSession Session { get; } = new();
    public static Window? MainWindow { get; private set; }

    public App() => InitializeComponent();

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        MainWindow = new MainWindow();
        MainWindow.Activate();
    }
}
