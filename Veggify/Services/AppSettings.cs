using System.Text.Json;
using Veggify.Models;

namespace Veggify.Services;

public sealed class SavedPlace
{
    public string Name { get; set; } = "";
    public double Lat { get; set; }
    public double Lon { get; set; }
    public GeoPoint Point => new(Lat, Lon);
}

/// <summary>
/// User preferences, stored as JSON in %LOCALAPPDATA%\Veggify\settings.json. Every property has a safe default,
/// so a missing or damaged file just means "factory settings".
/// </summary>
public sealed class AppSettings
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public static string FilePath { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veggify", "settings.json");
    public static string DataFolder => Path.GetDirectoryName(FilePath)!;

    public static AppSettings Current { get; } = Load();

    // ----- appearance -----
    /// <summary>Dark colour scheme (forest-green night palette).</summary>
    public bool DarkMode { get; set; }

    // ----- startup -----
    /// <summary>Page shown at launch: home, plants, weather, inventory, reports.</summary>
    public string StartPage { get; set; } = "home";
    public bool RememberLastPlace { get; set; } = true;
    public SavedPlace? LastPlace { get; set; }
    /// <summary>Place analysed at launch when RememberLastPlace is off (or nothing was analysed yet).</summary>
    public SavedPlace? DefaultPlace { get; set; }

    // ----- terrain defaults -----
    public int CellMeters { get; set; } = 200;
    public int ChunksPerSide { get; set; } = 3;
    /// <summary>0 = automatic (chosen from the relief of each area).</summary>
    public double Exaggeration { get; set; }
    public bool ShowContours { get; set; } = true;
    /// <summary>Metres; 0 = automatic.</summary>
    public double ContourInterval { get; set; }
    public bool ShowLabels { get; set; } = true;
    public bool ShowChunkBorders { get; set; }
    public bool ColourBySuitability { get; set; }
    public bool StartIn3D { get; set; } = true;

    // ----- data sources -----
    /// <summary>auto | Open-Meteo | OpenTopoData | Open-Elevation: which elevation service is tried first.</summary>
    public string ElevationSource { get; set; } = "auto";

    // ----- places -----
    public List<SavedPlace> Places { get; set; } = new();
    public List<string> RecentSearches { get; set; } = new();

    public event Action? Changed;

    public bool IsSaved(GeoPoint p) => Places.Any(x => Math.Abs(x.Lat - p.Latitude) < 0.0005 && Math.Abs(x.Lon - p.Longitude) < 0.0005);

    public void TogglePlace(string name, GeoPoint p)
    {
        var hit = Places.FirstOrDefault(x => Math.Abs(x.Lat - p.Latitude) < 0.0005 && Math.Abs(x.Lon - p.Longitude) < 0.0005);
        if (hit is not null) Places.Remove(hit);
        else Places.Add(new SavedPlace { Name = name, Lat = p.Latitude, Lon = p.Longitude });
        Save();
    }

    public void AddRecent(string query)
    {
        RecentSearches.RemoveAll(q => string.Equals(q, query, StringComparison.OrdinalIgnoreCase));
        RecentSearches.Insert(0, query);
        if (RecentSearches.Count > 8) RecentSearches.RemoveRange(8, RecentSearches.Count - 8);
        Save();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
        catch { /* settings are a convenience; never crash because the disk is read-only */ }
        Changed?.Invoke();
    }

    public void ResetToDefaults()
    {
        var keepPlaces = Places; var keepRecent = RecentSearches;
        var d = new AppSettings();
        StartPage = d.StartPage; RememberLastPlace = d.RememberLastPlace; LastPlace = null; DefaultPlace = null;
        CellMeters = d.CellMeters; ChunksPerSide = d.ChunksPerSide; Exaggeration = d.Exaggeration;
        ShowContours = d.ShowContours; ContourInterval = d.ContourInterval; ShowLabels = d.ShowLabels; ShowChunkBorders = d.ShowChunkBorders;
        ColourBySuitability = d.ColourBySuitability; StartIn3D = d.StartIn3D; ElevationSource = d.ElevationSource;
        Places = keepPlaces; RecentSearches = keepRecent; // DarkMode is kept on reset   // saved places are data, not preferences
        Save();
    }

    private static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
        }
        catch { }
        return new AppSettings();
    }
}
