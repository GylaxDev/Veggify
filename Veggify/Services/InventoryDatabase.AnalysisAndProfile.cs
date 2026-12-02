using System.Globalization;
using Microsoft.Data.Sqlite;
using Veggify.Models;

namespace Veggify.Services;

public sealed partial class InventoryDatabase
{
    private static async Task CreateV2TablesAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct)
    {
        const string sql = @"
CREATE TABLE IF NOT EXISTS UserProfiles(
  Id INTEGER PRIMARY KEY CHECK(Id = 1),
  DisplayName TEXT NOT NULL CHECK(length(trim(DisplayName)) > 0),
  Role TEXT NOT NULL DEFAULT '',
  FarmName TEXT NOT NULL DEFAULT '',
  Location TEXT NOT NULL DEFAULT '',
  Email TEXT NOT NULL DEFAULT '',
  UpdatedAt TEXT NOT NULL);
CREATE TABLE IF NOT EXISTS AnalysisHistory(
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  Title TEXT NOT NULL CHECK(length(trim(Title)) > 0),
  Category TEXT NOT NULL,
  Status TEXT NOT NULL,
  LocationName TEXT NOT NULL,
  Latitude REAL NOT NULL,
  Longitude REAL NOT NULL,
  CellMeters INTEGER NOT NULL,
  ChunksPerSide INTEGER NOT NULL,
  BestCropName TEXT NOT NULL DEFAULT '',
  BestCropGrade TEXT NOT NULL DEFAULT '',
  BestCropScore REAL NOT NULL DEFAULT 0,
  MeanElevation REAL NOT NULL DEFAULT 0,
  MeanTempC REAL NOT NULL DEFAULT 0,
  AnnualRainMm REAL NOT NULL DEFAULT 0,
  EstimatedProfitPerYear REAL NOT NULL DEFAULT 0,
  Notes TEXT NOT NULL DEFAULT '',
  SummaryJson TEXT NOT NULL DEFAULT '',
  CreatedAt TEXT NOT NULL,
  UpdatedAt TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_AnalysisHistory_CreatedAt ON AnalysisHistory(CreatedAt);
CREATE INDEX IF NOT EXISTS IX_AnalysisHistory_Category ON AnalysisHistory(Category);
CREATE INDEX IF NOT EXISTS IX_AnalysisHistory_Status ON AnalysisHistory(Status);";
        await ExecAsync(c, tx, sql, ct);
    }

    // ------------------------------------------------------------------ profil pengguna

    public async Task<UserProfile?> GetUserProfileAsync(CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT DisplayName,Role,FarmName,Location,Email,UpdatedAt FROM UserProfiles WHERE Id=1";
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            return new UserProfile
            {
                DisplayName = r.GetString(0),
                Role = r.GetString(1),
                FarmName = r.GetString(2),
                Location = r.GetString(3),
                Email = r.GetString(4),
                UpdatedAt = FromDb(r.GetString(5)),
            };
        }, ct);

    public async Task SaveUserProfileAsync(UserProfile profile, CancellationToken ct = default)
    {
        var errors = profile.Validate();
        if (errors.Count > 0) throw new InventoryException(string.Join(" ", errors));

        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = @"
INSERT INTO UserProfiles(Id,DisplayName,Role,FarmName,Location,Email,UpdatedAt)
VALUES(1,$name,$role,$farm,$loc,$email,$now)
ON CONFLICT(Id) DO UPDATE SET
  DisplayName=$name, Role=$role, FarmName=$farm, Location=$loc, Email=$email, UpdatedAt=$now;";
            cmd.Parameters.AddWithValue("$name", profile.DisplayName.Trim());
            cmd.Parameters.AddWithValue("$role", (profile.Role ?? "").Trim());
            cmd.Parameters.AddWithValue("$farm", (profile.FarmName ?? "").Trim());
            cmd.Parameters.AddWithValue("$loc", (profile.Location ?? "").Trim());
            cmd.Parameters.AddWithValue("$email", (profile.Email ?? "").Trim());
            cmd.Parameters.AddWithValue("$now", ToDb(DateTime.UtcNow));
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }, ct);
    }

    public async Task DeleteUserProfileAsync(CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM UserProfiles WHERE Id=1";
            await cmd.ExecuteNonQueryAsync(ct);
            return 0;
        }, ct);

    // ------------------------------------------------------------------ riwayat analisis

    public async Task<long> AddAnalysisAsync(AnalysisRecord record, CancellationToken ct = default)
    {
        var errors = record.Validate();
        if (errors.Count > 0) throw new InventoryException(string.Join(" ", errors));

        return await RunAsync(async c =>
        {
            string now = ToDb(DateTime.UtcNow);
            await using var cmd = c.CreateCommand();
            cmd.CommandText = @"
INSERT INTO AnalysisHistory(
  Title,Category,Status,LocationName,Latitude,Longitude,CellMeters,ChunksPerSide,
  BestCropName,BestCropGrade,BestCropScore,MeanElevation,MeanTempC,AnnualRainMm,
  EstimatedProfitPerYear,Notes,SummaryJson,CreatedAt,UpdatedAt)
VALUES(
  $title,$cat,$status,$loc,$lat,$lon,$cell,$chunks,
  $crop,$grade,$score,$elev,$temp,$rain,
  $profit,$notes,$json,$now,$now);
SELECT last_insert_rowid();";
            cmd.Parameters.AddWithValue("$title", record.Title.Trim());
            cmd.Parameters.AddWithValue("$cat", record.Category.Trim());
            cmd.Parameters.AddWithValue("$status", record.Status.Trim());
            cmd.Parameters.AddWithValue("$loc", record.LocationName.Trim());
            cmd.Parameters.AddWithValue("$lat", record.Latitude);
            cmd.Parameters.AddWithValue("$lon", record.Longitude);
            cmd.Parameters.AddWithValue("$cell", record.CellMeters);
            cmd.Parameters.AddWithValue("$chunks", record.ChunksPerSide);
            cmd.Parameters.AddWithValue("$crop", record.BestCropName ?? "");
            cmd.Parameters.AddWithValue("$grade", record.BestCropGrade ?? "");
            cmd.Parameters.AddWithValue("$score", record.BestCropScore);
            cmd.Parameters.AddWithValue("$elev", record.MeanElevation);
            cmd.Parameters.AddWithValue("$temp", record.MeanTempC);
            cmd.Parameters.AddWithValue("$rain", record.AnnualRainMm);
            cmd.Parameters.AddWithValue("$profit", record.EstimatedProfitPerYear);
            cmd.Parameters.AddWithValue("$notes", (record.Notes ?? "").Trim());
            cmd.Parameters.AddWithValue("$json", record.SummaryJson ?? "");
            cmd.Parameters.AddWithValue("$now", now);
            return (long)(await cmd.ExecuteScalarAsync(ct))!;
        }, ct);
    }

    public async Task<List<AnalysisRecord>> GetAnalysesAsync(AnalysisFilter? filter = null, int? limit = null, CancellationToken ct = default)
    {
        filter ??= new AnalysisFilter();
        return await RunAsync(async c =>
        {
            var where = new List<string>();
            await using var cmd = c.CreateCommand();
            if (!string.IsNullOrWhiteSpace(filter.Search))
            {
                where.Add(@"(Title LIKE $s ESCAPE '\' OR LocationName LIKE $s ESCAPE '\' OR BestCropName LIKE $s ESCAPE '\' OR Notes LIKE $s ESCAPE '\')");
                cmd.Parameters.AddWithValue("$s", "%" + EscapeLike(filter.Search.Trim()) + "%");
            }
            if (!string.IsNullOrWhiteSpace(filter.Category)) { where.Add("Category=$cat"); cmd.Parameters.AddWithValue("$cat", filter.Category); }
            if (!string.IsNullOrWhiteSpace(filter.Status)) { where.Add("Status=$status"); cmd.Parameters.AddWithValue("$status", filter.Status); }
            if (filter.From is { } from) { where.Add("CreatedAt >= $from"); cmd.Parameters.AddWithValue("$from", ToDb(DateTime.SpecifyKind(from.Date, DateTimeKind.Local).ToUniversalTime())); }
            if (filter.To is { } to) { where.Add("CreatedAt < $to"); cmd.Parameters.AddWithValue("$to", ToDb(DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime())); }

            cmd.CommandText = AnalysisSelect
                + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "")
                + " ORDER BY CreatedAt DESC, Id DESC"
                + (limit is { } lim ? $" LIMIT {lim}" : "");

            var list = new List<AnalysisRecord>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadAnalysis(r));
            return list;
        }, ct);
    }

    public async Task<AnalysisRecord?> GetAnalysisAsync(long id, CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = AnalysisSelect + " WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadAnalysis(r) : null;
        }, ct);

    public async Task UpdateAnalysisMetaAsync(long id, string title, string category, string notes, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(title)) throw new InventoryException("Judul analisis wajib diisi.");
        if (title.Trim().Length > 150) throw new InventoryException("Judul analisis maksimal 150 karakter.");
        if (string.IsNullOrWhiteSpace(category)) throw new InventoryException("Kategori analisis wajib diisi.");

        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "UPDATE AnalysisHistory SET Title=$t, Category=$cat, Notes=$n, UpdatedAt=$now WHERE Id=$id";
            cmd.Parameters.AddWithValue("$t", title.Trim());
            cmd.Parameters.AddWithValue("$cat", category.Trim());
            cmd.Parameters.AddWithValue("$n", (notes ?? "").Trim());
            cmd.Parameters.AddWithValue("$now", ToDb(DateTime.UtcNow));
            cmd.Parameters.AddWithValue("$id", id);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InventoryException("Rekaman analisis sudah tidak tersedia.");
            return 0;
        }, ct);
    }

    public async Task DeleteAnalysisAsync(long id, CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM AnalysisHistory WHERE Id=$id";
            cmd.Parameters.AddWithValue("$id", id);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InventoryException("Rekaman analisis sudah tidak tersedia.");
            return 0;
        }, ct);

    public async Task<DashboardStats> GetDashboardStatsAsync(CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            int totalAnalyses = 0, completedAnalyses = 0, totalItems = 0, lowStock = 0;
            double totalValue = 0;

            await using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "SELECT COUNT(*), COALESCE(SUM(CASE WHEN Status='Selesai' THEN 1 ELSE 0 END), 0) FROM AnalysisHistory";
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct))
                {
                    totalAnalyses = r.GetInt32(0);
                    completedAnalyses = r.GetInt32(1);
                }
            }
            await using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = @"SELECT COUNT(*),
                    COALESCE(SUM(Quantity * UnitPrice), 0),
                    COALESCE(SUM(CASE WHEN MinimumStock > 0 AND Quantity <= MinimumStock THEN 1 ELSE 0 END), 0)
                    FROM InventoryItems";
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct))
                {
                    totalItems = r.GetInt32(0);
                    totalValue = r.GetDouble(1);
                    lowStock = r.GetInt32(2);
                }
            }
            return new DashboardStats(totalAnalyses, completedAnalyses, totalItems, totalValue, lowStock);
        }, ct);

    private const string AnalysisSelect = @"SELECT Id,Title,Category,Status,LocationName,Latitude,Longitude,CellMeters,ChunksPerSide,
        BestCropName,BestCropGrade,BestCropScore,MeanElevation,MeanTempC,AnnualRainMm,EstimatedProfitPerYear,
        Notes,SummaryJson,CreatedAt,UpdatedAt FROM AnalysisHistory";

    private static AnalysisRecord ReadAnalysis(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0),
        Title = r.GetString(1),
        Category = r.GetString(2),
        Status = r.GetString(3),
        LocationName = r.GetString(4),
        Latitude = r.GetDouble(5),
        Longitude = r.GetDouble(6),
        CellMeters = r.GetInt32(7),
        ChunksPerSide = r.GetInt32(8),
        BestCropName = r.GetString(9),
        BestCropGrade = r.GetString(10),
        BestCropScore = r.GetDouble(11),
        MeanElevation = r.GetDouble(12),
        MeanTempC = r.GetDouble(13),
        AnnualRainMm = r.GetDouble(14),
        EstimatedProfitPerYear = r.GetDouble(15),
        Notes = r.GetString(16),
        SummaryJson = r.GetString(17),
        CreatedAt = FromDb(r.GetString(18)),
        UpdatedAt = FromDb(r.GetString(19)),
    };
}
