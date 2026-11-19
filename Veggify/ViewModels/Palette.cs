using Veggify.Rules;
using Windows.UI;

namespace Veggify.ViewModels;

public static class Palette
{
    /// <summary>Packed 0xAARRGGBB used by the software renderer.</summary>
    public static uint ToPx(Color c) => 0xFF000000u | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
    public static Color FromPx(uint p) => Color.FromArgb(255, (byte)((p >> 16) & 0xFF), (byte)((p >> 8) & 0xFF), (byte)(p & 0xFF));

    public static Color Rgb(byte r, byte g, byte b) => Color.FromArgb(255, r, g, b);

    public static Color GradeColor(SuitabilityGrade g) => g switch
    {
        SuitabilityGrade.A => Rgb(46, 125, 50),
        SuitabilityGrade.B => Rgb(124, 179, 66),
        SuitabilityGrade.C => Rgb(249, 168, 37),
        SuitabilityGrade.D => Rgb(239, 108, 0),
        _ => Rgb(198, 40, 40),
    };

    public static Color Lerp(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0, 1);
        return Rgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));
    }

    /// <summary>Red (0) → amber (0.5) → green (1).</summary>
    public static Color ScoreColor(double s)
    {
        s = Math.Clamp(s, 0, 1);
        var red = Rgb(198, 40, 40); var amber = Rgb(249, 200, 37); var green = Rgb(46, 125, 50);
        return s < 0.5 ? Lerp(red, amber, s / 0.5) : Lerp(amber, green, (s - 0.5) / 0.5);
    }

    /// <summary>Hypsometric tint: lowland green → ochre → brown → snow.</summary>
    public static Color HeightColor(double t)
    {
        t = Math.Clamp(t, 0, 1);
        var stops = new (double At, Color C)[]
        {
            (0.00, Rgb(62, 155, 79)), (0.30, Rgb(201, 176, 91)), (0.65, Rgb(139, 107, 74)), (1.00, Rgb(245, 245, 245)),
        };
        for (int i = 1; i < stops.Length; i++)
            if (t <= stops[i].At)
                return Lerp(stops[i - 1].C, stops[i].C, (t - stops[i - 1].At) / (stops[i].At - stops[i - 1].At));
        return stops[^1].C;
    }
}
