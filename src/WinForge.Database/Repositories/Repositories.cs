using Microsoft.Data.Sqlite;
using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Database.Repositories;

public interface IAuditRepository
{
    void Insert(AuditEntry entry);
    Task InsertAsync(AuditEntry entry) => Task.Run(() => Insert(entry));
    IReadOnlyList<AuditEntry> GetRecent(int count = 50);
    AuditEntry? GetById(long id);
    void MarkUndone(long id);
}

public class AuditRepository : IAuditRepository
{
    private readonly IDatabaseInitializer _db;

    public AuditRepository(IDatabaseInitializer db)
    {
        _db = db;
    }

    public void Insert(AuditEntry entry)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO audit_log (timestamp, module_id, action_id, target, details_json, risk_level, is_undoable, undo_data_json, status)
            VALUES (@ts, @mod, @act, @target, @details, @risk, @undoable, @undoData, @status);
        ";
        cmd.Parameters.AddWithValue("@ts", entry.Timestamp.ToString("o"));
        cmd.Parameters.AddWithValue("@mod", entry.ModuleId);
        cmd.Parameters.AddWithValue("@act", entry.ActionId);
        cmd.Parameters.AddWithValue("@target", (object?)entry.Target ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@details", (object?)entry.DetailsJson ?? "{}");
        cmd.Parameters.AddWithValue("@risk", (int)entry.RiskLevel);
        cmd.Parameters.AddWithValue("@undoable", entry.IsUndoable ? 1 : 0);
        cmd.Parameters.AddWithValue("@undoData", (object?)entry.UndoDataJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@status", entry.Status);
        cmd.ExecuteNonQuery();
    }

    public Task InsertAsync(AuditEntry entry) => Task.Run(() => Insert(entry));

    public IReadOnlyList<AuditEntry> GetRecent(int count = 50)
    {
        var list = new List<AuditEntry>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp, module_id, action_id, target, details_json, risk_level, is_undoable, undo_data_json, status FROM audit_log ORDER BY id DESC LIMIT @count";
        cmd.Parameters.AddWithValue("@count", count);

        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new AuditEntry
            {
                Id = reader.GetInt64(0),
                Timestamp = DateTime.Parse(reader.GetString(1)),
                ModuleId = reader.GetString(2),
                ActionId = reader.GetString(3),
                Target = reader.IsDBNull(4) ? "" : reader.GetString(4),
                DetailsJson = reader.IsDBNull(5) ? "{}" : reader.GetString(5),
                RiskLevel = (ActionRisk)reader.GetInt32(6),
                IsUndoable = reader.GetInt32(7) == 1,
                UndoDataJson = reader.IsDBNull(8) ? null : reader.GetString(8),
                Status = reader.GetString(9)
            });
        }

        return list;
    }

    public AuditEntry? GetById(long id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, timestamp, module_id, action_id, target, details_json, risk_level, is_undoable, undo_data_json, status FROM audit_log WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);

        using var reader = cmd.ExecuteReader();
        if (reader.Read())
        {
            return new AuditEntry
            {
                Id = reader.GetInt64(0),
                Timestamp = DateTime.Parse(reader.GetString(1)),
                ModuleId = reader.GetString(2),
                ActionId = reader.GetString(3),
                Target = reader.IsDBNull(4) ? "" : reader.GetString(4),
                DetailsJson = reader.IsDBNull(5) ? "{}" : reader.GetString(5),
                RiskLevel = (ActionRisk)reader.GetInt32(6),
                IsUndoable = reader.GetInt32(7) == 1,
                UndoDataJson = reader.IsDBNull(8) ? null : reader.GetString(8),
                Status = reader.GetString(9)
            };
        }

        return null;
    }

    public void MarkUndone(long id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE audit_log SET status = 'Undone', is_undoable = 0 WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }
}

public interface ISettingsRepository
{
    string? Get(string key);
    void Set(string key, string value);
    IReadOnlyDictionary<string, string> GetAll();
}

public class SettingsRepository : ISettingsRepository
{
    private readonly IDatabaseInitializer _db;

    public SettingsRepository(IDatabaseInitializer db)
    {
        _db = db;
    }

    public string? Get(string key)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM settings WHERE key = @key";
        cmd.Parameters.AddWithValue("@key", key);
        var result = cmd.ExecuteScalar();
        return result?.ToString();
    }

    public void Set(string key, string value)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO settings (key, value, updated_at)
            VALUES (@key, @val, @up)
            ON CONFLICT(key) DO UPDATE SET value = @val, updated_at = @up;
        ";
        cmd.Parameters.AddWithValue("@key", key);
        cmd.Parameters.AddWithValue("@val", value);
        cmd.Parameters.AddWithValue("@up", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyDictionary<string, string> GetAll()
    {
        var dict = new Dictionary<string, string>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT key, value FROM settings";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            dict[reader.GetString(0)] = reader.GetString(1);
        }
        return dict;
    }
}

public interface IResourceHistoryRepository
{
    void InsertSample(SystemMetrics metrics);
    IReadOnlyList<SystemMetrics> GetRecentSamples(int count = 60);
    int PruneOldSamples(TimeSpan retention);
}

public class ResourceHistoryRepository : IResourceHistoryRepository
{
    private const double UnknownGpu = -1; // The column does not allow nulls

    private readonly IDatabaseInitializer _db;

    public ResourceHistoryRepository(IDatabaseInitializer db)
    {
        _db = db;
    }

    public void InsertSample(SystemMetrics metrics)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            INSERT INTO resource_history (timestamp, cpu_percent, ram_used_gb, ram_total_gb, gpu_percent, disk_active_percent, network_down_mbps, network_up_mbps, battery_percent)
            VALUES (@ts, @cpu, @ramU, @ramT, @gpu, @disk, @down, @up, @bat);
        ";
        cmd.Parameters.AddWithValue("@ts", metrics.Timestamp.ToString("o"));
        cmd.Parameters.AddWithValue("@cpu", metrics.CpuPercent);
        cmd.Parameters.AddWithValue("@ramU", metrics.RamUsedGb);
        cmd.Parameters.AddWithValue("@ramT", metrics.RamTotalGb);
        cmd.Parameters.AddWithValue("@gpu", metrics.GpuPercent ?? UnknownGpu);
        cmd.Parameters.AddWithValue("@disk", metrics.DiskActivePercent);
        cmd.Parameters.AddWithValue("@down", metrics.NetworkDownloadMbps);
        cmd.Parameters.AddWithValue("@up", metrics.NetworkUploadMbps);
        cmd.Parameters.AddWithValue("@bat", metrics.BatteryPercent);
        cmd.ExecuteNonQuery();
    }

    public IReadOnlyList<SystemMetrics> GetRecentSamples(int count = 60)
    {
        var list = new List<SystemMetrics>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            SELECT timestamp, cpu_percent, ram_used_gb, ram_total_gb, gpu_percent, disk_active_percent, network_down_mbps, network_up_mbps, battery_percent
            FROM resource_history ORDER BY id DESC LIMIT @count;
        ";
        cmd.Parameters.AddWithValue("@count", count);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            list.Add(new SystemMetrics
            {
                Timestamp = DateTime.Parse(reader.GetString(0)),
                CpuPercent = reader.GetDouble(1),
                RamUsedGb = reader.GetDouble(2),
                RamTotalGb = reader.GetDouble(3),
                GpuPercent = reader.GetDouble(4) is var gpu && gpu == UnknownGpu ? null : gpu,
                DiskActivePercent = reader.GetDouble(5),
                NetworkDownloadMbps = reader.GetDouble(6),
                NetworkUploadMbps = reader.GetDouble(7),
                BatteryPercent = reader.GetInt32(8)
            });
        }
        list.Reverse(); // Chronological order
        return list;
    }

    public int PruneOldSamples(TimeSpan retention)
    {
        var cutoff = DateTime.UtcNow.Subtract(retention).ToString("o");
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM resource_history WHERE timestamp < @cutoff;";
        cmd.Parameters.AddWithValue("@cutoff", cutoff);
        return cmd.ExecuteNonQuery();
    }
}
