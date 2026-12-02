namespace Veggify.Models;

/// <summary>Profil pengguna lokal yang tersimpan di database SQLite.</summary>
public sealed class UserProfile
{
    public string DisplayName { get; init; } = "";
    public string Role { get; init; } = "";
    public string FarmName { get; init; } = "";
    public string Location { get; init; } = "";
    public string Email { get; init; } = "";
    public DateTime UpdatedAt { get; init; }

    public string RoleOrDefault => string.IsNullOrWhiteSpace(Role) ? "Pengguna Lokal" : Role.Trim();

    public string Initials
    {
        get
        {
            if (string.IsNullOrWhiteSpace(DisplayName)) return "PG";
            var parts = DisplayName.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 1) return parts[0][..Math.Min(2, parts[0].Length)].ToUpperInvariant();
            return (parts[0][0].ToString() + parts[^1][0].ToString()).ToUpperInvariant();
        }
    }

    /// <summary>Memvalidasi isian profil pengguna (mengembalikan daftar pesan kesalahan dalam Bahasa Indonesia).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        var name = DisplayName.Trim();
        if (string.IsNullOrWhiteSpace(name)) errors.Add("Nama lengkap wajib diisi.");
        else if (name.Length > 80) errors.Add("Nama lengkap maksimal 80 karakter.");

        var email = Email.Trim();
        if (email.Length > 0)
        {
            int at = email.IndexOf('@');
            int dot = email.LastIndexOf('.');
            if (at <= 0 || dot <= at + 1 || dot >= email.Length - 1 || email.Contains(' '))
                errors.Add("Format email tidak valid.");
        }
        return errors;
    }
}
