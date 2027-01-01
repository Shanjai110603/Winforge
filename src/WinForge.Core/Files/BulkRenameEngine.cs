using System.Text.RegularExpressions;
using WinForge.Common.Enums;
using WinForge.Common.Models;

namespace WinForge.Core.Files;

public enum RenameCaseTransform
{
    None,
    LowerCase,
    UpperCase,
    TitleCase,
    SentenceCase
}

public enum RenameItemStatus
{
    Unchanged,
    Renamed,
    ConflictTargetExists,
    ConflictDuplicateTarget,
    InvalidName
}

public record RenameRule
{
    public string? FindText { get; init; }
    public string? ReplaceText { get; init; }
    public bool MatchCase { get; init; }
    public bool UseRegex { get; init; }
    public string? Prefix { get; init; }
    public string? Suffix { get; init; }
    public RenameCaseTransform CaseTransform { get; init; } = RenameCaseTransform.None;
    public bool AddNumbering { get; init; }
    public int NumberStart { get; init; } = 1;
    public int NumberStep { get; init; } = 1;
    public int NumberPadding { get; init; } = 2; // e.g. "01"
    public string? NewExtension { get; init; }
}

public record RenamePreviewItem
{
    public string OriginalFullPath { get; init; } = string.Empty;
    public string OriginalFileName { get; init; } = string.Empty;
    public string NewFileName { get; init; } = string.Empty;
    public string NewFullPath { get; init; } = string.Empty;
    public RenameItemStatus Status { get; init; } = RenameItemStatus.Unchanged;
    public string? ConflictMessage { get; init; }

    public bool HasConflict => Status == RenameItemStatus.ConflictTargetExists ||
                               Status == RenameItemStatus.ConflictDuplicateTarget ||
                               Status == RenameItemStatus.InvalidName;
}

public record RenameManifest
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public DateTime Timestamp { get; init; } = DateTime.UtcNow;
    public List<RenamePair> Operations { get; init; } = new();
}

public record RenamePair(string OriginalPath, string RenamedPath);

public interface IBulkRenameEngine
{
    IReadOnlyList<RenamePreviewItem> GeneratePreview(IReadOnlyList<string> filePaths, RenameRule rule);
    Task<ActionResult> ExecuteRenameAsync(IReadOnlyList<RenamePreviewItem> previewItems, CancellationToken cancellationToken = default);
    Task<ActionResult> UndoRenameAsync(string manifestJson, CancellationToken cancellationToken = default);
}

public class BulkRenameEngine : IBulkRenameEngine
{
    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();

    public IReadOnlyList<RenamePreviewItem> GeneratePreview(IReadOnlyList<string> filePaths, RenameRule rule)
    {
        var previewList = new List<RenamePreviewItem>(filePaths.Count);
        var targetPathSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        int counter = rule.NumberStart;

        for (int i = 0; i < filePaths.Count; i++)
        {
            var originalPath = filePaths[i];
            if (!File.Exists(originalPath) && !Directory.Exists(originalPath))
            {
                continue;
            }

            var directory = Path.GetDirectoryName(originalPath) ?? string.Empty;
            var fileNameWithoutExt = Path.GetFileNameWithoutExtension(originalPath);
            var extension = Path.GetExtension(originalPath);

            var newName = TransformName(fileNameWithoutExt, rule, counter);
            counter += rule.NumberStep;

            // Handle extension change
            var targetExt = extension;
            if (!string.IsNullOrWhiteSpace(rule.NewExtension))
            {
                targetExt = rule.NewExtension.StartsWith('.') ? rule.NewExtension : $".{rule.NewExtension}";
            }

            var finalFileName = $"{newName}{targetExt}";
            var newFullPath = Path.Combine(directory, finalFileName);

            var status = RenameItemStatus.Unchanged;
            string? conflictMessage = null;

            if (finalFileName.IndexOfAny(InvalidFileNameChars) >= 0)
            {
                status = RenameItemStatus.InvalidName;
                conflictMessage = "Contains invalid Windows filename characters.";
            }
            else if (string.Equals(originalPath, newFullPath, StringComparison.Ordinal))
            {
                status = RenameItemStatus.Unchanged;
            }
            else if (targetPathSet.Contains(newFullPath))
            {
                status = RenameItemStatus.ConflictDuplicateTarget;
                conflictMessage = "Another file will be renamed to this exact name.";
            }
            else if ((File.Exists(newFullPath) || Directory.Exists(newFullPath)) &&
                     !string.Equals(originalPath, newFullPath, StringComparison.OrdinalIgnoreCase))
            {
                status = RenameItemStatus.ConflictTargetExists;
                conflictMessage = "A file with this target name already exists on disk.";
            }
            else
            {
                status = RenameItemStatus.Renamed;
            }

            targetPathSet.Add(newFullPath);

            previewList.Add(new RenamePreviewItem
            {
                OriginalFullPath = originalPath,
                OriginalFileName = Path.GetFileName(originalPath),
                NewFileName = finalFileName,
                NewFullPath = newFullPath,
                Status = status,
                ConflictMessage = conflictMessage
            });
        }

        return previewList;
    }

    public async Task<ActionResult> ExecuteRenameAsync(IReadOnlyList<RenamePreviewItem> previewItems, CancellationToken cancellationToken = default)
    {
        var itemsToRename = previewItems.Where(p => p.Status == RenameItemStatus.Renamed).ToList();
        if (itemsToRename.Count == 0)
        {
            return ActionResult.Fail("No items to rename or all items have conflicts.");
        }

        var anyConflicts = previewItems.Any(p => p.HasConflict);
        if (anyConflicts)
        {
            return ActionResult.Fail("Cannot execute rename while unresolved conflicts exist.");
        }

        var manifest = new RenameManifest();
        int renamedCount = 0;
        int failedCount = 0;
        string? firstError = null;

        await Task.Run(() =>
        {
            foreach (var item in itemsToRename)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (File.Exists(item.OriginalFullPath)) SafeMoveFile(item.OriginalFullPath, item.NewFullPath);
                    else if (Directory.Exists(item.OriginalFullPath)) SafeMoveDirectory(item.OriginalFullPath, item.NewFullPath);
                    else continue;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // The rest still get renamed, and what was renamed can still be undone.
                    firstError ??= $"{item.OriginalFileName}: {ex.Message}";
                    failedCount++;
                    continue;
                }
                manifest.Operations.Add(new RenamePair(item.OriginalFullPath, item.NewFullPath));
                renamedCount++;
            }
        }, cancellationToken);

        if (renamedCount == 0) return ActionResult.Fail($"Nothing was renamed. {firstError}".TrimEnd());

        var manifestJson = System.Text.Json.JsonSerializer.Serialize(manifest);
        var failures = failedCount > 0 ? $" {failedCount} could not be renamed: {firstError}" : string.Empty;
        return ActionResult.Ok($"Successfully renamed {renamedCount} items.{failures}", renamedCount, isUndoable: true, undoPayload: manifestJson);
    }

    public async Task<ActionResult> UndoRenameAsync(string manifestJson, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifestJson))
        {
            return ActionResult.Fail("Invalid or missing undo manifest.");
        }

        var manifest = System.Text.Json.JsonSerializer.Deserialize<RenameManifest>(manifestJson);
        if (manifest == null || manifest.Operations.Count == 0)
        {
            return ActionResult.Fail("Undo manifest contains no operations.");
        }

        int restoredCount = 0;
        string? firstError = null;
        await Task.Run(() =>
        {
            // Reverse order for safe folder unrolling
            for (int i = manifest.Operations.Count - 1; i >= 0; i--)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var op = manifest.Operations[i];

                try
                {
                    if (File.Exists(op.RenamedPath)) SafeMoveFile(op.RenamedPath, op.OriginalPath);
                    else if (Directory.Exists(op.RenamedPath)) SafeMoveDirectory(op.RenamedPath, op.OriginalPath);
                    else continue;
                    restoredCount++;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    firstError ??= ex.Message;
                }
            }
        }, cancellationToken);

        if (restoredCount == 0) return ActionResult.Fail(firstError ?? "The renamed files are no longer there.");
        var missed = manifest.Operations.Count - restoredCount;
        return ActionResult.Ok($"Successfully reverted {restoredCount} renamed items.{(missed > 0 ? $" {missed} could not be reverted." : string.Empty)}", restoredCount);
    }

    private static void SafeMoveFile(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(from, to, StringComparison.Ordinal))
        {
            // Windows NTFS case-only rename requires a two-step move
            var temp = from + $".wf_tmp_{Guid.NewGuid():N}";
            File.Move(from, temp);
            File.Move(temp, to);
        }
        else
        {
            File.Move(from, to);
        }
    }

    private static void SafeMoveDirectory(string from, string to)
    {
        if (string.Equals(from, to, StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(from, to, StringComparison.Ordinal))
        {
            // Windows NTFS case-only rename requires a two-step move
            var temp = from + $".wf_tmp_{Guid.NewGuid():N}";
            Directory.Move(from, temp);
            Directory.Move(temp, to);
        }
        else
        {
            Directory.Move(from, to);
        }
    }

    private static string TransformName(string originalName, RenameRule rule, int currentNumber)
    {
        var result = originalName;

        // 1. Find / Replace
        if (!string.IsNullOrEmpty(rule.FindText))
        {
            if (rule.UseRegex)
            {
                var options = rule.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
                result = Regex.Replace(result, rule.FindText, rule.ReplaceText ?? string.Empty, options);
            }
            else
            {
                var comparison = rule.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
                result = ReplaceString(result, rule.FindText, rule.ReplaceText ?? string.Empty, comparison);
            }
        }

        // 2. Case Transformation
        result = rule.CaseTransform switch
        {
            RenameCaseTransform.LowerCase => result.ToLowerInvariant(),
            RenameCaseTransform.UpperCase => result.ToUpperInvariant(),
            RenameCaseTransform.TitleCase => ToTitleCase(result),
            RenameCaseTransform.SentenceCase => ToSentenceCase(result),
            _ => result
        };

        // 3. Prefix & Suffix
        if (!string.IsNullOrEmpty(rule.Prefix))
        {
            result = $"{rule.Prefix}{result}";
        }

        if (!string.IsNullOrEmpty(rule.Suffix))
        {
            result = $"{result}{rule.Suffix}";
        }

        // 4. Numbering
        if (rule.AddNumbering)
        {
            var paddedNumber = currentNumber.ToString($"D{rule.NumberPadding}");
            result = $"{result}_{paddedNumber}";
        }

        return result;
    }

    private static string ReplaceString(string source, string find, string replace, StringComparison comparison)
    {
        int index = source.IndexOf(find, comparison);
        if (index < 0) return source;

        var sb = new System.Text.StringBuilder();
        int previousIndex = 0;

        while (index >= 0)
        {
            sb.Append(source, previousIndex, index - previousIndex);
            sb.Append(replace);
            previousIndex = index + find.Length;
            index = source.IndexOf(find, previousIndex, comparison);
        }

        sb.Append(source, previousIndex, source.Length - previousIndex);
        return sb.ToString();
    }

    private static string ToTitleCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        return System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLowerInvariant());
    }

    private static string ToSentenceCase(string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        var lower = text.ToLowerInvariant();
        return char.ToUpperInvariant(lower[0]) + (lower.Length > 1 ? lower.Substring(1) : string.Empty);
    }
}
