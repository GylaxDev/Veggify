using System.Globalization;
using Microsoft.Data.Sqlite;
using Veggify.Models;

namespace Veggify.Services;

/// <summary>Kesalahan dengan pesan yang aman ditampilkan ke pengguna (validasi, stok kurang, atau galat database).</summary>
public sealed class InventoryException : Exception
{
    public InventoryException(string message, Exception? inner = null) : base(message, inner) { }
}

/// <summary>
/// Penyimpanan SQLite persisten untuk inventaris, transaksi stok append-only, profil pengguna, dan riwayat analisis.
/// Semua query SQL menggunakan parameter. Perubahan stok dan catatan transaksi dijalankan dalam satu transaksi atomik.
/// Skema menggunakan PRAGMA user_version (v0 -> v1 -> v2) untuk migrasi aman tanpa menghapus data lama.
/// </summary>
public sealed partial class InventoryDatabase
{
    private const int SchemaVersion = 2;
    private const string UtcFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private readonly string _connectionString;
    private readonly SemaphoreSlim _initLock = new(1, 1);
    private bool _initialized;

    public string DatabasePath { get; }

    public InventoryDatabase(string databasePath)
    {
        DatabasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString();
    }

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Veggify", "inventory.db");

    // ------------------------------------------------------------------ inisialisasi / migrasi

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;
        await _initLock.WaitAsync(ct);
        try
        {
            if (_initialized) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(DatabasePath))!);
                await using var c = await OpenRawAsync(ct);
                await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
                long version = Convert.ToInt64(await ScalarAsync(c, tx, "PRAGMA user_version"), CultureInfo.InvariantCulture);
                if (version < 1)
                {
                    bool legacy = await ColumnExistsAsync(c, tx, "InventoryItems", "Name");
                    if (legacy) await MigrateLegacyAsync(c, tx, ct);
                    else await CreateSchemaAsync(c, tx, ct);
                }
                if (version < 2)
                {
                    await CreateV2TablesAsync(c, tx, ct);
                    await ExecAsync(c, tx, $"PRAGMA user_version = {SchemaVersion}", ct);
                }
                await tx.CommitAsync(ct);
                _initialized = true;
            }
            catch (SqliteException ex) { throw new InventoryException("Database tidak dapat dibuka: " + ex.Message, ex); }
            catch (IOException ex) { throw new InventoryException("Folder database tidak dapat diakses: " + ex.Message, ex); }
            catch (UnauthorizedAccessException ex) { throw new InventoryException("Folder database tidak memiliki izin tulis: " + ex.Message, ex); }
        }
        finally { _initLock.Release(); }
    }

    private static async Task CreateSchemaAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct)
    {
        const string sql = @"
CREATE TABLE IF NOT EXISTS InventoryItems(
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  ItemName TEXT NOT NULL CHECK(length(trim(ItemName)) > 0),
  Category TEXT NOT NULL,
  Description TEXT NOT NULL DEFAULT '',
  Quantity REAL NOT NULL CHECK(Quantity >= 0),
  Unit TEXT NOT NULL,
  UnitPrice REAL NOT NULL CHECK(UnitPrice >= 0),
  MinimumStock REAL NOT NULL DEFAULT 0 CHECK(MinimumStock >= 0),
  CreatedAt TEXT NOT NULL,
  UpdatedAt TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_InventoryItems_ItemName ON InventoryItems(ItemName);
CREATE TABLE IF NOT EXISTS InventoryTransactions(
  Id INTEGER PRIMARY KEY AUTOINCREMENT,
  InventoryItemId INTEGER NOT NULL,
  ItemName TEXT NOT NULL,
  TransactionType TEXT NOT NULL,
  Quantity REAL NOT NULL CHECK(Quantity > 0),
  Notes TEXT NOT NULL DEFAULT '',
  TransactionDate TEXT NOT NULL);
CREATE INDEX IF NOT EXISTS IX_InventoryTransactions_Item ON InventoryTransactions(InventoryItemId);
CREATE INDEX IF NOT EXISTS IX_InventoryTransactions_Date ON InventoryTransactions(TransactionDate);
CREATE TRIGGER IF NOT EXISTS TR_InventoryTransactions_NoUpdate BEFORE UPDATE ON InventoryTransactions
  BEGIN SELECT RAISE(ABORT, 'Stock transactions are immutable.'); END;
CREATE TRIGGER IF NOT EXISTS TR_InventoryTransactions_NoDelete BEFORE DELETE ON InventoryTransactions
  BEGIN SELECT RAISE(ABORT, 'Stock transactions are immutable.'); END;";
        await ExecAsync(c, tx, sql, ct);
    }

    /// <summary>Memigrasikan skema lama (Name/UnitCost + InventoryMovements) tanpa menghilangkan baris data.</summary>
    private async Task MigrateLegacyAsync(SqliteConnection c, SqliteTransaction tx, CancellationToken ct)
    {
        var items = new List<(long Id, string Name, string Cat, double Qty, string Unit, double Cost)>();
        var moves = new List<(long Id, long ItemId, string Name, string Type, double Qty, string Note, string At)>();
        await using (var cmd = Cmd(c, tx, "SELECT Id,Name,Category,Quantity,Unit,UnitCost FROM InventoryItems"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) items.Add((r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDouble(3), r.GetString(4), r.GetDouble(5)));
        if (await TableExistsAsync(c, tx, "InventoryMovements"))
            await using (var cmd = Cmd(c, tx, "SELECT Id,ItemId,ItemName,MovementType,Quantity,Note,CreatedAt FROM InventoryMovements ORDER BY Id"))
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) moves.Add((r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetDouble(4), r.GetString(5), r.GetString(6)));

        await ExecAsync(c, tx, "DROP TABLE IF EXISTS InventoryMovements", ct);
        await ExecAsync(c, tx, "DROP TABLE InventoryItems", ct);
        await CreateSchemaAsync(c, tx, ct);

        string now = ToDb(DateTime.UtcNow);
        foreach (var i in items)
        {
            await using var cmd = Cmd(c, tx, @"INSERT INTO InventoryItems(Id,ItemName,Category,Description,Quantity,Unit,UnitPrice,MinimumStock,CreatedAt,UpdatedAt)
                VALUES($id,$n,$c,'',$q,$u,$p,0,$now,$now)");
            cmd.Parameters.AddWithValue("$id", i.Id); cmd.Parameters.AddWithValue("$n", string.IsNullOrWhiteSpace(i.Name) ? "(tanpa nama)" : i.Name.Trim());
            cmd.Parameters.AddWithValue("$c", i.Cat); cmd.Parameters.AddWithValue("$q", Math.Max(0, i.Qty));
            cmd.Parameters.AddWithValue("$u", string.IsNullOrWhiteSpace(i.Unit) ? "pcs" : i.Unit); cmd.Parameters.AddWithValue("$p", Math.Max(0, i.Cost));
            cmd.Parameters.AddWithValue("$now", now);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        foreach (var m in moves)
        {
            DateTime when = DateTimeOffset.TryParse(m.At, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dto) ? dto.UtcDateTime : DateTime.UtcNow;
            await using var cmd = Cmd(c, tx, @"INSERT INTO InventoryTransactions(Id,InventoryItemId,ItemName,TransactionType,Quantity,Notes,TransactionDate)
                VALUES($id,$item,$n,$t,$q,$note,$d)");
            cmd.Parameters.AddWithValue("$id", m.Id); cmd.Parameters.AddWithValue("$item", m.ItemId); cmd.Parameters.AddWithValue("$n", m.Name);
            cmd.Parameters.AddWithValue("$t", m.Type); cmd.Parameters.AddWithValue("$q", Math.Max(1e-9, m.Qty));
            cmd.Parameters.AddWithValue("$note", m.Note); cmd.Parameters.AddWithValue("$d", ToDb(when));
            await cmd.ExecuteNonQueryAsync(ct);
        }
    }

    // ------------------------------------------------------------------ barang inventaris

    public async Task<List<InventoryItem>> GetItemsAsync(string? search = null, string? category = null, bool lowStockOnly = false, CancellationToken ct = default)
    {
        return await RunAsync(async c =>
        {
            var where = new List<string>();
            await using var cmd = c.CreateCommand();
            if (!string.IsNullOrWhiteSpace(search))
            {
                where.Add(@"(ItemName LIKE $s ESCAPE '\' OR Category LIKE $s ESCAPE '\' OR Description LIKE $s ESCAPE '\')");
                cmd.Parameters.AddWithValue("$s", "%" + EscapeLike(search.Trim()) + "%");
            }
            if (!string.IsNullOrWhiteSpace(category)) { where.Add("Category = $cat"); cmd.Parameters.AddWithValue("$cat", category); }
            if (lowStockOnly) where.Add("MinimumStock > 0 AND Quantity <= MinimumStock");
            cmd.CommandText = ItemSelect + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY ItemName COLLATE NOCASE, Id";
            var list = new List<InventoryItem>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) list.Add(ReadItem(r));
            return list;
        }, ct);
    }

    public async Task<InventoryItem?> GetItemAsync(long id, CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = ItemSelect + " WHERE Id=$id"; cmd.Parameters.AddWithValue("$id", id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            return await r.ReadAsync(ct) ? ReadItem(r) : null;
        }, ct);

    /// <summary>Menyimpan barang baru. Jumlah awal > 0 dicatat sebagai transaksi IN dalam transaksi SQL yang sama.</summary>
    public async Task<long> AddItemAsync(InventoryItem item, CancellationToken ct = default)
    {
        Validate(item);
        return await RunAsync(async c =>
        {
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
            string now = ToDb(DateTime.UtcNow);
            long id;
            await using (var cmd = Cmd(c, tx, @"INSERT INTO InventoryItems(ItemName,Category,Description,Quantity,Unit,UnitPrice,MinimumStock,CreatedAt,UpdatedAt)
                VALUES($n,$c,$d,$q,$u,$p,$m,$now,$now); SELECT last_insert_rowid();"))
            {
                BindItem(cmd, item); cmd.Parameters.AddWithValue("$q", item.Quantity); cmd.Parameters.AddWithValue("$now", now);
                id = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            if (item.Quantity > 0) await InsertTransactionAsync(c, tx, id, item.ItemName.Trim(), InventoryTransaction.In, item.Quantity, "Stok awal", now, ct);
            await tx.CommitAsync(ct);
            return id;
        }, ct);
    }

    /// <summary>Memperbarui detail barang. Jumlah stok tidak diubah langsung: perubahan stok harus melalui transaksi.</summary>
    public async Task UpdateItemAsync(InventoryItem item, CancellationToken ct = default)
    {
        Validate(item);
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = @"UPDATE InventoryItems SET ItemName=$n,Category=$c,Description=$d,Unit=$u,UnitPrice=$p,MinimumStock=$m,UpdatedAt=$now WHERE Id=$id";
            BindItem(cmd, item); cmd.Parameters.AddWithValue("$now", ToDb(DateTime.UtcNow)); cmd.Parameters.AddWithValue("$id", item.Id);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InventoryException("Barang ini sudah tidak tersedia.");
            return 0;
        }, ct);
    }

    /// <summary>Menghapus barang. Riwayat transaksinya tetap disimpan (setiap baris mencatat nama barang).</summary>
    public async Task DeleteItemAsync(long id, CancellationToken ct = default) =>
        await RunAsync(async c =>
        {
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "DELETE FROM InventoryItems WHERE Id=$id"; cmd.Parameters.AddWithValue("$id", id);
            if (await cmd.ExecuteNonQueryAsync(ct) != 1) throw new InventoryException("Barang ini sudah tidak tersedia.");
            return 0;
        }, ct);

    // ------------------------------------------------------------------ transaksi stok

    /// <summary>Mengubah stok secara atomik dan mencatat baris riwayat. OUT tidak boleh melebihi stok tersedia.</summary>
    public async Task RecordTransactionAsync(long itemId, string type, double quantity, string? notes, CancellationToken ct = default)
    {
        if (type != InventoryTransaction.In && type != InventoryTransaction.Out) throw new InventoryException("Jenis transaksi harus IN atau OUT.");
        if (double.IsNaN(quantity) || double.IsInfinity(quantity) || quantity <= 0) throw new InventoryException("Jumlah harus lebih dari nol.");
        await RunAsync(async c =>
        {
            await using var tx = (SqliteTransaction)await c.BeginTransactionAsync(ct);
            string name; double current;
            await using (var read = Cmd(c, tx, "SELECT ItemName, Quantity FROM InventoryItems WHERE Id=$id"))
            {
                read.Parameters.AddWithValue("$id", itemId);
                await using var r = await read.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) throw new InventoryException("Barang ini sudah tidak tersedia.");
                name = r.GetString(0); current = r.GetDouble(1);
            }
            if (type == InventoryTransaction.Out && quantity > current + 1e-9)
                throw new InventoryException($"Stok tidak mencukupi: tersedia {current:N2}, diminta {quantity:N2}.");
            double delta = type == InventoryTransaction.In ? quantity : -quantity;
            string now = ToDb(DateTime.UtcNow);
            await using (var upd = Cmd(c, tx, "UPDATE InventoryItems SET Quantity = MAX(0, Quantity + $d), UpdatedAt=$now WHERE Id=$id"))
            {
                upd.Parameters.AddWithValue("$d", delta); upd.Parameters.AddWithValue("$now", now); upd.Parameters.AddWithValue("$id", itemId);
                await upd.ExecuteNonQueryAsync(ct);
            }
            await InsertTransactionAsync(c, tx, itemId, name, type, quantity, (notes ?? "").Trim(), now, ct);
            await tx.CommitAsync(ct);
            return 0;
        }, ct);
    }

    public async Task<List<InventoryTransaction>> GetTransactionsAsync(TransactionFilter? filter = null, CancellationToken ct = default)
    {
        filter ??= new TransactionFilter();
        return await RunAsync(async c =>
        {
            var where = new List<string>();
            await using var cmd = c.CreateCommand();
            if (filter.ItemId is { } id) { where.Add("InventoryItemId=$item"); cmd.Parameters.AddWithValue("$item", id); }
            if (!string.IsNullOrEmpty(filter.Type)) { where.Add("TransactionType=$type"); cmd.Parameters.AddWithValue("$type", filter.Type); }
            if (filter.From is { } from) { where.Add("TransactionDate >= $from"); cmd.Parameters.AddWithValue("$from", ToDb(DateTime.SpecifyKind(from.Date, DateTimeKind.Local).ToUniversalTime())); }
            if (filter.To is { } to) { where.Add("TransactionDate < $to"); cmd.Parameters.AddWithValue("$to", ToDb(DateTime.SpecifyKind(to.Date.AddDays(1), DateTimeKind.Local).ToUniversalTime())); }
            cmd.CommandText = "SELECT Id,InventoryItemId,ItemName,TransactionType,Quantity,Notes,TransactionDate FROM InventoryTransactions"
                + (where.Count > 0 ? " WHERE " + string.Join(" AND ", where) : "") + " ORDER BY TransactionDate DESC, Id DESC";
            var list = new List<InventoryTransaction>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                list.Add(new InventoryTransaction
                {
                    Id = r.GetInt64(0), InventoryItemId = r.GetInt64(1), ItemName = r.GetString(2), TransactionType = r.GetString(3),
                    Quantity = r.GetDouble(4), Notes = r.GetString(5), TransactionDate = FromDb(r.GetString(6)),
                });
            return list;
        }, ct);
    }

    // ------------------------------------------------------------------ helper

    private const string ItemSelect = "SELECT Id,ItemName,Category,Description,Quantity,Unit,UnitPrice,MinimumStock,CreatedAt,UpdatedAt FROM InventoryItems";

    private static InventoryItem ReadItem(SqliteDataReader r) => new()
    {
        Id = r.GetInt64(0), ItemName = r.GetString(1), Category = r.GetString(2), Description = r.GetString(3), Quantity = r.GetDouble(4),
        Unit = r.GetString(5), UnitPrice = r.GetDouble(6), MinimumStock = r.GetDouble(7), CreatedAt = FromDb(r.GetString(8)), UpdatedAt = FromDb(r.GetString(9)),
    };

    private static void BindItem(SqliteCommand cmd, InventoryItem i)
    {
        cmd.Parameters.AddWithValue("$n", i.ItemName.Trim()); cmd.Parameters.AddWithValue("$c", i.Category.Trim());
        cmd.Parameters.AddWithValue("$d", (i.Description ?? "").Trim()); cmd.Parameters.AddWithValue("$u", i.Unit.Trim());
        cmd.Parameters.AddWithValue("$p", i.UnitPrice); cmd.Parameters.AddWithValue("$m", i.MinimumStock);
    }

    private static void Validate(InventoryItem item)
    {
        var errors = item.Validate();
        if (errors.Count > 0) throw new InventoryException(string.Join(" ", errors));
    }

    private static async Task InsertTransactionAsync(SqliteConnection c, SqliteTransaction tx, long itemId, string name, string type, double qty, string notes, string when, CancellationToken ct)
    {
        await using var cmd = Cmd(c, tx, "INSERT INTO InventoryTransactions(InventoryItemId,ItemName,TransactionType,Quantity,Notes,TransactionDate) VALUES($i,$n,$t,$q,$notes,$d)");
        cmd.Parameters.AddWithValue("$i", itemId); cmd.Parameters.AddWithValue("$n", name); cmd.Parameters.AddWithValue("$t", type);
        cmd.Parameters.AddWithValue("$q", qty); cmd.Parameters.AddWithValue("$notes", notes); cmd.Parameters.AddWithValue("$d", when);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    internal static string EscapeLike(string s) => s.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");
    internal static string ToDb(DateTime utc) => utc.ToString(UtcFormat, CultureInfo.InvariantCulture);
    internal static DateTime FromDb(string s) =>
        DateTime.SpecifyKind(DateTime.ParseExact(s, UtcFormat, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal), DateTimeKind.Utc).ToLocalTime();

    private async Task<T> RunAsync<T>(Func<SqliteConnection, Task<T>> work, CancellationToken ct)
    {
        await InitializeAsync(ct);
        try
        {
            await using var c = await OpenRawAsync(ct);
            return await work(c);
        }
        catch (SqliteException ex) { throw new InventoryException("Galat database: " + ex.Message, ex); }
    }

    private async Task<SqliteConnection> OpenRawAsync(CancellationToken ct)
    {
        var c = new SqliteConnection(_connectionString);
        await c.OpenAsync(ct);
        await using var pragma = c.CreateCommand();
        pragma.CommandText = "PRAGMA busy_timeout = 5000;";
        await pragma.ExecuteNonQueryAsync(ct);
        return c;
    }

    private static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction tx, string sql)
    { var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql; return cmd; }

    private static async Task ExecAsync(SqliteConnection c, SqliteTransaction tx, string sql, CancellationToken ct)
    { await using var cmd = Cmd(c, tx, sql); await cmd.ExecuteNonQueryAsync(ct); }

    private static async Task<object?> ScalarAsync(SqliteConnection c, SqliteTransaction tx, string sql)
    { await using var cmd = Cmd(c, tx, sql); return await cmd.ExecuteScalarAsync(); }

    private static async Task<bool> TableExistsAsync(SqliteConnection c, SqliteTransaction tx, string table)
    {
        await using var cmd = Cmd(c, tx, "SELECT count(*) FROM sqlite_master WHERE type='table' AND name=$t");
        cmd.Parameters.AddWithValue("$t", table);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<bool> ColumnExistsAsync(SqliteConnection c, SqliteTransaction tx, string table, string column)
    {
        await using var cmd = Cmd(c, tx, "SELECT count(*) FROM pragma_table_info($t) WHERE name=$c");
        cmd.Parameters.AddWithValue("$t", table); cmd.Parameters.AddWithValue("$c", column);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(), CultureInfo.InvariantCulture) > 0;
    }
}
