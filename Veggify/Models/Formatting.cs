using System.Globalization;

namespace Veggify.Models;

public static class Fmt
{
    private static readonly CultureInfo Id = new("id-ID");
    public static string Money(double v) => "Rp " + v.ToString("N0", Id);
    public static string MonthShort(int m) => CultureInfo.InvariantCulture.DateTimeFormat.GetAbbreviatedMonthName(m);
    public static string MonthFull(int m) => CultureInfo.InvariantCulture.DateTimeFormat.GetMonthName(m);
}
