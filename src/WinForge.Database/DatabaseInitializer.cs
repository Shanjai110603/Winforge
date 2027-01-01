using Microsoft.Data.Sqlite;

namespace WinForge.Database;

public interface IDatabaseInitializer
{
    string DatabasePath { get; }
    string ConnectionString { get; }
    void Initialize();
    SqliteConnection CreateConnection();
}

public class DatabaseInitializer : IDatabaseInitializer
{
    public string DatabasePath { get; }
    public string ConnectionString { get; }

    public DatabaseInitializer()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var dir = Path.Combine(localAppData, "WinForge");
        if (!Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        DatabasePath = Path.Combine(dir, "winforge.db");
        ConnectionString = $"Data Source={DatabasePath}";
    }

    public DatabaseInitializer(string databasePath)
    {
        DatabasePath = databasePath;
        ConnectionString = $"Data Source={DatabasePath}";
    }

    public SqliteConnection CreateConnection()
    {
        var conn = new SqliteConnection(ConnectionString);
        conn.Open();
        return conn;
    }

    public void Initialize()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = @"
            PRAGMA journal_mode = WAL;
            PRAGMA synchronous = NORMAL;

            CREATE TABLE IF NOT EXISTS audit_log (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp TEXT NOT NULL,
                module_id TEXT NOT NULL,
                action_id TEXT NOT NULL,
                target TEXT,
                details_json TEXT,
                risk_level INTEGER NOT NULL,
                is_undoable INTEGER NOT NULL,
                undo_data_json TEXT,
                status TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS settings (
                key TEXT PRIMARY KEY,
                value TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS resource_history (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                timestamp TEXT NOT NULL,
                cpu_percent REAL NOT NULL,
                ram_used_gb REAL NOT NULL,
                ram_total_gb REAL NOT NULL,
                gpu_percent REAL NOT NULL,
                disk_active_percent REAL NOT NULL,
                network_down_mbps REAL NOT NULL,
                network_up_mbps REAL NOT NULL,
                battery_percent INTEGER NOT NULL
            );

            CREATE TABLE IF NOT EXISTS profiles (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                type TEXT NOT NULL,
                config_json TEXT NOT NULL,
                is_active INTEGER DEFAULT 0,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS automation_rules (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                trigger_type TEXT NOT NULL,
                trigger_json TEXT NOT NULL,
                actions_json TEXT NOT NULL,
                is_enabled INTEGER DEFAULT 1,
                last_run TEXT,
                run_count INTEGER DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS plugins (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                version TEXT NOT NULL,
                permissions_json TEXT NOT NULL,
                is_enabled INTEGER DEFAULT 1,
                installed_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS storage_scans (
                id INTEGER PRIMARY KEY AUTOINCREMENT,
                taken_utc TEXT NOT NULL,
                root_path TEXT NOT NULL,
                is_elevated INTEGER NOT NULL,
                total_bytes INTEGER NOT NULL,
                folders_json TEXT NOT NULL
            );
        ";
        cmd.ExecuteNonQuery();
    }
}
