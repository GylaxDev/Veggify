using Veggify.Models;
using Veggify.ViewModels;

namespace Veggify.Services;

/// <summary>Menyusun laporan terstruktur dari sesi perencanaan aktif, database inventaris, atau rekaman riwayat analisis.</summary>
public sealed class ReportBuilder
{
    public Task<ReportDocument> BuildAsync(PlanningSession s, ReportKind kind, DateTime? from = null, DateTime? to = null, CancellationToken ct = default) =>
        BuildAsync(s, s.InventoryStore, kind, from, to, ct);

    /// <param name="s">Data perencanaan aktif; null jika belum ada analisis pertanian yang dijalankan.</param>
    public async Task<ReportDocument> BuildAsync(PlanningSession? s, InventoryDatabase db, ReportKind kind, DateTime? from = null, DateTime? to = null, CancellationToken ct = default)
    {
        var sections = new List<ReportSection>();
        string title, stem;
        switch (kind)
        {
            case ReportKind.Agricultural: title = "Laporan Pertanian"; stem = "Pertanian"; sections.AddRange(Agricultural(s)); break;
            case ReportKind.Inventory: title = "Laporan Inventaris"; stem = "Inventaris"; sections.AddRange(await InventoryAsync(db, from, to, ct)); break;
            case ReportKind.Financial: title = "Laporan Keuangan"; stem = "Keuangan"; sections.AddRange(await FinancialAsync(s, db, from, to, ct)); break;
            default:
                title = "Laporan Lengkap"; stem = "Lengkap";
                sections.AddRange(Agricultural(s)); sections.AddRange(await InventoryAsync(db, from, to, ct)); sections.AddRange(await FinancialAsync(s, db, from, to, ct));
                break;
        }
        string? period = kind == ReportKind.Agricultural ? null : PeriodText(from, to);
        return new ReportDocument(title, stem, DateTime.Now, period, sections);
    }

    /// <summary>Menyusun dokumen laporan dari rekaman riwayat analisis yang tersimpan di SQLite.</summary>
    public ReportDocument BuildFromRecord(AnalysisRecord record)
    {
        var sections = new List<ReportSection>();
        var info = new List<(string, string)>
        {
            ("Judul Analisis", record.Title),
            ("Kategori", record.Category),
            ("Status", record.Status),
            ("Lokasi", $"{record.LocationName} ({record.CoordsText})"),
            ("Tanggal Analisis", record.CreatedAt.ToString("yyyy-MM-dd HH:mm")),
            ("Resolusi / Grid", $"{record.ChunksPerSide}x{record.ChunksPerSide} chunk ({record.CellMeters} m/sel)"),
        };
        if (!string.IsNullOrWhiteSpace(record.Notes)) info.Add(("Catatan", record.Notes));
        sections.Add(new ReportSection("Informasi Analisis", new ReportBlock[] { new KeyValueBlock(info) }));

        var snap = record.TryParseSnapshot();
        if (snap is null)
        {
            sections.Add(new ReportSection("Ringkasan Hasil", new ReportBlock[]
            {
                new KeyValueBlock(new[]
                {
                    ("Tanaman Terbaik", record.CropSummary),
                    ("Elevasi Rata-rata", $"{record.MeanElevation:0} m"),
                    ("Suhu Rata-rata", $"{record.MeanTempC:0.0} C"),
                    ("Curah Hujan Tahunan", $"{record.AnnualRainMm:N0} mm"),
                    ("Estimasi Laba / Tahun", record.ProfitText),
                }),
            }));
            return new ReportDocument($"Laporan Analisis - {record.Title}", $"Analisis_{record.Id}", DateTime.Now, null, sections);
        }

        if (snap.Land is { } l)
        {
            sections.Add(new ReportSection("Informasi Lahan", new ReportBlock[]
            {
                new KeyValueBlock(new[]
                {
                    ("Luas Area", $"{l.SideKm:0.#} km x {l.SideKm:0.#} km ({l.CellMeters} m/sel)"),
                    ("Elevasi Min / Rata / Maks", $"{l.MinElevation:0} / {l.MeanElevation:0} / {l.MaxElevation:0} m"),
                    ("Kemiringan Rata-rata", $"{l.MeanSlopeDeg:0.0} derajat"),
                    ("Zona Ketinggian", l.AltitudeZone),
                    ("Chunk Medan", $"{l.TotalChunks} ({l.CachedChunks} dari cache, {l.EstimatedChunks} estimasi)"),
                }),
            }));
        }

        if (snap.Climate is { } cl)
        {
            var cList = new List<(string, string)>
            {
                ("Tipe Iklim", cl.TypeLabel),
                ("Suhu Rata-rata", $"{cl.MeanTempC:0.0} C"),
                ("Curah Hujan Tahunan", $"{cl.AnnualRainMm:N0} mm ({cl.DryMonths} bulan kering)"),
            };
            if (!double.IsNaN(cl.AnnualEt0Mm))
                cList.Add(("ET0 Tahunan", $"{cl.AnnualEt0Mm:N0} mm (hujan / ET0 = {cl.AridityIndex:0.00})"));
            cList.Add(("Bulan Terpanas / Terdingin", $"{cl.WarmestMonth} / {cl.CoolestMonth}"));
            cList.Add(("Bulan Terbasah / Terkering", $"{cl.WettestMonth} / {cl.DriestMonth}"));
            sections.Add(new ReportSection("Iklim Lokasi", new ReportBlock[] { new KeyValueBlock(cList) }));
        }

        if (snap.Weather is { } w)
        {
            sections.Add(new ReportSection($"Cuaca Saat Analisis ({w.ObservedAt:yyyy-MM-dd HH:mm})", new ReportBlock[]
            {
                new KeyValueBlock(new[]
                {
                    ("Kondisi", $"{w.Description}, {Num.F(w.TempC, "0.0")} C (terasa {Num.F(w.ApparentC, "0.0")} C)"),
                    ("Kelembapan / Angin", $"{Num.F(w.HumidityPct)} % / {Num.F(w.WindKmh)} km/jam ({w.WindDir})"),
                    ("Neraca Air 7 Hari", $"hujan {w.Rain7Mm:0} mm, ET0 {w.Et07Mm:0} mm, selisih {w.WaterBalance7Mm:+0;-0} mm, GDD {w.Gdd7:0}"),
                }),
            }));
        }

        if (snap.Ranking.Count > 0)
        {
            int rank = 1;
            sections.Add(new ReportSection("Rekomendasi Tanaman", new ReportBlock[]
            {
                new TableBlock("", new[] { "#", "Tanaman", "Grade", "Skor", "Penilaian", "Faktor Pembatas" },
                    snap.Ranking.Select(r => new[]
                    {
                        (rank++).ToString(),
                        string.IsNullOrWhiteSpace(r.LocalName) ? r.CropName : $"{r.CropName} ({r.LocalName})",
                        r.Grade,
                        r.Score.ToString("P0"),
                        r.GradeMeaning,
                        r.LimitingFactor,
                    }).ToList(),
                    new[] { 0.6f, 2.2f, 0.9f, 1f, 2.8f, 2.5f }, new[] { true, false, false, true, false, false }),
            }));
        }

        if (snap.Forecast.Count > 0 && snap.Finance is { } fin)
        {
            int window = Math.Clamp((int)Math.Ceiling(fin.DaysToHarvest / 30.0), 1, 12);
            sections.Add(new ReportSection($"Rencana Tanam & Prediksi Panen - {fin.CropName}", new ReportBlock[]
            {
                new ParagraphBlock($"Masa tumbuh sekitar {fin.DaysToHarvest} hari. Hasil panen adalah estimasi model dari kesesuaian lahan."),
                new TableBlock("", new[] { "Bulan Tanam", "Kesesuaian", "Perkiraan Panen", "Hasil (t/ha)" },
                    snap.Forecast.Select(f => new[] { Fmt.MonthFull(f.Month), f.Score.ToString("P0"), Fmt.MonthFull((f.Month - 1 + window) % 12 + 1), f.YieldTonPerHa.ToString("0.0") }).ToList(),
                    new[] { 2f, 1.5f, 2f, 1.5f }, new[] { false, true, false, true }),
            }));

            sections.Add(new ReportSection($"Estimasi Ekonomi (1 ha, {fin.CyclesPerYear} siklus/tahun)", new ReportBlock[]
            {
                new KeyValueBlock(new[]
                {
                    ("Estimasi Hasil Panen", $"{fin.YieldTonPerHa:0.0} t/ha per siklus"),
                    ("Estimasi Pendapatan / Siklus", Fmt.Money(fin.RevenuePerCycle)),
                    ("Estimasi Biaya / Siklus", Fmt.Money(fin.CostPerCycle)),
                    ("Estimasi Laba / Siklus", Fmt.Money(fin.ProfitPerCycle)),
                    ("Estimasi Laba / Tahun", Fmt.Money(fin.ProfitPerYear)),
                    ("Estimasi ROI / Siklus", fin.Roi.ToString("P0")),
                }),
            }));
        }

        return new ReportDocument($"Laporan Analisis - {record.Title}", $"Analisis_{record.Id}", DateTime.Now, null, sections);
    }

    public static string PeriodText(DateTime? from, DateTime? to) =>
        from is null && to is null ? "Semua tanggal"
        : $"{(from is { } f ? f.ToString("yyyy-MM-dd") : "awal")} s.d. {(to is { } t ? t.ToString("yyyy-MM-dd") : "hari ini")}";

    // ------------------------------------------------------------------ pertanian

    private static IEnumerable<ReportSection> Agricultural(PlanningSession? s)
    {
        if (s is null || s.Terrain is null || s.SiteClimate is null || s.Site is null || s.SelectedCrop is null)
        {
            yield return new ReportSection("Data Pertanian", new ReportBlock[]
            {
                new ParagraphBlock("Belum ada analisis yang dijalankan. Buka halaman Tanaman lalu tekan \"Analisis\" atau buat Analisis Baru terlebih dahulu.", true),
            });
            yield break;
        }
        var t = s.Terrain; var cl = s.SiteClimate;

        var land = new List<(string, string)>
        {
            ("Lokasi", $"{s.LocationName} ({s.Center})"),
            ("Luas Area", $"{t.SideKm:0.#} km x {t.SideKm:0.#} km ({t.CellMeters:0} m/sel)"),
            ("Elevasi min / rata / maks", $"{t.MinElevation:0} / {t.MeanElevation:0} / {t.MaxElevation:0} m"),
            ("Kemiringan rata-rata", $"{t.MeanSlopeDeg:0.0} derajat"),
            ("Zona ketinggian", ClimateProfile.ZoneOf(t.MeanElevation).ToString()),
        };
        if (t.Chunks is { } map) land.Add(("Chunk medan", $"{map.Placements.Count} ({map.ChunksX}x{map.ChunksY}), {map.CachedCount} dari cache"));
        yield return new ReportSection("Informasi Lahan", new ReportBlock[] { new KeyValueBlock(land) });

        var climate = new List<(string, string)>
        {
            ("Tipe iklim", cl.TypeLabel),
            ("Suhu rata-rata", $"{cl.MeanTempC:0.0} C (disesuaikan ke elevasi rata-rata)"),
            ("Curah hujan tahunan", $"{cl.AnnualRainMm:N0} mm ({cl.DryMonths} bulan kering)"),
        };
        if (!double.IsNaN(cl.AnnualEt0Mm)) climate.Add(("ET0 tahunan", $"{cl.AnnualEt0Mm:N0} mm (hujan / ET0 = {cl.AridityIndex:0.00})"));
        if (cl.HasDetail)
        {
            climate.Add(("Bulan terpanas", $"{Fmt.MonthShort(cl.WarmestMonth.Month)} {cl.WarmestMonth.MeanTempC:0.0} C"));
            climate.Add(("Bulan terdingin", $"{Fmt.MonthShort(cl.CoolestMonth.Month)} {cl.CoolestMonth.MeanTempC:0.0} C"));
        }
        climate.Add(("Bulan terbasah / terkering", $"{Fmt.MonthShort(cl.WettestMonth.Month)} / {Fmt.MonthShort(cl.DriestMonth.Month)}"));
        yield return new ReportSection("Iklim", new ReportBlock[] { new KeyValueBlock(climate) });

        if (s.Weather is { } w)
        {
            var c = w.Current;
            var blocks = new List<ReportBlock>();
            var now = new List<(string, string)>
            {
                ("Kondisi", $"{w.Description}, {Num.F(c.TempC, "0.0")} C (terasa {Num.F(c.ApparentC, "0.0")} C)"),
                ("Kelembapan", $"{Num.F(c.HumidityPct)} %"),
                ("Angin", $"{Num.F(c.WindKmh)} km/jam dari {Compass.Name(c.WindDirDeg)} (hembusan {Num.F(c.GustKmh)})"),
                ("Tekanan / awan", $"{Num.F(c.PressureMslHpa)} hPa / {c.CloudPct} %"),
            };
            if (w.NowHour is { } h)
                now.Add(("UV / suhu tanah 0 cm / VPD", $"{Num.F(h.Uv, "0.0")} / {Num.F(h.SoilTemp0, "0.0")} C / {Num.F(h.VpdKpa, "0.00")} kPa"));
            now.Add(("Neraca air 7 hari", $"hujan {WeatherInsights.Rain7(w):0} mm, ET0 {WeatherInsights.Et07(w):0} mm, selisih {WeatherInsights.WaterBalance7(w):+0;-0} mm, GDD {WeatherInsights.Gdd7(w):0}"));
            blocks.Add(new KeyValueBlock(now));
            blocks.Add(new TableBlock("Prakiraan 7 hari", new[] { "Hari", "Maks/Min (C)", "Hujan (mm)", "Peluang", "Angin (km/jam)", "UV" },
                w.Daily.Select(d => new[] { d.Date.ToString("ddd dd MMM"), $"{Num.F(d.TMax)}/{Num.F(d.TMin)}", Num.F(d.PrecipMm, "0.#"), $"{Num.F(d.PrecipProbMax)} %", Num.F(d.WindMaxKmh), Num.F(d.UvMax) }).ToList(),
                new[] { 2f, 2f, 1.5f, 1.5f, 1.5f, 1f }, new[] { false, true, true, true, true, true }));
            foreach (var a in WeatherInsights.Build(w, s.SiteClimate)) blocks.Add(new ParagraphBlock($"[{a.Level}] {a.Title}: {a.Detail}"));
            yield return new ReportSection($"Cuaca Terkini (Open-Meteo, {c.Time:yyyy-MM-dd HH:mm})", blocks);
        }

        int rank = 1;
        yield return new ReportSection("Rekomendasi Tanaman", new ReportBlock[]
        {
            new TableBlock("", new[] { "#", "Tanaman", "Grade", "Skor", "Penilaian", "Faktor Pembatas" },
                s.Ranking.Select(r => new[] { (rank++).ToString(), r.Crop.Name, r.Grade.ToString(), r.Score.ToString("P0"), r.GradeMeaning, r.LimitingFactor.RuleName }).ToList(),
                new[] { 0.6f, 2f, 1f, 1f, 3f, 2.5f }, new[] { true, false, false, true, false, false }),
        });

        var crop = s.SelectedCrop;
        int window = Math.Clamp((int)Math.Ceiling(crop.DaysToHarvest / 30.0), 1, 12);
        yield return new ReportSection($"Rencana Tanam & Prediksi Panen - {crop.Name}", new ReportBlock[]
        {
            new ParagraphBlock($"Masa tumbuh: sekitar {crop.DaysToHarvest} hari menuju panen. Nilai hasil panen merupakan estimasi model dari kesesuaian lahan."),
            new TableBlock("", new[] { "Bulan Tanam", "Kesesuaian", "Perkiraan Panen", "Hasil (t/ha)" },
                s.Forecast.Select(f => new[] { Fmt.MonthFull(f.Month), f.Score.ToString("P0"), Fmt.MonthFull((f.Month - 1 + window) % 12 + 1), f.YieldTonPerHa.ToString("0.0") }).ToList(),
                new[] { 2f, 1.5f, 2f, 1.5f }, new[] { false, true, false, true }),
        });
    }

    // ------------------------------------------------------------------ inventaris

    private static async Task<IEnumerable<ReportSection>> InventoryAsync(InventoryDatabase db, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var items = await db.GetItemsAsync(ct: ct);
        var tx = await db.GetTransactionsAsync(new TransactionFilter(From: from, To: to), ct);
        var low = items.Where(i => i.IsLowStock).ToList();
        var sections = new List<ReportSection>();

        sections.Add(new ReportSection("Ringkasan Inventaris", new ReportBlock[]
        {
            new KeyValueBlock(new[]
            {
                ("Jumlah Jenis Barang", items.Count.ToString()),
                ("Total Valuasi Inventaris", Fmt.Money(items.Sum(i => i.TotalValue))),
                ("Barang dengan Stok Rendah", low.Count.ToString()),
            }),
        }));

        sections.Add(new ReportSection("Stok Saat Ini", new ReportBlock[]
        {
            items.Count == 0 ? new ParagraphBlock("Belum ada barang inventaris yang tercatat.") :
            new TableBlock("", new[] { "Nama Barang", "Kategori", "Stok", "Satuan", "Harga Satuan", "Stok Min.", "Total Nilai" },
                items.Select(i => new[] { i.ItemName, InventoryItem.CategoryLabel(i.Category), i.Quantity.ToString("N2"), i.Unit, Fmt.Money(i.UnitPrice), i.MinimumStock.ToString("N2"), Fmt.Money(i.TotalValue) }).ToList(),
                new[] { 3f, 1.8f, 1.4f, 1f, 2f, 1.4f, 2.2f }, new[] { false, false, true, false, true, true, true }),
        }));

        sections.Add(new ReportSection("Peringatan Stok Rendah", new ReportBlock[]
        {
            low.Count == 0 ? new ParagraphBlock("Tidak ada barang yang berada pada atau di bawah stok minimum.") :
            new TableBlock("", new[] { "Nama Barang", "Stok", "Stok Min.", "Kekurangan" },
                low.Select(i => new[] { i.ItemName, $"{i.Quantity:N2} {i.Unit}", $"{i.MinimumStock:N2} {i.Unit}", $"{Math.Max(0, i.MinimumStock - i.Quantity):N2} {i.Unit}" }).ToList(),
                new[] { 3f, 2f, 2f, 2f }, new[] { false, true, true, true }),
        }));

        sections.Add(new ReportSection($"Transaksi Stok ({PeriodText(from, to)})", new ReportBlock[]
        {
            tx.Count == 0 ? new ParagraphBlock("Tidak ada transaksi stok pada periode ini.") :
            new TableBlock($"{tx.Count} transaksi", new[] { "Tanggal", "Barang", "Jenis", "Jumlah", "Catatan" },
                tx.Select(x => new[] { x.DateText, x.ItemName, x.TransactionType, x.Quantity.ToString("N2"), x.Notes }).ToList(),
                new[] { 2.2f, 3f, 1f, 1.5f, 3f }, new[] { false, false, false, true, false }),
        }));
        return sections;
    }

    // ------------------------------------------------------------------ keuangan

    private static async Task<IEnumerable<ReportSection>> FinancialAsync(PlanningSession? s, InventoryDatabase db, DateTime? from, DateTime? to, CancellationToken ct)
    {
        var sections = new List<ReportSection>();
        sections.Add(new ReportSection("Dasar Perhitungan Keuangan", new ReportBlock[]
        {
            new ParagraphBlock("Veggify tidak mencatat buku kas penjualan atau pengeluaran aktual. Seluruh angka pendapatan, biaya, laba, dan ROI di bawah ini adalah ESTIMASI yang dihitung dari katalog tanaman dan skor kesesuaian lahan."),
        }));

        if (s?.Finance is { } f)
        {
            sections.Add(new ReportSection($"Estimasi Ekonomi Tanaman - {f.Crop.Name} (1 ha, {f.Crop.CyclesPerYear} siklus/tahun)", new ReportBlock[]
            {
                new KeyValueBlock(new[]
                {
                    ("Estimasi hasil panen", $"{f.YieldTonPerHa:0.0} t/ha per siklus"),
                    ("Estimasi pendapatan / siklus", Fmt.Money(f.Revenue)),
                    ("Estimasi biaya / siklus", Fmt.Money(f.Cost)),
                    ("Estimasi laba atau rugi / siklus", Fmt.Money(f.ProfitPerCycle)),
                    ("Estimasi laba atau rugi / tahun", Fmt.Money(f.ProfitPerYear)),
                    ("Estimasi ROI / siklus", f.Roi.ToString("P0")),
                }),
            }));
        }
        else
            sections.Add(new ReportSection("Estimasi Ekonomi Tanaman", new ReportBlock[] { new ParagraphBlock("Belum ada estimasi tersedia. Jalankan analisis penanaman di halaman Tanaman terlebih dahulu.", true) }));

        var items = await db.GetItemsAsync(ct: ct);
        var tx = await db.GetTransactionsAsync(new TransactionFilter(From: from, To: to), ct);
        var prices = items.ToDictionary(i => i.Id, i => i.UnitPrice);
        double stockIn = tx.Where(x => x.IsIn && prices.ContainsKey(x.InventoryItemId)).Sum(x => x.Quantity * prices[x.InventoryItemId]);
        double stockOut = tx.Where(x => x.TransactionType == InventoryTransaction.Out && prices.ContainsKey(x.InventoryItemId)).Sum(x => x.Quantity * prices[x.InventoryItemId]);
        sections.Add(new ReportSection($"Nilai Inventaris ({PeriodText(from, to)})", new ReportBlock[]
        {
            new KeyValueBlock(new[]
            {
                ("Valuasi inventaris saat ini", Fmt.Money(items.Sum(i => i.TotalValue))),
                ("Stok masuk pada periode (estimasi)", Fmt.Money(stockIn)),
                ("Stok keluar pada periode (estimasi)", Fmt.Money(stockOut)),
            }),
            new ParagraphBlock("Nilai stok dihitung menggunakan harga satuan saat ini, bukan harga beli historis, sehingga bersifat estimasi."),
        }));
        return sections;
    }
}
