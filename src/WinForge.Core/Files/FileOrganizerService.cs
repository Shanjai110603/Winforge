using System.Text.Json;
using WinForge.Common.Models;

namespace WinForge.Core.Files;

public enum OrganizationStrategy
{
    ByCategory,
    ByExtension,
    ByCreationYearMonth
}

public record PlannedFileMove(
    string SourcePath,
    string DestinationPath,
    string RelativeDestinationFolder,
    string FileName,
    long FileSizeBytes)
{
    public string FormattedSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = FileSizeBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public record OrganizationPreview(
    string SourceDirectory,
    OrganizationStrategy Strategy,
    IReadOnlyList<PlannedFileMove> PlannedMoves,
    int TotalFiles,
    long TotalSizeBytes)
{
    public string FormattedTotalSize
    {
        get
        {
            string[] suffixes = { "B", "KB", "MB", "GB", "TB" };
            int counter = 0;
            decimal number = TotalSizeBytes;
            while (Math.Round(number / 1024) >= 1)
            {
                number /= 1024;
                counter++;
            }
            return $"{number:n1} {suffixes[counter]}";
        }
    }
}

public record OrganizationManifest(
    DateTime Timestamp,
    string BaseDirectory,
    List<MoveRecord> Moves);

public record MoveRecord(string OriginalPath, string MovedPath);

public record OrganizationExecutionResult(
    bool Success,
    int FilesMoved,
    int Failures,
    string Message,
    string? ManifestPath);

public interface IFileOrganizerService
{
    Task<OrganizationPreview> PreviewOrganizationAsync(
        string directoryPath,
        OrganizationStrategy strategy,
        bool includeSubdirectories = false,
        CancellationToken cancellationToken = default);

    Task<OrganizationExecutionResult> ExecuteOrganizationAsync(
        OrganizationPreview preview,
        CancellationToken cancellationToken = default);

    Task<ActionResult> UndoOrganizationAsync(
        string manifestPath,
        CancellationToken cancellationToken = default);

    IReadOnlyList<string> GetAvailableManifests();
}

public class FileOrganizerService : IFileOrganizerService
{
    private static readonly Dictionary<string, string> ExtensionCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Documents
        [".pdf"] = "Documents", [".doc"] = "Documents", [".docx"] = "Documents",
        [".xls"] = "Documents", [".xlsx"] = "Documents", [".csv"] = "Documents",
        [".ppt"] = "Documents", [".pptx"] = "Documents", [".txt"] = "Documents",
        [".rtf"] = "Documents", [".odt"] = "Documents", [".ods"] = "Documents",

        // Images
        [".png"] = "Images", [".jpg"] = "Images", [".jpeg"] = "Images",
        [".gif"] = "Images", [".bmp"] = "Images", [".webp"] = "Images",
        [".svg"] = "Images", [".ico"] = "Images", [".tiff"] = "Images",
        [".psd"] = "Images", [".ai"] = "Images", [".raw"] = "Images",

        // Videos
        [".mp4"] = "Videos", [".mkv"] = "Videos", [".avi"] = "Videos",
        [".mov"] = "Videos", [".wmv"] = "Videos", [".flv"] = "Videos",
        [".webm"] = "Videos", [".m4v"] = "Videos", [".mpg"] = "Videos",

        // Audio
        [".mp3"] = "Audio", [".wav"] = "Audio", [".flac"] = "Audio",
        [".aac"] = "Audio", [".ogg"] = "Audio", [".m4a"] = "Audio",
        [".wma"] = "Audio", [".opus"] = "Audio",

        // Archives
        [".zip"] = "Archives", [".rar"] = "Archives", [".7z"] = "Archives",
        [".tar"] = "Archives", [".gz"] = "Archives", [".bz2"] = "Archives",
        [".xz"] = "Archives", [".iso"] = "Archives",

        // Code
        [".cs"] = "Code", [".js"] = "Code", [".ts"] = "Code",
        [".py"] = "Code", [".html"] = "Code", [".css"] = "Code",
        [".json"] = "Code", [".xml"] = "Code", [".sql"] = "Code",
        [".cpp"] = "Code", [".c"] = "Code", [".h"] = "Code",
        [".java"] = "Code", [".go"] = "Code", [".rs"] = "Code",
        [".php"] = "Code", [".sh"] = "Code", [".md"] = "Code",

        // Executables & Installers
        [".exe"] = "Executables", [".msi"] = "Executables", [".bat"] = "Executables",
        [".cmd"] = "Executables", [".ps1"] = "Executables"
    };

    private readonly string _manifestsDirectory;

    public FileOrganizerService()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        _manifestsDirectory = Path.Combine(localAppData, "WinForge", "OrganizerManifests");
        Directory.CreateDirectory(_manifestsDirectory);
    }

    public async Task<OrganizationPreview> PreviewOrganizationAsync(
        string directoryPath,
        OrganizationStrategy strategy,
        bool includeSubdirectories = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(directoryPath) || !Directory.Exists(directoryPath))
        {
            throw new DirectoryNotFoundException($"Target directory '{directoryPath}' not found.");
        }

        return await Task.Run(() =>
        {
            var dirInfo = new DirectoryInfo(directoryPath);
            var searchOption = includeSubdirectories ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;

            var files = dirInfo.GetFiles("*", searchOption);
            var plannedMoves = new List<PlannedFileMove>();
            long totalBytes = 0;

            foreach (var file in files)
            {
                cancellationToken.ThrowIfCancellationRequested();

                // Skip system/hidden files
                if ((file.Attributes & FileAttributes.Hidden) != 0 ||
                    (file.Attributes & FileAttributes.System) != 0)
                {
                    continue;
                }

                string subfolder = DetermineSubfolder(file, strategy);
                if (string.IsNullOrEmpty(subfolder)) continue;

                // Target directory path
                string targetDir = Path.Combine(directoryPath, subfolder);

                // If already in that folder, skip
                if (string.Equals(file.DirectoryName, targetDir, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                string destinationPath = Path.Combine(targetDir, file.Name);

                plannedMoves.Add(new PlannedFileMove(
                    SourcePath: file.FullName,
                    DestinationPath: destinationPath,
                    RelativeDestinationFolder: subfolder,
                    FileName: file.Name,
                    FileSizeBytes: file.Length));

                totalBytes += file.Length;
            }

            return new OrganizationPreview(
                SourceDirectory: directoryPath,
                Strategy: strategy,
                PlannedMoves: plannedMoves,
                TotalFiles: plannedMoves.Count,
                TotalSizeBytes: totalBytes);
        }, cancellationToken);
    }

    private static string DetermineSubfolder(FileInfo file, OrganizationStrategy strategy)
    {
        switch (strategy)
        {
            case OrganizationStrategy.ByCategory:
                var ext = file.Extension;
                if (!string.IsNullOrEmpty(ext) && ExtensionCategories.TryGetValue(ext, out var category))
                {
                    return category;
                }
                return "Others";

            case OrganizationStrategy.ByExtension:
                var cleanExt = file.Extension.TrimStart('.').ToUpperInvariant();
                return string.IsNullOrWhiteSpace(cleanExt) ? "NoExtension" : cleanExt;

            case OrganizationStrategy.ByCreationYearMonth:
                var date = file.LastWriteTime;
                return date.ToString("yyyy-MM");

            default:
                return "General";
        }
    }

    public async Task<OrganizationExecutionResult> ExecuteOrganizationAsync(
        OrganizationPreview preview,
        CancellationToken cancellationToken = default)
    {
        if (preview == null || preview.PlannedMoves.Count == 0)
        {
            return new OrganizationExecutionResult(
                Success: false,
                FilesMoved: 0,
                Failures: 0,
                Message: "No files to organize.",
                ManifestPath: null);
        }

        return await Task.Run(() =>
        {
            int movedCount = 0;
            int failedCount = 0;
            var moves = new List<MoveRecord>();

            var manifestPath = Path.Combine(
                _manifestsDirectory,
                $"organize_{DateTime.Now:yyyyMMdd_HHmmss}_{Guid.NewGuid():N}.json");

            foreach (var item in preview.PlannedMoves)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!File.Exists(item.SourcePath))
                    {
                        failedCount++;
                        continue;
                    }

                    var targetDir = Path.GetDirectoryName(item.DestinationPath);
                    if (!string.IsNullOrEmpty(targetDir) && !Directory.Exists(targetDir))
                    {
                        Directory.CreateDirectory(targetDir);
                    }

                    // Collision resolution: if target file already exists, create unique name
                    string destPath = item.DestinationPath;
                    if (File.Exists(destPath))
                    {
                        string dir = Path.GetDirectoryName(destPath)!;
                        string fileNameWithoutExt = Path.GetFileNameWithoutExtension(destPath);
                        string ext = Path.GetExtension(destPath);

                        int counter = 1;
                        do
                        {
                            destPath = Path.Combine(dir, $"{fileNameWithoutExt} ({counter}){ext}");
                            counter++;
                        } while (File.Exists(destPath));
                    }

                    File.Move(item.SourcePath, destPath);
                    moves.Add(new MoveRecord(item.SourcePath, destPath));
                    movedCount++;
                }
                catch
                {
                    failedCount++;
                }
            }

            // Save manifest for 100% reversible undo
            var manifest = new OrganizationManifest(
                Timestamp: DateTime.UtcNow,
                BaseDirectory: preview.SourceDirectory,
                Moves: moves);

            var json = JsonSerializer.Serialize(manifest, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(manifestPath, json);

            return new OrganizationExecutionResult(
                Success: movedCount > 0,
                FilesMoved: movedCount,
                Failures: failedCount,
                Message: $"Organized {movedCount} files into clean directories ({failedCount} skipped/failed).",
                ManifestPath: manifestPath);
        }, cancellationToken);
    }

    public async Task<ActionResult> UndoOrganizationAsync(
        string manifestPath,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(manifestPath) || !File.Exists(manifestPath))
        {
            return ActionResult.Fail("Manifest file not found or invalid.");
        }

        return await Task.Run(() =>
        {
            try
            {
                var json = File.ReadAllText(manifestPath);
                var manifest = JsonSerializer.Deserialize<OrganizationManifest>(json);
                if (manifest == null || manifest.Moves.Count == 0)
                {
                    return ActionResult.Fail("Invalid manifest data or no moves recorded.");
                }

                int restoredCount = 0;
                int failedCount = 0;

                foreach (var move in manifest.Moves)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    try
                    {
                        if (File.Exists(move.MovedPath))
                        {
                            var originalDir = Path.GetDirectoryName(move.OriginalPath);
                            if (!string.IsNullOrEmpty(originalDir) && !Directory.Exists(originalDir))
                            {
                                Directory.CreateDirectory(originalDir);
                            }

                            File.Move(move.MovedPath, move.OriginalPath);
                            restoredCount++;
                        }
                    }
                    catch
                    {
                        failedCount++;
                    }
                }

                if (restoredCount == 0) return ActionResult.Fail("No files were moved back. They may have been moved or deleted since.");

                // Kept while some files still wait to be moved back
                if (failedCount == 0)
                {
                    try { File.Delete(manifestPath); } catch { }
                }

                return ActionResult.Ok(
                    $"Restored {restoredCount} files to their original locations ({failedCount} failed).",
                    restoredCount);
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Undo operation failed: {ex.Message}");
            }
        }, cancellationToken);
    }

    public IReadOnlyList<string> GetAvailableManifests()
    {
        if (!Directory.Exists(_manifestsDirectory)) return Array.Empty<string>();
        return Directory.GetFiles(_manifestsDirectory, "organize_*.json")
            .OrderByDescending(f => File.GetCreationTimeUtc(f))
            .ToList();
    }
}
