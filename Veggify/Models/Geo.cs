using System.Globalization;

namespace Veggify.Models;

public readonly record struct GeoPoint(double Latitude, double Longitude)
{
    public override string ToString() =>
        Latitude.ToString("F4", CultureInfo.InvariantCulture) + ", " + Longitude.ToString("F4", CultureInfo.InvariantCulture);
}

public sealed record LocationPreset(string Name, GeoPoint Point);
public sealed record GeocodeResult(GeoPoint Point, string Name);

public static class Presets
{
    public static readonly IReadOnlyList<LocationPreset> All = new[]
    {
        new LocationPreset("Grenden, Puger (Jember)", new GeoPoint(-8.3300, 113.4600)),
        new LocationPreset("Bromo - Tengger (East Java)", new GeoPoint(-7.9425, 112.9530)),
        new LocationPreset("Ijen Plateau (Banyuwangi)", new GeoPoint(-8.0580, 114.2420)),
        new LocationPreset("Dieng Plateau (Central Java)", new GeoPoint(-7.2100, 109.9200)),
        new LocationPreset("Lembang (West Java)", new GeoPoint(-6.8150, 107.6180)),
        new LocationPreset("Kintamani (Bali)", new GeoPoint(-8.2510, 115.3380)),
    };
}
