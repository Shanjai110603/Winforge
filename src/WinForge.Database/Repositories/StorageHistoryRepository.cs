using System.Globalization;
using System.Text.Json;
using WinForge.Core.Storage;

namespace WinForge.Database.Repositories;

public class StorageHistoryRepository : IStorageHistoryStore
{
    private readonly IDatabaseInitializer _db;

    public StorageHistoryRepository(IDatabaseInitializer db)
    {
        _db = db;
    }

    public void Save(StorageSnapshot snapshot)
    {
        using var conn = _db.CreateConnection();
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        // One scan a day is enough to see growth, and a year of them is kept.
        cmd.CommandText = @"
            DELETE FROM storage_scans
            WHERE taken_utc < @oldest
               OR (root_path = @root AND is_elevated = @elevated AND substr(taken_utc, 1, 10) = substr(@taken, 1, 10));
            INSERT INTO storage_scans (taken_utc, root_path, is_elevated, total_bytes, folders_json)
            VALUES (@taken, @root, @elevated, @total, @folders);
        ";
        cmd.Parameters.AddWithValue("@taken", snapshot.TakenUtc.ToString("o"));
        cmd.Parameters.AddWithValue("@oldest", snapshot.TakenUtc.AddDays(-400).ToString("o"));
        cmd.Parameters.AddWithValue("@root", snapshot.RootPath);
        cmd.Parameters.AddWithValue("@elevated", snapshot.IsElevated ? 1 : 0);
        cmd.Parameters.AddWithValue("@total", snapshot.TotalBytes);
        cmd.Parameters.AddWithValue("@folders", JsonSerializer.Serialize(snapshot.Folders));
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public IReadOnlyList<StorageSnapshot> GetAll(string rootPath, bool isElevated)
    {
        var list = new List<StorageSnapshot>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT taken_utc, root_path, total_bytes, folders_json FROM storage_scans
            WHERE root_path = @root COLLATE NOCASE AND is_elevated = @elevated ORDER BY taken_utc DESC";
        cmd.Parameters.AddWithValue("@root", rootPath);
        cmd.Parameters.AddWithValue("@elevated", isElevated ? 1 : 0);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new StorageSnapshot
            {
                TakenUtc = DateTime.Parse(reader.GetString(0), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                RootPath = reader.GetString(1),
                IsElevated = isElevated,
                TotalBytes = reader.GetInt64(2),
                Folders = JsonSerializer.Deserialize<Dictionary<string, long>>(reader.GetString(3)) ?? new()
            });
        }
        return list;
    }
}
