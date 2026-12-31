using System.Security.Cryptography;
using WinForge.Common.Models;

namespace WinForge.Core.Files;

public record FileChecksumResult(
    string FilePath,
    string FileName,
    long FileSizeBytes,
    string Md5,
    string Sha1,
    string Sha256,
    string Sha512,
    TimeSpan CalculationTime)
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

public interface IFileChecksumService
{
    Task<FileChecksumResult> ComputeHashesAsync(
        string filePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default);

    bool VerifyHash(string actualHash, string expectedHash);
}

public class FileChecksumService : IFileChecksumService
{
    private const int BufferSize = 128 * 1024; // 128 KB buffer for fast sequential disk I/O

    public async Task<FileChecksumResult> ComputeHashesAsync(
        string filePath,
        IProgress<double>? progress = null,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            throw new FileNotFoundException($"Target file was not found: '{filePath}'");
        }

        var fileInfo = new FileInfo(filePath);
        var fileSizeBytes = fileInfo.Length;
        var sw = System.Diagnostics.Stopwatch.StartNew();

        return await Task.Run(() =>
        {
            using var md5 = MD5.Create();
            using var sha1 = SHA1.Create();
            using var sha256 = SHA256.Create();
            using var sha512 = SHA512.Create();

            using var stream = new FileStream(
                filePath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read,
                BufferSize,
                FileOptions.SequentialScan);

            var buffer = new byte[BufferSize];
            long totalRead = 0;
            int bytesRead;

            while ((bytesRead = stream.Read(buffer, 0, buffer.Length)) > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();

                totalRead += bytesRead;

                if (totalRead < fileSizeBytes)
                {
                    md5.TransformBlock(buffer, 0, bytesRead, null, 0);
                    sha1.TransformBlock(buffer, 0, bytesRead, null, 0);
                    sha256.TransformBlock(buffer, 0, bytesRead, null, 0);
                    sha512.TransformBlock(buffer, 0, bytesRead, null, 0);
                }
                else
                {
                    // Last block
                    md5.TransformFinalBlock(buffer, 0, bytesRead);
                    sha1.TransformFinalBlock(buffer, 0, bytesRead);
                    sha256.TransformFinalBlock(buffer, 0, bytesRead);
                    sha512.TransformFinalBlock(buffer, 0, bytesRead);
                }

                if (fileSizeBytes > 0 && progress != null)
                {
                    var pct = (double)totalRead / fileSizeBytes * 100.0;
                    progress.Report(pct);
                }
            }

            // In case of 0-byte file
            if (fileSizeBytes == 0)
            {
                md5.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                sha1.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                sha256.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                sha512.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
            }

            sw.Stop();

            return new FileChecksumResult(
                FilePath: filePath,
                FileName: fileInfo.Name,
                FileSizeBytes: fileSizeBytes,
                Md5: Convert.ToHexString(md5.Hash ?? Array.Empty<byte>()).ToLowerInvariant(),
                Sha1: Convert.ToHexString(sha1.Hash ?? Array.Empty<byte>()).ToLowerInvariant(),
                Sha256: Convert.ToHexString(sha256.Hash ?? Array.Empty<byte>()).ToLowerInvariant(),
                Sha512: Convert.ToHexString(sha512.Hash ?? Array.Empty<byte>()).ToLowerInvariant(),
                CalculationTime: sw.Elapsed);
        }, cancellationToken);
    }

    public bool VerifyHash(string actualHash, string expectedHash)
    {
        if (string.IsNullOrWhiteSpace(actualHash) || string.IsNullOrWhiteSpace(expectedHash))
        {
            return false;
        }

        var normalizedActual = actualHash.Trim().Replace(":", "").Replace("-", "").Replace(" ", "");
        var normalizedExpected = expectedHash.Trim().Replace(":", "").Replace("-", "").Replace(" ", "");

        return string.Equals(normalizedActual, normalizedExpected, StringComparison.OrdinalIgnoreCase);
    }
}
