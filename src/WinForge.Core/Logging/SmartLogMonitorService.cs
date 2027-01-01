using System;
using System.Collections.Generic;
using System.Diagnostics.Eventing.Reader;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using WinForge.Core.Hardware;

namespace WinForge.Core.Logging;

public interface ISmartLogMonitorService
{
    Task<IReadOnlyList<SmartLogItem>> GetRecentLogsAsync(SmartLogCategory? categoryFilter = null, int maxCount = 50, CancellationToken ct = default);
    Task<string> ExportHealthLogReportAsync(CancellationToken ct = default);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class SmartLogMonitorService : ISmartLogMonitorService
{
    public async Task<IReadOnlyList<SmartLogItem>> GetRecentLogsAsync(SmartLogCategory? categoryFilter = null, int maxCount = 50, CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var items = new List<SmartLogItem>();
            var allRead = true;

            // 1. Query Application Crash Logs
            if (categoryFilter is null or SmartLogCategory.AppCrash)
            {
                allRead &= QueryLog("Application", "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]", record =>
                {
                    var id = record.Id;
                    // Windows logs crashes (1000) and hangs (1002) under its own name. The program is the first value.
                    var program = id is 1000 or 1002 && record.Properties.Count > 0 ? record.Properties[0].Value as string : null;
                    var appName = !string.IsNullOrWhiteSpace(program) ? program : record.ProviderName ?? "Application";
                    string desc = record.FormatDescription() ?? "An application encountered an unhandled exception.";

                    string plainSummary;
                    string whyItMatters;
                    string recommendedAction;

                    if (id == 1000)
                    {
                        plainSummary = $"{appName} stopped responding and crashed.";
                        whyItMatters = "The application closed abruptly. Any unsaved work in that program may have been lost.";
                        recommendedAction = "Restart the application. If it crashes repeatedly, check for updates or reinstall.";
                    }
                    else if (id == 1002)
                    {
                        plainSummary = $"{appName} hung and became unresponsive.";
                        whyItMatters = "The application froze waiting for a system resource or background calculation.";
                        recommendedAction = "Allow a few moments for the task to finish, or close via WinForge Process Manager.";
                    }
                    else
                    {
                        plainSummary = $"{appName} reported an error.";
                        whyItMatters = "A non-critical program malfunction was logged.";
                        recommendedAction = "No action required unless the program is behaving erratically.";
                    }

                    return new SmartLogItem
                    {
                        Timestamp = record.TimeCreated ?? DateTime.UtcNow,
                        Category = SmartLogCategory.AppCrash,
                        Severity = HealthRating.Warning,
                        Title = $"{appName} Crash / Fault",
                        SourceAppOrDevice = appName,
                        EventId = id,
                        PlainEnglishSummary = plainSummary,
                        WhyItMatters = whyItMatters,
                        RecommendedAction = recommendedAction,
                        RawDetails = desc.Length > 200 ? desc[..200] + "..." : desc
                    };
                }, items, maxCount / 2);
            }

            // 2. Query System & Hardware Warnings (BSOD, Kernel-Power, Disk)
            if (categoryFilter is null or SmartLogCategory.SystemHardware)
            {
                allRead &= QueryLog("System", "*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= 604800000]]]", record =>
                {
                    var id = record.Id;
                    var provider = record.ProviderName ?? "System";
                    string desc = record.FormatDescription() ?? "A system event was logged.";

                    string title = "System Warning";
                    string plainSummary;
                    string whyItMatters;
                    string recommendedAction;
                    var severity = HealthRating.Warning;

                    if (id == 41)
                    {
                        title = "Unexpected Power Loss / Reboot";
                        plainSummary = "Your computer restarted suddenly without a normal Windows shutdown.";
                        whyItMatters = "This usually happens when power is cut, battery dies, or the PC hard freezes.";
                        recommendedAction = "Check power cables and battery health. If frequent, test hardware stability.";
                        severity = HealthRating.Critical;
                    }
                    else if (id == 6008)
                    {
                        title = "Previous Shutdown Was Unexpected";
                        plainSummary = "Windows noticed that the last system shutdown was not completed cleanly.";
                        whyItMatters = "Harmless if you held the power button down, but warrants checking if it happened randomly.";
                        recommendedAction = "Ensure Windows finishes installing updates before turning off your PC.";
                    }
                    else if (id == 1001)
                    {
                        title = "Blue Screen of Death (BSOD) Recovery";
                        plainSummary = "Your PC encountered a blue screen crash and safely restarted.";
                        whyItMatters = "A kernel driver or memory error caused Windows to protect itself by restarting.";
                        recommendedAction = "Update your graphics and chipset drivers. Run WinForge Memory Test.";
                        severity = HealthRating.Critical;
                    }
                    else if (id == 7)
                    {
                        title = "Disk Bad Block Detected";
                        plainSummary = "Your hard drive / SSD encountered a bad block during a read/write operation.";
                        whyItMatters = "This may indicate physical wear on your storage drive.";
                        recommendedAction = "Back up important files immediately and inspect drive health in WinForge.";
                        severity = HealthRating.Critical;
                    }
                    else
                    {
                        plainSummary = $"System component '{provider}' logged a warning.";
                        whyItMatters = "Windows logged a background operational notice.";
                        recommendedAction = "No action necessary.";
                    }

                    return new SmartLogItem
                    {
                        Timestamp = record.TimeCreated ?? DateTime.UtcNow,
                        Category = SmartLogCategory.SystemHardware,
                        Severity = severity,
                        Title = title,
                        SourceAppOrDevice = provider,
                        EventId = id,
                        PlainEnglishSummary = plainSummary,
                        WhyItMatters = whyItMatters,
                        RecommendedAction = recommendedAction,
                        RawDetails = desc.Length > 200 ? desc[..200] + "..." : desc
                    };
                }, items, maxCount / 2);
            }

            // Silence is good news only if the logs could be read.
            if (items.Count == 0 && !allRead) throw new InvalidOperationException("Windows did not let WinForge read its event logs.");
            if (items.Count == 0)
            {
                items.Add(new SmartLogItem
                {
                    Timestamp = DateTime.UtcNow,
                    Category = SmartLogCategory.SystemHardware,
                    Severity = HealthRating.Good,
                    Title = "Clean System Health Record",
                    SourceAppOrDevice = "Windows Kernel",
                    EventId = 0,
                    PlainEnglishSummary = "No crashes, bluescreens, or disk errors found in the last 7 days!",
                    WhyItMatters = "Your operating system is running cleanly without recorded stability issues.",
                    RecommendedAction = "Keep your PC updated and enjoy a smooth experience.",
                    RawDetails = "0 error events logged."
                });
            }

            return (IReadOnlyList<SmartLogItem>)items
                .OrderByDescending(i => i.Timestamp)
                .Take(maxCount)
                .ToList();
        }, ct);
    }

    public async Task<string> ExportHealthLogReportAsync(CancellationToken ct = default)
    {
        var logs = await GetRecentLogsAsync(null, 100, ct);

        return await Task.Run(() =>
        {
            var sb = new StringBuilder();
            sb.AppendLine("# WinForge PC Health & Issue Diagnostic Report");
            sb.AppendLine($"Generated: {DateTime.Now:F}");
            sb.AppendLine($"Device Name: {Environment.MachineName}");
            sb.AppendLine($"Operating System: {Environment.OSVersion}");
            sb.AppendLine(new string('-', 60));
            sb.AppendLine();

            foreach (var item in logs)
            {
                sb.AppendLine($"[{item.SeverityIcon} {item.CategoryDisplayName}] {item.Title}");
                sb.AppendLine($"Time: {item.FormattedTime} (Event ID: {item.EventId})");
                sb.AppendLine($"Source: {item.SourceAppOrDevice}");
                sb.AppendLine($"What Happened: {item.PlainEnglishSummary}");
                sb.AppendLine($"Why It Matters: {item.WhyItMatters}");
                sb.AppendLine($"Recommended Fix: {item.RecommendedAction}");
                sb.AppendLine();
            }

            var exportPath = Path.Combine(Path.GetTempPath(), $"WinForge_Health_Report_{DateTime.Now:yyyyMMdd_HHmmss}.txt");
            File.WriteAllText(exportPath, sb.ToString());
            return exportPath;
        }, ct);
    }

    private static bool QueryLog(string logName, string queryStr, Func<EventRecord, SmartLogItem> mapper, List<SmartLogItem> target, int limit)
    {
        try
        {
            var query = new EventLogQuery(logName, PathType.LogName, queryStr) { ReverseDirection = true };
            using var reader = new EventLogReader(query);

            int count = 0;
            for (var record = reader.ReadEvent(); record != null && count < limit; record = reader.ReadEvent())
            {
                using (record)
                {
                    try
                    {
                        var mapped = mapper(record);
                        target.Add(mapped);
                        count++;
                    }
                    catch { }
                }
            }
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException)
        {
            return false;
        }
        return true;
    }
}
