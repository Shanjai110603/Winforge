using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using WinForge.Core.Automation;

namespace WinForge.Database.Repositories;

public class AutomationRuleRepository : IAutomationRuleStore
{
    private const string SavedBeforeKey = "Automation_Saved";

    private static readonly JsonSerializerOptions Json = new()
    {
        Converters = { new JsonStringEnumConverter() },
        IgnoreReadOnlyProperties = true
    };

    private readonly IDatabaseInitializer _db;

    public AutomationRuleRepository(IDatabaseInitializer db)
    {
        _db = db;
    }

    // The table has no columns for these, so they are kept together with the trigger.
    private record RuleStart(string Description, TriggerDefinition Trigger, List<ConditionDefinition> Conditions);

    public IReadOnlyList<WorkflowRule>? Load()
    {
        using var conn = _db.CreateConnection();
        using (var check = conn.CreateCommand())
        {
            check.CommandText = "SELECT 1 FROM settings WHERE key = @key";
            check.Parameters.AddWithValue("@key", SavedBeforeKey);
            if (check.ExecuteScalar() == null) return null;
        }

        var rules = new List<WorkflowRule>();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, trigger_json, actions_json, is_enabled, last_run, run_count FROM automation_rules ORDER BY rowid";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            try
            {
                var start = JsonSerializer.Deserialize<RuleStart>(reader.GetString(2), Json)!;
                rules.Add(new WorkflowRule
                {
                    Id = reader.GetString(0),
                    Name = reader.GetString(1),
                    Description = start.Description,
                    Trigger = start.Trigger,
                    Conditions = start.Conditions,
                    Actions = JsonSerializer.Deserialize<List<ActionDefinition>>(reader.GetString(3), Json)!,
                    IsEnabled = reader.GetInt64(4) != 0,
                    LastTriggeredAt = reader.IsDBNull(5) ? null : DateTime.Parse(reader.GetString(5), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind),
                    ExecutionCount = reader.GetInt32(6)
                });
            }
            catch (JsonException)
            {
                // One unreadable rule must not take the others with it.
            }
        }
        return rules;
    }

    public void Save(WorkflowRule rule)
    {
        using var conn = _db.CreateConnection();
        using var transaction = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = @"
            INSERT INTO automation_rules (id, name, trigger_type, trigger_json, actions_json, is_enabled, last_run, run_count)
            VALUES (@id, @name, @type, @trigger, @actions, @enabled, @last, @count)
            ON CONFLICT(id) DO UPDATE SET name = @name, trigger_type = @type, trigger_json = @trigger, actions_json = @actions,
                is_enabled = @enabled, last_run = @last, run_count = @count;
            INSERT OR IGNORE INTO settings (key, value, updated_at) VALUES (@key, 'true', @now);
        ";
        cmd.Parameters.AddWithValue("@id", rule.Id);
        cmd.Parameters.AddWithValue("@name", rule.Name);
        cmd.Parameters.AddWithValue("@type", rule.Trigger.Type.ToString());
        cmd.Parameters.AddWithValue("@trigger", JsonSerializer.Serialize(new RuleStart(rule.Description, rule.Trigger, rule.Conditions), Json));
        cmd.Parameters.AddWithValue("@actions", JsonSerializer.Serialize(rule.Actions, Json));
        cmd.Parameters.AddWithValue("@enabled", rule.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("@last", (object?)rule.LastTriggeredAt?.ToString("o") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("@count", rule.ExecutionCount);
        cmd.Parameters.AddWithValue("@key", SavedBeforeKey);
        cmd.Parameters.AddWithValue("@now", DateTime.UtcNow.ToString("o"));
        cmd.ExecuteNonQuery();
        transaction.Commit();
    }

    public void Delete(string id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM automation_rules WHERE id = @id";
        cmd.Parameters.AddWithValue("@id", id);
        cmd.ExecuteNonQuery();
    }
}
