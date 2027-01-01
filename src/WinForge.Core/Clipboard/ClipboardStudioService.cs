using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using WinForge.Common.Models;

namespace WinForge.Core.Clipboard;

public interface IClipboardStudioService
{
    IReadOnlyList<ClipboardItem> GetHistory();

    /// <summary>Raised on any thread when the history changes.</summary>
    event Action? HistoryChanged;

    Task<ClipboardItem> AddItemAsync(string text, string format = "Text");
    Task<string> TransformTextAsync(string text, TextTransformType transform);
    Task ClearHistoryAsync();
    Task SetPinnedAsync(string id, bool isPinned);
    Task DeleteItemAsync(string id);
    (bool isSensitive, SensitiveDataType type, string masked) AnalyzeSensitivity(string text);
}

/// <summary>The history is only kept in memory. It is gone when WinForge closes.</summary>
public class ClipboardStudioService : IClipboardStudioService
{
    private const int MaxItems = 200;

    private readonly object _lock = new();
    private readonly List<ClipboardItem> _history = new();
    private static readonly Regex CreditCardRegex = new(@"\b(?:\d[ -]*?){13,19}\b", RegexOptions.Compiled);
    private static readonly Regex AwsKeyRegex = new(@"\bAKIA[0-9A-Z]{16}\b", RegexOptions.Compiled);
    private static readonly Regex OpenAiKeyRegex = new(@"\bsk-[a-zA-Z0-9_\-]{20,}\b", RegexOptions.Compiled);
    private static readonly Regex GitHubTokenRegex = new(@"\bgh[pousr]_[0-9a-zA-Z]{36}\b", RegexOptions.Compiled);

    public event Action? HistoryChanged;

    public IReadOnlyList<ClipboardItem> GetHistory()
    {
        lock (_lock) return _history.OrderByDescending(h => h.IsPinned).ThenByDescending(h => h.Timestamp).ToList();
    }

    public Task<ClipboardItem> AddItemAsync(string text, string format = "Text")
    {
        if (string.IsNullOrWhiteSpace(text)) return Task.FromResult(new ClipboardItem());

        // Copying the same text again moves it to the top instead of listing it twice.
        ClipboardItem? known;
        lock (_lock)
        {
            known = _history.FirstOrDefault(h => h.Text == text);
            if (known != null) known.Timestamp = DateTime.UtcNow;
        }
        if (known != null)
        {
            HistoryChanged?.Invoke();
            return Task.FromResult(known);
        }

        var (isSensitive, type, masked) = AnalyzeSensitivity(text);

        var item = new ClipboardItem
        {
            Text = text,
            MaskedText = masked,
            Format = format,
            IsSensitive = isSensitive,
            SensitiveType = type,
            IsMasked = isSensitive,
            Timestamp = DateTime.UtcNow
        };

        lock (_lock)
        {
            _history.Add(item);
            if (_history.Count > MaxItems && _history.Where(h => !h.IsPinned).MinBy(h => h.Timestamp) is { } oldest) _history.Remove(oldest);
        }

        HistoryChanged?.Invoke();
        return Task.FromResult(item);
    }

    public (bool isSensitive, SensitiveDataType type, string masked) AnalyzeSensitivity(string text)
    {
        // 1. Check API keys
        if (OpenAiKeyRegex.IsMatch(text))
        {
            return (true, SensitiveDataType.ApiKey, OpenAiKeyRegex.Replace(text, m => m.Value.Substring(0, 5) + "••••••••••••••••"));
        }
        if (AwsKeyRegex.IsMatch(text))
        {
            return (true, SensitiveDataType.ApiKey, AwsKeyRegex.Replace(text, m => m.Value.Substring(0, 4) + "••••••••••••"));
        }
        if (GitHubTokenRegex.IsMatch(text))
        {
            return (true, SensitiveDataType.ApiKey, GitHubTokenRegex.Replace(text, m => m.Value.Substring(0, 4) + "••••••••••••••••"));
        }

        // 2. Check Credit Cards with Luhn check
        var cardMatch = CreditCardRegex.Match(text);
        if (cardMatch.Success)
        {
            var digitsOnly = Regex.Replace(cardMatch.Value, @"\D", "");
            if (digitsOnly.Length >= 13 && digitsOnly.Length <= 19 && IsLuhnValid(digitsOnly))
            {
                var maskedCard = $"{digitsOnly.Substring(0, 4)} •••• •••• {digitsOnly.Substring(digitsOnly.Length - 4)}";
                return (true, SensitiveDataType.CreditCard, text.Replace(cardMatch.Value, maskedCard));
            }
        }

        return (false, SensitiveDataType.None, text);
    }

    public Task<string> TransformTextAsync(string text, TextTransformType transform)
    {
        var result = transform switch
        {
            TextTransformType.Trim => text.Trim(),
            TextTransformType.LowerCase => text.ToLowerInvariant(),
            TextTransformType.UpperCase => text.ToUpperInvariant(),
            TextTransformType.TitleCase => System.Globalization.CultureInfo.CurrentCulture.TextInfo.ToTitleCase(text.ToLowerInvariant()),
            TextTransformType.JsonStringify => JsonSerializer.Serialize(text),
            TextTransformType.JsonUnescape => TryJsonUnescape(text),
            TextTransformType.UrlEncode => Uri.EscapeDataString(text),
            TextTransformType.UrlDecode => Uri.UnescapeDataString(text),
            TextTransformType.Base64Encode => Convert.ToBase64String(Encoding.UTF8.GetBytes(text)),
            TextTransformType.Base64Decode => TryBase64Decode(text),
            TextTransformType.StripMarkdown => Regex.Replace(text, @"[*_~`#\[\]\(\)]", string.Empty),
            _ => text
        };

        return Task.FromResult(result);
    }

    public Task ClearHistoryAsync() => Change(() => _history.RemoveAll(h => !h.IsPinned));

    public Task SetPinnedAsync(string id, bool isPinned) => Change(() =>
    {
        if (_history.FirstOrDefault(h => h.Id == id) is { } item) item.IsPinned = isPinned;
    });

    public Task DeleteItemAsync(string id) => Change(() => _history.RemoveAll(h => h.Id == id));

    private Task Change(Action change)
    {
        lock (_lock) change();
        HistoryChanged?.Invoke();
        return Task.CompletedTask;
    }

    private static bool IsLuhnValid(string digits)
    {
        int sum = 0;
        bool alternate = false;
        for (int i = digits.Length - 1; i >= 0; i--)
        {
            int n = digits[i] - '0';
            if (alternate)
            {
                n *= 2;
                if (n > 9) n -= 9;
            }
            sum += n;
            alternate = !alternate;
        }
        return (sum % 10 == 0);
    }

    private static string TryJsonUnescape(string input)
    {
        try
        {
            return JsonSerializer.Deserialize<string>(input) ?? input;
        }
        catch
        {
            return input;
        }
    }

    private static string TryBase64Decode(string input)
    {
        try
        {
            var bytes = Convert.FromBase64String(input.Trim());
            return Encoding.UTF8.GetString(bytes);
        }
        catch
        {
            return input;
        }
    }
}
