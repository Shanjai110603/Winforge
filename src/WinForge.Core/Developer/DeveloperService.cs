using System.IO.Hashing;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;

namespace WinForge.Core.Developer;

public record HostsEntryItem
{
    public string IpAddress { get; init; } = string.Empty;
    public string Hostname { get; init; } = string.Empty;
    public bool IsCommented { get; init; }
    public string RawLine { get; init; } = string.Empty;
}

public interface IDeveloperService
{
    string FormatText(string input, DevFormatMode mode);
    string EncodeDecode(string input, DevEncodingMode mode);
    string ComputeHash(string input, HashType type);
    JwtInspectionResult InspectJwt(string token);
    IReadOnlyList<EnvVarItem> GetEnvironmentVariables();
    IReadOnlyList<EnvVarItem> GetPathEntries();
    IReadOnlyList<string> GenerateUuids(int count, bool uppercase, bool hyphens, bool braces);
    string ConvertEpochToDate(long epoch, bool isMilliseconds = false);
    long ConvertDateToEpoch(DateTime dateTime, bool inMilliseconds = false);
    string GeneratePassword(int length, bool uppercase, bool lowercase, bool numbers, bool symbols);
    IReadOnlyList<HostsEntryItem> ReadHostsFile();
}

public class DeveloperService : IDeveloperService
{
    public string FormatText(string input, DevFormatMode mode)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        try
        {
            switch (mode)
            {
                case DevFormatMode.JsonPrettify:
                {
                    using var doc = JsonDocument.Parse(input);
                    return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = true });
                }
                case DevFormatMode.JsonMinify:
                {
                    using var doc = JsonDocument.Parse(input);
                    return JsonSerializer.Serialize(doc.RootElement, new JsonSerializerOptions { WriteIndented = false });
                }
                case DevFormatMode.XmlPrettify:
                {
                    var xml = XDocument.Parse(input);
                    return xml.ToString(SaveOptions.None);
                }
                case DevFormatMode.XmlMinify:
                {
                    var xml = XDocument.Parse(input);
                    return xml.ToString(SaveOptions.DisableFormatting);
                }
                default:
                    return input;
            }
        }
        catch (Exception ex)
        {
            return $"[Format Error: {ex.Message}]";
        }
    }

    public string EncodeDecode(string input, DevEncodingMode mode)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;

        try
        {
            return mode switch
            {
                DevEncodingMode.Base64Encode => Convert.ToBase64String(Encoding.UTF8.GetBytes(input)),
                DevEncodingMode.Base64Decode => Encoding.UTF8.GetString(Convert.FromBase64String(input.Trim())),
                DevEncodingMode.UrlEncode => Uri.EscapeDataString(input),
                DevEncodingMode.UrlDecode => Uri.UnescapeDataString(input),
                DevEncodingMode.HexEncode => Convert.ToHexString(Encoding.UTF8.GetBytes(input)),
                DevEncodingMode.HexDecode => Encoding.UTF8.GetString(Convert.FromHexString(input.Trim().Replace(" ", "").Replace("-", ""))),
                _ => input
            };
        }
        catch (Exception ex)
        {
            return $"[Encoding Error: {ex.Message}]";
        }
    }

    public string ComputeHash(string input, HashType type)
    {
        var bytes = Encoding.UTF8.GetBytes(input ?? string.Empty);

        return type switch
        {
            HashType.Md5 => Convert.ToHexString(MD5.HashData(bytes)).ToLowerInvariant(),
            HashType.Sha1 => Convert.ToHexString(SHA1.HashData(bytes)).ToLowerInvariant(),
            HashType.Sha256 => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant(),
            HashType.Sha512 => Convert.ToHexString(SHA512.HashData(bytes)).ToLowerInvariant(),
            HashType.XxHash64 => Convert.ToHexString(XxHash64.Hash(bytes)).ToLowerInvariant(),
            _ => string.Empty
        };
    }

    public JwtInspectionResult InspectJwt(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new JwtInspectionResult { IsValid = false };
        }

        var parts = token.Trim().Split('.');
        if (parts.Length < 2)
        {
            return new JwtInspectionResult { IsValid = false };
        }

        try
        {
            var headerJson = DecodeBase64Url(parts[0]);
            var payloadJson = DecodeBase64Url(parts[1]);

            // Format pretty
            var prettyHeader = FormatText(headerJson, DevFormatMode.JsonPrettify);
            var prettyPayload = FormatText(payloadJson, DevFormatMode.JsonPrettify);

            string algorithm = "Unknown";
            using (var headerDoc = JsonDocument.Parse(headerJson))
            {
                if (headerDoc.RootElement.TryGetProperty("alg", out var algElem))
                {
                    algorithm = algElem.GetString() ?? "Unknown";
                }
            }

            string? sub = null;
            string? iss = null;
            string? aud = null;
            DateTime? exp = null;
            DateTime? iat = null;

            using (var payloadDoc = JsonDocument.Parse(payloadJson))
            {
                if (payloadDoc.RootElement.TryGetProperty("sub", out var subElem)) sub = ReadClaim(subElem);
                if (payloadDoc.RootElement.TryGetProperty("iss", out var issElem)) iss = ReadClaim(issElem);
                if (payloadDoc.RootElement.TryGetProperty("aud", out var audElem)) aud = ReadClaim(audElem);

                if (payloadDoc.RootElement.TryGetProperty("exp", out var expElem) && expElem.TryGetInt64(out var expEpoch))
                {
                    exp = DateTimeOffset.FromUnixTimeSeconds(expEpoch).UtcDateTime;
                }
                if (payloadDoc.RootElement.TryGetProperty("iat", out var iatElem) && iatElem.TryGetInt64(out var iatEpoch))
                {
                    iat = DateTimeOffset.FromUnixTimeSeconds(iatEpoch).UtcDateTime;
                }
            }

            return new JwtInspectionResult
            {
                IsValid = true,
                HeaderJson = prettyHeader,
                PayloadJson = prettyPayload,
                Algorithm = algorithm,
                Subject = sub,
                Issuer = iss,
                Audience = aud,
                ExpiresAt = exp,
                IssuedAt = iat
            };
        }
        catch
        {
            return new JwtInspectionResult { IsValid = false };
        }
    }

    // The audience may be a list, which is valid.
    private static string? ReadClaim(JsonElement value) => value.ValueKind == JsonValueKind.Array
        ? string.Join(", ", value.EnumerateArray().Select(v => v.ToString()))
        : value.ToString();

    private static string DecodeBase64Url(string base64Url)
    {
        var padded = base64Url.Replace('-', '+').Replace('_', '/');
        switch (padded.Length % 4)
        {
            case 2: padded += "=="; break;
            case 3: padded += "="; break;
        }
        var bytes = Convert.FromBase64String(padded);
        return Encoding.UTF8.GetString(bytes);
    }

    public IReadOnlyList<EnvVarItem> GetEnvironmentVariables()
    {
        var result = new List<EnvVarItem>();

        // System
        var machineVars = Environment.GetEnvironmentVariables(EnvironmentVariableTarget.Machine);
        foreach (var key in machineVars.Keys)
        {
            var k = key.ToString() ?? "";
            var v = machineVars[key]?.ToString() ?? "";
            result.Add(new EnvVarItem
            {
                Name = k,
                Value = v,
                Target = EnvironmentVariableTarget.Machine,
                IsPathEntry = k.Equals("PATH", StringComparison.OrdinalIgnoreCase)
            });
        }

        // User
        var userVars = Environment.GetEnvironmentVariables(EnvironmentVariableTarget.User);
        foreach (var key in userVars.Keys)
        {
            var k = key.ToString() ?? "";
            var v = userVars[key]?.ToString() ?? "";
            result.Add(new EnvVarItem
            {
                Name = k,
                Value = v,
                Target = EnvironmentVariableTarget.User,
                IsPathEntry = k.Equals("PATH", StringComparison.OrdinalIgnoreCase)
            });
        }

        return result.OrderBy(x => x.Target).ThenBy(x => x.Name).ToList();
    }

    public IReadOnlyList<EnvVarItem> GetPathEntries()
    {
        var result = new List<EnvVarItem>();

        var rawSystemPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.Machine) ?? "";
        foreach (var entry in rawSystemPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(new EnvVarItem
            {
                Name = "System PATH",
                Value = entry,
                Target = EnvironmentVariableTarget.Machine,
                IsPathEntry = true,
                IsBroken = !Directory.Exists(entry)
            });
        }

        var rawUserPath = Environment.GetEnvironmentVariable("PATH", EnvironmentVariableTarget.User) ?? "";
        foreach (var entry in rawUserPath.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            result.Add(new EnvVarItem
            {
                Name = "User PATH",
                Value = entry,
                Target = EnvironmentVariableTarget.User,
                IsPathEntry = true,
                IsBroken = !Directory.Exists(entry)
            });
        }

        return result;
    }

    public IReadOnlyList<string> GenerateUuids(int count, bool uppercase, bool hyphens, bool braces)
    {
        var list = new List<string>();
        for (int i = 0; i < Math.Clamp(count, 1, 100); i++)
        {
            var guid = Guid.NewGuid();
            string str = hyphens ? guid.ToString("D") : guid.ToString("N");
            if (uppercase) str = str.ToUpperInvariant();
            if (braces) str = $"{{{str}}}";
            list.Add(str);
        }
        return list;
    }

    public string ConvertEpochToDate(long epoch, bool isMilliseconds = false)
    {
        try
        {
            var dt = isMilliseconds
                ? DateTimeOffset.FromUnixTimeMilliseconds(epoch)
                : DateTimeOffset.FromUnixTimeSeconds(epoch);
            return $"{dt.ToLocalTime():yyyy-MM-dd HH:mm:ss} (Local) | {dt.UtcDateTime:yyyy-MM-dd HH:mm:ss} (UTC)";
        }
        catch (Exception ex)
        {
            return $"Invalid epoch: {ex.Message}";
        }
    }

    public long ConvertDateToEpoch(DateTime dateTime, bool inMilliseconds = false)
    {
        var dto = new DateTimeOffset(dateTime);
        return inMilliseconds ? dto.ToUnixTimeMilliseconds() : dto.ToUnixTimeSeconds();
    }

    public string GeneratePassword(int length, bool uppercase, bool lowercase, bool numbers, bool symbols)
    {
        const string lower = "abcdefghijklmnopqrstuvwxyz";
        const string upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
        const string digits = "0123456789";
        const string special = "!@#$%^&*()-_=+[]{}|;:,.<>?";

        var sets = new List<string>();
        if (lowercase) sets.Add(lower);
        if (uppercase) sets.Add(upper);
        if (numbers) sets.Add(digits);
        if (symbols) sets.Add(special);
        if (sets.Count == 0) sets.AddRange(new[] { lower, digits });

        // One of each chosen kind, the rest from all of them, in random order
        var characters = sets.Select(s => s[RandomNumberGenerator.GetInt32(s.Length)])
            .Concat(RandomNumberGenerator.GetItems<char>(string.Concat(sets), Math.Clamp(length, 6, 128) - sets.Count))
            .ToArray();
        RandomNumberGenerator.Shuffle(characters.AsSpan());
        return new string(characters);
    }

    public IReadOnlyList<HostsEntryItem> ReadHostsFile()
    {
        var result = new List<HostsEntryItem>();
        var hostsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "drivers", "etc", "hosts");
        if (!File.Exists(hostsPath)) return result;

        try
        {
            foreach (var line in File.ReadAllLines(hostsPath))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrWhiteSpace(trimmed)) continue;

                bool isComment = trimmed.StartsWith("#");
                var effective = isComment ? trimmed.TrimStart('#').Trim() : trimmed;
                var parts = effective.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);

                if (parts.Length >= 2 && System.Net.IPAddress.TryParse(parts[0], out _)) // Otherwise it is plain text
                {
                    result.Add(new HostsEntryItem
                    {
                        IpAddress = parts[0],
                        Hostname = parts[1],
                        IsCommented = isComment,
                        RawLine = trimmed
                    });
                }
            }
        }
        catch { }

        return result;
    }
}
