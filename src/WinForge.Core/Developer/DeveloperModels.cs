using WinForge.Common.Models;

namespace WinForge.Core.Developer;

public enum DevFormatMode
{
    JsonPrettify,
    JsonMinify,
    XmlPrettify,
    XmlMinify
}

public enum DevEncodingMode
{
    Base64Encode,
    Base64Decode,
    UrlEncode,
    UrlDecode,
    HexEncode,
    HexDecode
}

public enum HashType
{
    Md5,
    Sha1,
    Sha256,
    Sha512,
    XxHash64
}

public class JwtInspectionResult
{
    public bool IsValid { get; init; }
    public string HeaderJson { get; init; } = string.Empty;
    public string PayloadJson { get; init; } = string.Empty;
    public string Algorithm { get; init; } = string.Empty;
    public string? Subject { get; init; }
    public string? Issuer { get; init; }
    public string? Audience { get; init; }
    public DateTime? IssuedAt { get; init; }
    public DateTime? ExpiresAt { get; init; }
    public bool IsExpired => ExpiresAt.HasValue && ExpiresAt.Value < DateTime.UtcNow;
    public string ExpirationStatus
    {
        get
        {
            if (!ExpiresAt.HasValue) return "No Expiry (Permanent)";
            if (IsExpired) return $"Expired on {ExpiresAt.Value:yyyy-MM-dd HH:mm:ss UTC}";
            var remaining = ExpiresAt.Value - DateTime.UtcNow;
            return $"Expires in {remaining.Days}d {remaining.Hours}h {remaining.Minutes}m";
        }
    }
}

public class EnvVarItem
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public EnvironmentVariableTarget Target { get; init; }
    public bool IsPathEntry { get; init; }
    public bool IsBroken { get; init; }
    public string TargetDisplay => Target == EnvironmentVariableTarget.Machine ? "System (Machine)" : "User";
}
