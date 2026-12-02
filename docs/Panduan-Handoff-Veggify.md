# Panduan Handoff Veggify (Bahasa Indonesia)

Dokumen ini menjelaskan **bagaimana aplikasi Veggify bekerja secara keseluruhan**, mulai dari dasar,
bagaimana setiap bagian kode saling terhubung, sampai cuplikan (snippet) kode spesifik.
Ditulis untuk pemula atau pembaca yang belum bisa coding C#.

---

## 1. Apa itu Veggify?

**Veggify** adalah aplikasi desktop Windows (berbasis **WinUI 3**) yang berfungsi sebagai
**perencana penanaman tanaman (crop planting planner)**. Intinya: aplikasi menjawab pertanyaan
*"tanaman apa yang cocok ditanam di lahan saya, kapan menanamnya, dan berapa perkiraan untungnya?"*

Aplikasi ini menggabungkan:
- **Data elevasi (ketinggian) lahan** dari internet, divisualisasikan sebagai terrain 3D + garis kontur topografi.
- **Data iklim & cuaca** (Open-Meteo), termasuk ramalan 7 hari dan norma iklim bulanan.
- **Katalog tanaman** (11 komoditas Indonesia: kubis, kentang, tomat, padi, kopi, dst.) dengan toleransi
  ketinggian, suhu, curah hujan, dan kemiringan.
- **Aturan kelayakan (suitability rules)** yang menilai kecocokan tiap tanaman terhadap kondisi lahan → nilai A–E.
- **Ramalan bulan tanam terbaik** dan **perkiraan finansial** (hasil panen, pendapatan, laba, ROI).
- **Inventaris** (benih, pupuk, alat) dan **laporan** teks yang bisa disalin/disimpan.

## 2. Teknologi yang dipakai

| Bagian | Teknologi |
|---|---|
| Bahasa | C# (.NET 8, `net8.0-windows10.0.19041.0`) |
| UI | WinUI 3 via Windows App SDK 1.6 (`Veggify/Veggify.csproj`: `UseWinUI=true`) |
| Pola UI | XAML (deklaratif) + code-behind `.xaml.cs` |
| HTTP/JSON | `HttpClient` + `System.Text.Json` |
| Penyimpanan cache | File biner di `%LOCALAPPDATA%\Veggify\chunks` |
| Pengaturan | JSON di `%LOCALAPPDATA%\Veggify` (`Services/AppSettings.cs`) |
| Tes | Proyek konsol `tests/Veggify.Core.Tests` (headless, jalan di OS apa pun dengan .NET 8) |

Lihat `Veggify/Veggify.csproj` — `WindowsPackageType=None` artinya aplikasi dijalankan **tanpa packaging MSIX** (unpackaged).

## 3. Struktur folder

```
Veggify/                  <- proyek aplikasi utama
  App.xaml(.cs)           <- titik masuk aplikasi (entry point)
  MainWindow.xaml(.cs)    <- jendela utama: sidebar navigasi, search bar, status bar
  Models/                 <- "data": Crop, TerrainGrid, Climate, Chunking, Weather, InventoryItem, dst.
  Rules/                  <- "aturan main": ISuitabilityRule, RangeRule, SuitabilityEvaluator
  Services/               <- "mesin kerja": HTTP (ApiClient), provider data, ChunkManager, PlantingPlanner, ReportBuilder
  ViewModels/             <- "jembatan" antara UI dan data: PlanningSession (state aplikasi)
  Views/                  <- halaman (HomePage, PlantsPage, WeatherPage, InventoryPage, ReportsPage, SettingsPage)
    Controls/             <- kontrol UI kustom (TerrainViewer, ChartPanel, LucideIcon, dst.)
  Rendering/              <- rasterizer software untuk terrain 3D (TerrainRenderer, Raster)
tests/Veggify.Core.Tests/ <- tes headless (Program.cs menjalankan semua cek)
docs/                     <- dokumentasi (UseCase.md, ClassDiagram.md, DataStructure.md, file ini)
```

Aturan besar arsitekturnya: **Views tidak boleh langsung memanggil HTTP**; mereka membaca state dari
`App.Session` (sebuah `PlanningSession`) dan mendengarkan **event** untuk tahu kapan harus refresh.

---

## 4. Titik masuk: App dan MainWindow

Tiap aplikasi C# berbasis WinUI dimulai dari `App`, lalu membuka `MainWindow`.

**`App.xaml.cs`** — tempat aplikasi hidup. Ada satu objek `PlanningSession` yang **dishare ke semua halaman**:

```csharp
public static PlanningSession Session { get; } = new();
public static Window? MainWindow { get; private set; }
```

Artinya tidak ada banyak session terpisah; ada **satu sumber kebenaran tunggal** (single source of truth).
Setiap halaman (HomePage, PlantsPage, dll.) hanya membaca `App.Session` dan mendengarkan event-nya.

**`MainWindow.xaml.cs`** — jendela utama. Berisi:
- Sidebar navigasi (home, plants, weather, inventory, reports, settings).
- Kotak pencarian di atas: ketik nama tempat (mis. "Bandung"), tekan Enter → mencari koordinat melalui **OpenStreetMap Nominatim**, lalu memicu analisis lahan.
- Status bar bawah: menampilkan apakah data sedang loading, ada error, atau siap.

Ketika jendela selesai dimuat (`Root.Loaded`), memanggil `App.Session.StartupAsync()` — analisis pertama ke tempat default.

---

## 5. Peta alur data (end-to-end)

Berikut alur dari klik pengguna sampai layar ditampilkan:

1. **Pengguna mengetik tempat** di kotak search (`MainWindow.TopSearch_KeyDown`).
2. `App.Session.SearchAsync(q)` → `NominatimGeocoder` memanggil OpenStreetMap → dapatkan **koordinat (latitude, longitude)**.
3. `App.Session.AnalyzeAsync(center, label, options)` dijalankan. Ini adalah inti aplikasi:
   - Memulai **tiga tugas secara bersamaan (parallel)**: cuaca, iklim (norma bulanan), dan elevasi (terrain).
   - Elevasi diunduh per **chunk** (blok 16×16 sel) secara paralel, dicache ke memori dan disk.
   - Iklim menyesuaikan suhu dengan ketinggian melalui **lapse rate** (6,5 °C per km).
4. Hasil digabung menjadi `SiteConditions` (ketinggian, kemiringan, suhu rata-rata, curah hujan).
5. `PlantingPlanner.Rank(site)` mengevaluasi **semua tanaman dalam katalog** dengan aturan kelayakan → daftar terurut (nilai A–E).
6. Tanaman terbaik dipilih otomatis; dihitung **ramalan bulanan** dan **perkiraan finansial**.
7. Semua halaman (HomePage, PlantsPage, WeatherPage, dst.) mendapat event `Updated` dan menggambar ulang UI-nya.

Diagram sederhana:

```
Pengguna ketik "Bandung"
       ↓
NominatimGeocoder → koordinat (OpenStreetMap)
       ↓
App.Session.AnalyzeAsync  (parallel: cuaca + iklim + elevasi)
       ↓
TerrainGrid  +  ClimateProfile  +  WeatherReport
       ↓
SiteConditions (elevasi, kemiringan, suhu, hujan)
       ↓
PlantingPlanner.Rank → SuitabilityResult (nilai A–E per tanaman)
       ↓
UI diperbarui via event (HomePage, PlantsPage, WeatherPage, …)
```

---

## 6. Dasar OOP yang dipakai (untuk pemula)

Berikut penjelasan konsep OOP yang ada di kode, dengan contoh nyata dari Veggify. Ini ditujukan bagi pembaca yang belum bisa coding C#, sehingga saya gunakan analogi sederhana.

### 6.1 Class (kelas)

**Class** adalah cetak biru (template) untuk membuat objek. Sebuah class memuat **data** (properti/field) dan **perilaku** (method).

Contoh: `TerrainGrid` adalah class yang mewakili peta ketinggian lahan. Ia menyimpan data elevasi dan bisa menghitung kemiringan tiap sel.

### 6.2 Object (objek)

Objek adalah instance (wujud nyata) dari class. Jika `TerrainGrid` adalah cetak biru, maka `terrain` yang menampung data lahan "Bandung" adalah objeknya.

### 6.3 Inheritance (pewarisan)

**Inheritance** memungkinkan satu class mewarisi data dan method dari class lain, lalu menambah atau mengubah perilaku.

Di Veggify, ada class abstrak `Crop` (tanaman), dan dari itu turun 3 class:
- `VegetableCrop` (sayuran: kubis, kentang, tomat, dll.)
- `CerealCrop` (bahan pangan: padi, jagung)
- `PlantationCrop` (perkebunan: kopi, tembakau)

Semua itu mewarisi properti dari `Crop` (nama, toleransi suhu, hasil potensial, dst.) tetapi masing-masing memiliki aturan sendiri (mis. kopi perkebunan hanya satu siklus panen per tahun).

### 6.4 Polymorphism (bentuk-banyak)

**Polymorphism** artinya satu panggilan method bisa berperilaku berbeda tergantung objek yang memanggilnya.

Contoh: semua tanaman punya method `SlopeScore(kemiringan)`, tetapi `CerealCrop` (padi/jagung) menurunkan nilai lebih cepat pada lereng yang curam karena butuh tanah datar, sedangkan `VegetableCrop` lebih tahan. Kode pemanggil tidak perlu tahu tipe tanaman mana — ia hanya memanggil `crop.SlopeScore(...)`, dan C# akan menjalankan versi yang tepat sesuai tipe objek.

### 6.5 Interface (antarmuka)

**Interface** adalah janji (kontrak) tentang apa yang harus bisa dilakukan sebuah class, tanpa menyatakan caranya. Class yang mengimplementasikan interface wajib menyediakan semua method yang tercantum di sana.

Di Veggify ada beberapa interface penting:
- `ITerrainProvider` — janji bisa mengambil data elevasi/terrain (`GetTerrainAsync`).
- `IClimateProvider` — janji bisa mengambil iklim dan cuaca (`GetAnnualProfileAsync`, `GetWeatherAsync`).
- `IGeocoder` — janji bisa mencari tempat berdasarkan nama (`SearchAsync`).
- `ISuitabilityRule` — janji bisa mengevaluasi satu faktor kelayakan (elevasi, suhu, hujan, kemiringan) dan mengembalikan nilai 0–1.

Manfaatnya: bagian inti aplikasi (`PlanningSession`, `PlantingPlanner`) tidak perlu tahu nama class konkret yang menyediakan data. Ia hanya bergantung pada **interface**. Jika suatu hari ingin ganti penyedia data elevasi dari Open-Meteo ke yang lain, cukup buat class baru yang mengimplementasikan `ITerrainProvider` — tanpa mengubah kode inti. Ini disebut **Dependency Inversion**.

### 6.6 Abstract class (class abstrak)

**Abstract class** adalah class yang tidak bisa dibuat objeknya langsung; harus diturunkan dulu. Digunakan sebagai dasar bersama untuk class turunan.

Di Veggify:
- `Crop` adalah **abstract class**: tidak ada tanaman yang disebut hanya "Crop" secara umum, selalu spesifik (sayuran, padi, kopi). Ia menyimpan data umum dan mewajibkan subclass mengimplementasikan `Category`.
- `RangeRule` adalah **abstract class** dasar untuk aturan berbasis rentang (elevasi, suhu, hujan). Ia menentukan alurEvaluasi (`template method`) tetapi biarkan subclass menentukan toleransi dan nilai mana yang dicek.

### 6.7 Encapsulation (pengelompokan/pembungkusan)

**Encapsulation** artinya data dalam objek disembunyikan dari luar, hanya bisa diakses melalui method yang diizinkan.

Contoh: `TerrainGrid` menyimpan elevasi di dalam array privat `double[,] _h`. Luar kelas tidak boleh menimpa secara sembarangan; ia hanya bisa membaca melalui properti `this[row, col]` atau method `SlopeDeg(r, c)`. Ini mencegah data rusak karena diubah dari tempat sembarangan.

### 6.8 Record (tipe data ringan)

C# modern juga punya **record**, yang cocok untuk data yang cuma menyimpan nilai dan tidak berubah (immutable). Di Veggify:
- `Tolerance` adalah `readonly record struct` — menyimpan batas toleransi (AbsMin, OptMin, OptMax, AbsMax) dan punya method `Score(v)` yang mengembalikan 0–1.
- `SiteConditions`, `RuleOutcome`, `MonthlyForecast`, `FinancialEstimate` adalah record sederhana.

---

---

## 7. Komponen inti dan cuplikan kode spesifik

Bagian ini membahas setiap komponen utama beserta potongan kode nyata yang relevan, dengan penjelasan dalam bahasa Indonesia yang mudah dipahami.

### 7.1 Models: Crop dan katalog tanaman (`Models/Crop.cs`)

Ini adalah jantung logika pertanian. `Crop` adalah class abstrak yang menyimpan data tanaman dan perilaku yang bisa diubah menurut tipe.

```csharp
public abstract class Crop
{
    private readonly CropProfile _p;
    protected Crop(CropProfile profile) => _p = profile;

    public string Name => _p.Name;
    public string LocalName => _p.LocalName;
    public Tolerance Elevation => _p.Elevation;
    public Tolerance Temperature => _p.Temperature;
    public Tolerance Rainfall => _p.Rainfall;
    public double MaxSlopeDeg => _p.MaxSlopeDeg;
    public int DaysToHarvest => _p.DaysToHarvest;
    public double PotentialYieldTonPerHa => _p.YieldTonPerHa;
    public double PricePerKg => _p.PricePerKg;
    public double CostPerHa => _p.CostPerHa;

    public abstract string Category { get; }

    public virtual int CyclesPerYear => (int)Math.Clamp(Math.Floor(330.0 / DaysToHarvest), 1, 3);

    public virtual double SlopeScore(double slopeDeg)
    {
        if (slopeDeg <= MaxSlopeDeg) return 1;
        if (slopeDeg >= MaxSlopeDeg * 2) return 0;
        return 1 - (slopeDeg - MaxSlopeDeg) / MaxSlopeDeg;
    }

    public virtual double EstimateYieldTon(double suitability) =>
        PotentialYieldTonPerHa * Math.Pow(Math.Clamp(suitability, 0, 1), 1.3);

    public override string ToString() => Name;
}
```

**Penjelasan untuk pemula:**
- `abstract class Crop`: tidak bisa dibuat objek secara langsung. Harus diturunkan (VegetableCrop, CerealCrop, PlantationCrop).
- `CropProfile`: tipe data ringan (record) yang menyimpan semua atribut tanaman dalam satu kotak.
- `virtual` method (`CyclesPerYear`, `SlopeScore`, `EstimateYieldTon`): versi default yang boleh ditimpa (override) oleh subclass.
- `SlopeScore`: menilai seberapa cocok kemiringan tanah. Jika kemiringan ≤ batas maksimal tanaman, skor = 1 (sempurna). Jika ≥ 2× batas, skor = 0. Di antaranya, menurun secara linear.
- `EstimateYieldTon`: hasil panen diperkirakan = potensi × (suitability^1.3). Semakin baik kecocokan, semakin tinggi hasilnya — tapi tidak linear (pangkat 1.3).

**Contoh subclass (inheritance + polymorphism):**

```csharp
public sealed class CerealCrop(CropProfile p) : Crop(p)
{
    public override string Category => "Cereal";
    public override int CyclesPerYear => Math.Min(base.CyclesPerYear, 2);

    // Padi / jagung butuh tanah datar: toleransi kemiringan lebih ketat.
    public override double SlopeScore(double slopeDeg)
    {
        if (slopeDeg <= MaxSlopeDeg) return 1;
        if (slopeDeg >= MaxSlopeDeg * 1.5) return 0;
        return 1 - (slopeDeg - MaxSlopeDeg) / (MaxSlopeDeg * 0.5);
    }
}
```

`CerealCrop` mewarisi `Crop`, timpa `Category`, `CyclesPerYear`, dan `SlopeScore`. Saat `PlantingPlanner` memanggil `crop.SlopeScore(...)` pada sebuah objek `CerealCrop`, versi di sini yang dieksekusi — ini adalah **polymorphism**.

`Tolerance` (struct record) menilai satu faktor lingkungan (ketinggian, suhu, hujan) dengan fungsi trapesium:

```csharp
public readonly record struct Tolerance(double AbsMin, double OptMin, double OptMax, double AbsMax)
{
    public double Score(double v)
    {
        if (v < AbsMin || v > AbsMax) return 0;
        if (v >= OptMin && v <= OptMax) return 1;
        return v < OptMin ? (v - AbsMin) / (OptMin - AbsMin) : (AbsMax - v) / (AbsMax - OptMax);
    }
}
```

- Nilai di luar `[AbsMin, AbsMax]` → skor 0 (tidak cocok sama sekali).
- Nilai di dalam `[OptMin, OptMax]` → skor 1 (ideal).
- Di antaranya (ambang batas) → skor menurun naik secara linear.

### 7.2 Rules: aturan kelayakan (`Rules/ISuitabilityRule.cs`, `SuitabilityRules.cs`, `SuitabilityEvaluator.cs`)

Ini adalah bagian yang menerapkan **interface** dan **abstract class** secara kontekstual.

**Interface `ISuitabilityRule`** — janji bahwa setiap aturan kelayakan harus bisa mengevaluasi satu faktor:

```csharp
public interface ISuitabilityRule
{
    string Name { get; }
    double Weight { get; }
    RuleOutcome Evaluate(Crop crop, SiteConditions site);
}
```

**Abstract class `RangeRule`** — dasar untuk aturan berbasis rentang (elevasi, suhu, hujan). Menggunakan pola **Template Method**:

```csharp
public abstract class RangeRule : ISuitabilityRule
{
    public abstract string Name { get; }
    public abstract double Weight { get; }
    protected abstract Tolerance ToleranceOf(Crop crop);
    protected abstract double ValueOf(SiteConditions site);

    public RuleOutcome Evaluate(Crop crop, SiteConditions site) =>
        new(Name, ToleranceOf(crop).Score(ValueOf(site)), Weight);
}
```

Alur eval tetap sama (ambil toleransi tanaman, ambil nilai lokasi, hitung skor), tapi detailnya (toleransi apa, nilai lokasi apa) ditentukan oleh subclass:

```csharp
public sealed class ElevationRule : RangeRule
{
    public override string Name => "Elevation";
    public override double Weight => 0.25;
    protected override Tolerance ToleranceOf(Crop c) => c.Elevation;
    protected override double ValueOf(SiteConditions s) => s.ElevationM;
}

public sealed class SlopeRule : ISuitabilityRule
{
    public string Name => "Slope";
    public double Weight => 0.15;
    public RuleOutcome Evaluate(Crop crop, SiteConditions site) =>
        new(Name, crop.SlopeScore(site.SlopeDeg), Weight);
}
```

Bobot (`Weight`) menunjukkan seberapa besar pengaruh masing-masing faktor terhadap nilai akhir:
- Suhu: 0.35 (paling berpengaruh)
- Elevasi: 0.25
- Curah hujan: 0.25
- Kemiringan: 0.15

**`SuitabilityEvaluator`** — menggabungkan semua aturan dan menghasilkan nilai akhir. Menggunakan **Law of the Minimum** (hukum minimum Liebig): faktor terlemah membatasi nilai akhir.

```csharp
public sealed class SuitabilityEvaluator
{
    private readonly IReadOnlyList<ISuitabilityRule> _rules;
    public SuitabilityEvaluator(IEnumerable<ISuitabilityRule> rules) => _rules = rules.ToList();

    public SuitabilityResult Evaluate(Crop crop, SiteConditions site)
    {
        var outcomes = _rules.Select(r => r.Evaluate(crop, site)).ToList();
        double weighted = outcomes.Sum(o => o.Score * o.Weight) / outcomes.Sum(o => o.Weight);
        double min = outcomes.Min(o => o.Score);
        double score = min <= 0 ? 0 : weighted * (0.6 + 0.4 * min);
        return new SuitabilityResult(crop, outcomes, score);
    }
}
```

**Cara membaca nilai akhir:**
1. Hitung rata-rata tertimbang (`weighted`) dari semua aturan.
2. Cari nilai minimum (`min`) — faktor terlemah.
3. Jika ada faktor dengan skor 0 → nilai akhir 0 (tanaman itu sama sekali tidak cocok).
4. Nilai akhir = `weighted × (0.6 + 0.4 × min)`. Faktor terlemah menurunkan nilai secara signifikan.

Hasilnya dibungkus dalam `SuitabilityResult` yang juga menentukan **grade A–E**:

```csharp
Grade = score >= 0.80 ? SuitabilityGrade.A
      : score >= 0.60 ? SuitabilityGrade.B
      : score >= 0.40 ? SuitabilityGrade.C
      : score >= 0.20 ? SuitabilityGrade.D
      : SuitabilityGrade.E;
```

- A ≥ 0.80: sangat cocok
- B ≥ 0.60: cocok
- C ≥ 0.40: cukup cocok
- D ≥ 0.20: marginal
- E < 0.20: tidak cocok

### 7.3 Services: perencana penanaman dan laporan

**`Services/PlantingPlanner.cs`** — mengatur katalog tanaman dan evaluator, lalu menampilkan peringkat:

```csharp
public sealed class PlantingPlanner
{
    public PlantingPlanner(IReadOnlyList<Crop> crops, SuitabilityEvaluator evaluator)
    {
        Crops = crops; Evaluator = evaluator;
    }

    public IReadOnlyList<Crop> Crops { get; }
    public SuitabilityEvaluator Evaluator { get; }

    public IReadOnlyList<SuitabilityResult> Rank(SiteConditions site) =>
        Crops.Select(c => Evaluator.Evaluate(c, site)).OrderByDescending(r => r.Score).ToList();

    public IReadOnlyList<MonthlyForecast> Forecast(Crop crop, ClimateProfile climate, SiteConditions site)
    {
        int window = Math.Clamp((int)Math.Ceiling(crop.DaysToHarvest / 30.0), 1, 12);
        var result = new List<MonthlyForecast>(12);
        for (int start = 0; start < 12; start++)
        {
            double temp = 0, rain = 0;
            for (int k = 0; k < window; k++)
            {
                var m = climate.Months[(start + k) % 12];
                temp += m.MeanTempC; rain += m.RainfallMm;
            }
            temp /= window;
            double annualisedRain = rain / window * 12;
            var s = Evaluator.Evaluate(crop, site with { MeanTempC = temp, AnnualRainMm = annualisedRain });
            result.Add(new MonthlyForecast(start + 1, s.Score, crop.EstimateYieldTon(s.Score)));
        }
        return result;
    }

    public FinancialEstimate Estimate(Crop crop, double score)
    {
        double yield = crop.EstimateYieldTon(score);
        double revenue = yield * 1000 * crop.PricePerKg;
        double profit = revenue - crop.CostPerHa;
        return new FinancialEstimate(crop, score, yield, revenue, crop.CostPerHa,
            profit, profit * crop.CyclesPerYear, crop.CostPerHa > 0 ? profit / crop.CostPerHa : 0);
    }
}
```

- `Rank(site)`: mengevaluasi semua tanaman dan mengurutkan dari nilai tertinggi.
- `Forecast(...)`: untuk setiap bulan awal penanam (1–12), ambil rata-rata suhu dan hujan selama janin tanam (`DaysToHarvest`), lalu hitung kelayakan dan hasil panen. Hasil: 12 prediksi bulanan.
- `Estimate(...)`: finansial sederhana — pendapatan = hasil × 1000 × harga/kg; laba = pendapatan − biaya per hektar; laba per tahun = laba × siklus per tahun; ROI = laba / biaya.

**`Services/ReportBuilder.cs`** — membangun laporan teks lengkap dari `PlanningSession`:

```csharp
public sealed class ReportBuilder
{
    public string Build(PlanningSession s)
    {
        if (s.Terrain is null || s.SiteClimate is null || s.Site is null || s.SelectedCrop is null)
            return "No analysis yet...";

        var sb = new StringBuilder();
        sb.AppendLine("VEGGIFY - PLANTING PLAN REPORT");
        sb.AppendLine(new string('=', 60));
        sb.AppendLine($"Generated : {DateTime.Now:yyyy-MM-dd HH:mm}");
        sb.AppendLine($"Location  : {s.LocationName} ({s.Center})");
        // ... terlen, iklim, cuaca, peringkat tanaman, ramalan, keuangan ...
        foreach (var r in s.Ranking)
            sb.AppendLine($"  {i++,2}. {r.Crop.Name,-16} grade {r.Grade}  score {r.Score:P0}  (limited by {r.LimitingFactor.RuleName})");
        return sb.ToString();
    }
}
```

Laporan ini bisa disalin atau disimpan sebagai file `.txt` ke folder Dokumen pengguna.

### 7.4 ViewModel: PlanningSession (jantung aplikasi)

`ViewModels/PlanningSession.cs` adalah **satu-satunya tempat** yang menyimpan semua state aplikasi dan mengatur alur analisis. Semua halaman berbicara dengannya melalui `App.Session`.

Cuplikan penting — method `AnalyzeAsync` (di sini semua komponen terhubung):

```csharp
public async Task AnalyzeAsync(GeoPoint center, string label, TerrainOptions options,
                               IProgress<string>? progress = null, CancellationToken ct = default)
{
    // ... inisialisasi, timeout 2 menit ...

    // Tiga tugas berjalan secara paralel: cuaca, iklim, dan elevasi.
    var climateTask = _climateProvider.GetAnnualProfileAsync(center, ct);
    var weatherTask = SafeWeatherAsync(center, ct);

    var terrainTask = _terrainProvider.GetTerrainAsync(center, options, chunkProgress, ct);

    // Cuaca ditampilkan segera saat tiba, meski terrain masih loading atau gagal.
    var weather = await weatherTask;
    if (weather is not null) { Weather = weather; WeatherUpdated?.Invoke(this, EventArgs.Empty); }

    var terrain = await terrainTask;
    var climate = await climateTask;

    Center = center; LocationName = label; TerrainOptions = options;
    Terrain = terrain; Climate = climate;
    SiteClimate = climate.AdjustTo(terrain.MeanElevation);  // sesuaikan suhu dengan ketinggian
    Site = new SiteConditions(terrain.MeanElevation, terrain.MeanSlopeDeg,
                              SiteClimate.MeanTempC, SiteClimate.AnnualRainMm);

    Ranking = Planner.Rank(Site);           // nilai A-E semua tanaman
    SelectedCrop = Ranking[0].Crop;         // pilih tanaman terbaik otomatis
    Recompute();                            // hitung ramalan bulanan + finansial
    DataVersion++;
    // ... simpan tempat terakhir, kirim event Updated ...
}
```

**Poin penting:**
- Cuaca, iklim, dan elevasi diunduh **secara bersamaan** (tidak menunggu satu sama lain) agar cepat.
- Cuaca ditampilkan segera tersedia, meski terrain belum selesai — pengguna tidak perlu menunggu semuanya.
- `SiteClimate = climate.AdjustTo(terrain.MeanElevation)`: menurunkan estimasi suhu karena lokasi lebih tinggi (lapse rate 6,5 °C/km).
- `Planner.Rank(Site)`: menjalankan semua aturan kelayakan → peringkat tanaman.
- Akhirnya mengirim event `Updated` dan `WeatherUpdated` sehingga semua halaman yang mendengarkan akan menggambar ulang UI.

Event di `PlanningSession`:

```csharp
public event EventHandler? Updated;           // data analisis baru tersedia
public event EventHandler? StatusChanged;     // teks progres berubah
public event EventHandler? CropSelected;      // tanaman dipilih berubah
public event EventHandler? WeatherUpdated;    // laporan cuaca di-refresh
public event EventHandler<ChunkProgress>? ChunkProgressed; // state tiap chunk
```

Ini adalah pola **Observer**: halaman "berlangganan" event dan diberi tahu saat data berubah, tanpa perlu meminta berkala (polling).

### 7.5 Services: provider data dan HTTP (`Services/Providers.cs`)

Ini adalah implementasi nyata dari interface `ITerrainProvider`, `IClimateProvider`, `IGeocoder`.

- **`OpenMeteoElevationSource`**: mengambil elevasi dari Open-Meteo (Copernicus DEM ~90 m), dalam batch 100 titik, dengan retry dan back-off eksponensial.
- **`OpenMeteoClimateProvider`**: mengambil norma iklim 3 tahun terakhir (Open-Meteo Archive) dan cuaca terkini/ramalan (Open-Meteo Forecast).
- **`NominatimGeocoder`**: mencari nama tempat via OpenStreetMap Nominatim.
- **`ApiClient`**: kelas statis yang menangani semua HTTP, logging request ke file, retry otomatis saat HTTP 429 (rate limit) atau 5xx, dan back-off dengan jitter.

Fallback (`Services/FallbackProviders.cs`): jika Open-Meteo macet, aplikasi secara otomatis mencoba cadangan (OpenTopoData, Open-Elevation untuk elevasi; NASA POWER untuk iklim; MET Norway untuk cuaca) — pengguna tidak melihat error langsung.

### 7.6 Views: halaman dan kontrol UI

Semua halaman ada di `Views/` dan ditampilkan di `MainWindow` melalui `ContentFrame.Navigate(...)`:

| Halaman | Fungsi |
|---|---|
| `HomePage` | Ringkasan: KPI strip (tanaman terbaik, elevasi, hujan, suhu, laba/tahun), grade A–E, ramalan, cuaca, cakupan grade. |
| `PlantsPage` | Daftar peringkat tanaman, viewer terrain 3D / peta kontur, pilihan resolusi & jumlah chunk, warna menurut kesesuaian. |
| `WeatherPage` | Cuaca terkini, grafik 48 jam, ramalan 7 hari, soil moisture, ET0, VPD, saran pertanian. |
| `InventoryPage` | Daftar inventaris (benih, pupuk, alat) + total nilai. |
| `ReportsPage` | Laporan teks via `ReportBuilder`, bisa disalin/disimpan. |
| `SettingsPage` | Pengaturan sumber elevasi, resolusi, tampilan, dll. |

Kontrol khusus di `Views/Controls/`:
- `TerrainViewer` + `TerrainRenderer`: gambar terrain 3D dan peta kontur dengan rasterizer software (z-buffer, painter's algorithm, shading).
- `ChartPanel`: grafik reusable dengan hover tooltip.
- `LucideIcon`: ikon vektor.
- `CardHeader`, `SettingRow`: elemen UI konsisten.

### 7.7 Bagaimana semua ini saling terhubung (ringkasan arsitektur)

```
Pengguna (MainWindow)
       │
       ▼
App.Session (PlanningSession)  ── satu sumber kebenaran tunggal
       │
       ├─ PlantingPlanner ── SuitabilityEvaluator ── ISuitabilityRule[]
       │       (katalog + evaluasi)                  (Elevasi, Suhu, Hujan, Kemiringan)
       │
       ├─ ITerrainProvider ── OpenMeteoElevationSource (+ fallback)
       │       (elevasi/chunk, cache memori+disk)
       │
       ├─ IClimateProvider ── OpenMeteoClimateProvider (+ fallback)
       │       (norma iklim + cuaca)
       │
       └─ IGeocoder ── NominatimGeocoder
               (pencarian tempat OpenStreetMap)
       │
       ▼
Event (Updated, WeatherUpdated, CropSelected, …)
       │
       ▼
Views (HomePage, PlantsPage, WeatherPage, InventoryPage, ReportsPage, SettingsPage)
       └─ Controls (TerrainViewer, ChartPanel, …)
```

Dasar OOP yang terwujud di seluruh kode ini:
- **Abstraction**: interface (`ITerrainProvider`, `IClimateProvider`, `IGeocoder`, `ISuitabilityRule`) dan class abstrak (`Crop`, `RangeRule`).
- **Encapsulation**: data tersembunyi (mis. `_h` di `TerrainGrid`), diakses hanya lewat properti/method.
- **Inheritance**: `VegetableCrop`/`CerealCrop`/`PlantationCrop` dari `Crop`; `ElevationRule`/`TemperatureRule`/`RainfallRule` dari `RangeRule`.
- **Polymorphism**: `SlopeScore`, `EstimateYieldTon`, `Evaluate` berperilaku berbeda menurut tipe objek yang memanggil.
- **Composition / Aggregation**: `SuitabilityEvaluator` kumpulkan aturan; `PlantingPlanner` kumpulkan tanaman; `PlanningSession` kumpulkan provider dan planner.
- **Design patterns**: Strategy (aturan & pewarna), Template Method (`RangeRule`), Dependency Inversion (provider via interface), Observer (event), Factory (`CropCatalog`).

---

## 8. Cara menjalankan dan menguji

**Build (Windows, Visual Studio):**
1. Buka `Veggify.slnx` di Visual Studio 2022 (17.12+) dengan beban kerja "Windows application development".
2. Pilih platform `x64`, tekan F5.

**Build (CLI):**
```bash
dotnet build Veggify/Veggify.csproj -p:Platform=x64
```

**Tes (headless, jalan di OS apa pun dengan .NET 8):**
```bash
dotnet run --project tests/Veggify.Core.Tests
```

Tes mencakup: penyatunan chunk, caching, retry, kelangsungan kontur, parsing Open-Meteo, saran pertanian, dan renderer.

**Catatan:** aplikasi butuh internet saat runtime untuk Nominatim dan Open-Meteo. Cache disimpan di `%LOCALAPPDATA%\Veggify\chunks` sehingga analisis ulang hanya mengunduh chunk yang belum ada.

---

## 9. Ringkasan untuk presentasi

Jika Anda menyajikan ini kepada orang non-programmer, gunakan urutan cerita berikut:

1. **Apa itu Veggify:** aplikasi Windows yang membantu petani memilih tanaman, waktu tanam, dan memperkirakan laba, berdasarkan ketinggian dan iklim lahan.
2. **Alur utama:** cari tempat → unduh elevasi/iklim/cuaca secara paralel → nilai semua tanaman (A–E) → pilih yang terbaik → ramalkan bulan dan keuangan → tampilkan di layar.
3. **Inti kode:** `PlanningSession` (satu sumber kebenaran), `PlantingPlanner` + aturan kelayakan (nilai A–E), `Crop` dengan jenis tanaman yang berbeda, dan provider data melalui internet dengan fallback.
4. **Konsep OOP:** class & objek, inheritance (jenis tanaman), polymorphism (skor berbeda per tipe), interface (janji provider/aturan), abstract class (dasar bersama), encapsulation (data aman di dalam kelas).
5. **Keunggulan:** data dicache agar tidak perlu unduh ulang, error jaringan diatasi dengan fallback dan retry, UI tetap responsif karena tugas berat berjalan di background.

---

Selesai. Dokumen ini siap digunakan sebagai panduan handoff dan materi presentasi.
