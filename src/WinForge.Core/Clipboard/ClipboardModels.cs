using WinForge.Common.Models;

namespace WinForge.Core.Clipboard;

public enum SensitiveDataType
{
    None,
    CreditCard,
    ApiKey,
    TokenOrSecret
}

public enum TextTransformType
{
    Trim,
    LowerCase,
    UpperCase,
    TitleCase,
    JsonStringify,
    JsonUnescape,
    UrlEncode,
    UrlDecode,
    Base64Encode,
    Base64Decode,
    StripMarkdown
}

public class ClipboardItem
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Text { get; set; } = string.Empty;
    public string MaskedText { get; set; } = string.Empty;
    public string Format { get; init; } = "Text";
    public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    public bool IsSensitive { get; set; }
    public SensitiveDataType SensitiveType { get; set; } = SensitiveDataType.None;
    public bool IsPinned { get; set; }
    public bool IsMasked { get; set; }

    public string DisplayText => (IsSensitive && IsMasked) ? MaskedText : Text;
    public string FormattedTime => Timestamp.ToLocalTime().ToString("HH:mm:ss");
    public int CharacterCount => Text.Length;
}
