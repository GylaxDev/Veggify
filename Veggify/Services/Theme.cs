using Windows.UI;

namespace Veggify.Services;

/// <summary>
/// Colours for brushes that are built in code. XAML uses the matching Vg* theme resources in App.xaml.
/// Pages are rebuilt by MainWindow when the mode changes, so reading these at construction time is enough.
/// </summary>
public static class Theme
{
    /// <summary>Set while building content that sits on an always-dark surface (the weather card).</summary>
    public static bool? Force { get; set; }
    public static bool IsDark => Force ?? AppSettings.Current.DarkMode;
    private static Color C(byte r, byte g, byte b, byte a = 255) => Color.FromArgb(a, r, g, b);
    private static Color Pick(Color light, Color dark) => IsDark ? dark : light;

    public static Color Canvas   => Pick(C(244, 244, 245), C(17, 17, 19));
    public static Color Surface  => Pick(C(255, 255, 255), C(27, 27, 30));
    public static Color Subtle   => Pick(C(248, 248, 249), C(34, 34, 38));
    public static Color Tile     => Pick(C(235, 235, 237), C(39, 39, 43));
    public static Color Border   => Pick(C(212, 212, 216), C(58, 58, 64));
    public static Color Line     => Pick(C(228, 228, 231), C(43, 43, 48));
    public static Color Ink      => Pick(C(24, 24, 27), C(244, 244, 245));
    public static Color Muted    => Force == true ? C(255, 255, 255, 190) : Pick(C(82, 82, 91), C(161, 161, 170));
    public static Color Mint     => Pick(C(221, 239, 211), C(42, 61, 43));
    public static Color Hover    => Pick(C(233, 233, 236), C(45, 45, 50));
    public static Color Selected => Mint;
    public static Color Track    => IsDark ? C(255, 255, 255, 28) : C(0, 0, 0, 22);
    public static Color Grid     => Force == true ? C(255, 255, 255, 60) : IsDark ? C(255, 255, 255, 30) : C(0, 0, 0, 28);
    public static Color Glass(byte a = 235) => IsDark ? C(27, 27, 30, a) : C(255, 255, 255, a);
    /// <summary>Selected segment of a segmented control.</summary>
    public static Color SegOn    => Pick(C(31, 81, 48), C(214, 240, 165));
    public static Color SegOnFg  => Pick(C(255, 255, 255), C(18, 48, 29));
    public static Color ChartText => Force == true ? C(255, 255, 255) : Pick(C(60, 64, 67), C(212, 212, 216));
}
