namespace Veggify.Models;

/// <summary>Data barang inventaris. Jumlah stok hanya diubah melalui <see cref="InventoryTransaction"/>.</summary>
public sealed class InventoryItem
{
    public static readonly string[] Categories = { "Seed", "Fertilizer", "Pesticide", "Tool", "Other" };

    public static string CategoryLabel(string category) => category switch
    {
        "Seed" => "Benih / Bibit",
        "Fertilizer" => "Pupuk",
        "Pesticide" => "Pestisida",
        "Tool" => "Peralatan",
        "Other" => "Lainnya",
        _ => category,
    };

    public long Id { get; init; }
    public string ItemName { get; init; } = "";
    public string Category { get; init; } = "Seed";
    public string Description { get; init; } = "";
    public double Quantity { get; init; }
    public string Unit { get; init; } = "";
    public double UnitPrice { get; init; }
    public double MinimumStock { get; init; }
    public DateTime CreatedAt { get; init; }
    public DateTime UpdatedAt { get; init; }

    public double TotalValue => Quantity * UnitPrice;
    public bool IsLowStock => MinimumStock > 0 && Quantity <= MinimumStock;
    public string IconName => Category switch { "Seed" => "sprout", "Fertilizer" => "flask-conical", "Pesticide" => "bug", "Tool" => "wrench", _ => "package" };
    public string Subtitle => $"{CategoryLabel(Category)} · {Quantity:N2} {Unit}" + (IsLowStock ? " · Stok rendah" : "");
    public string ValueText => Fmt.Money(TotalValue);

    /// <summary>Mengembalikan daftar pesan kesalahan validasi dalam Bahasa Indonesia (kosong jika valid).</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(ItemName)) errors.Add("Nama barang wajib diisi.");
        else if (ItemName.Trim().Length > 120) errors.Add("Nama barang maksimal 120 karakter.");
        if (string.IsNullOrWhiteSpace(Category)) errors.Add("Kategori wajib diisi.");
        if (string.IsNullOrWhiteSpace(Unit)) errors.Add("Satuan wajib diisi.");
        if (double.IsNaN(Quantity) || double.IsInfinity(Quantity) || Quantity < 0) errors.Add("Jumlah tidak boleh negatif.");
        if (double.IsNaN(UnitPrice) || double.IsInfinity(UnitPrice) || UnitPrice < 0) errors.Add("Harga satuan tidak boleh negatif.");
        if (double.IsNaN(MinimumStock) || double.IsInfinity(MinimumStock) || MinimumStock < 0) errors.Add("Stok minimum tidak boleh negatif.");
        return errors;
    }
}

/// <summary>Satu pergerakan stok yang bersifat append-only (dilindungi oleh trigger database).</summary>
public sealed class InventoryTransaction
{
    public const string In = "IN", Out = "OUT";

    public long Id { get; init; }
    public long InventoryItemId { get; init; }
    /// <summary>Nama barang saat transaksi dicatat, agar riwayat tetap terbaca meski barang diubah atau dihapus.</summary>
    public string ItemName { get; init; } = "";
    public string TransactionType { get; init; } = In;
    public double Quantity { get; init; }
    public string Notes { get; init; } = "";
    public DateTime TransactionDate { get; init; }

    public bool IsIn => TransactionType == In;
    public string TypeLabel => TransactionType switch { In => "Stok masuk", Out => "Stok keluar", _ => TransactionType };
    public string QuantityText => (IsIn ? "+" : TransactionType == Out ? "−" : "") + Quantity.ToString("N2");
    public string DateText => TransactionDate.ToString("yyyy-MM-dd HH:mm");
    public string Title => $"{ItemName} · {TypeLabel}";
    public string Detail => DateText + (string.IsNullOrWhiteSpace(Notes) ? "" : " · " + Notes);
}

/// <summary>Filter riwayat transaksi. Tanggal berdasarkan hari kalender lokal (inklusif).</summary>
public sealed record TransactionFilter(long? ItemId = null, string? Type = null, DateTime? From = null, DateTime? To = null);
