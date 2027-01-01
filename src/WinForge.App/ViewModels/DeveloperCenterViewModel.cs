using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Windows.ApplicationModel.DataTransfer;
using WinForge.Core.Developer;

namespace WinForge.App.ViewModels;

public partial class DeveloperCenterViewModel : ObservableObject
{
    private readonly IDeveloperService _devService;

    public DeveloperCenterViewModel(IDeveloperService devService)
    {
        _devService = devService;
        RefreshEnvironmentVariables();
    }

    [ObservableProperty]
    private string _inputText = "{\n  \"name\": \"WinForge\",\n  \"features\": [\"Local-First\", \"Zero-Telemetry\", \"High-Performance\"],\n  \"version\": 1.0\n}";

    [ObservableProperty]
    private string _outputText = string.Empty;

    [ObservableProperty]
    private string _jwtInput = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasJwtResult))]
    private JwtInspectionResult? _jwtResult;

    public bool HasJwtResult => JwtResult != null && JwtResult.IsValid;

    [ObservableProperty]
    private string _statusMessage = "Ready to format, encode, inspect, and diagnose.";

    [ObservableProperty]
    private ObservableCollection<EnvVarItem> _envVars = new();

    [ObservableProperty]
    private ObservableCollection<EnvVarItem> _pathEntries = new();

    [ObservableProperty]
    private int _brokenPathCount;

    // The service puts an error in the output
    private string Describe(string success) =>
        OutputText.StartsWith("[Format Error", StringComparison.Ordinal) || OutputText.StartsWith("[Encoding Error", StringComparison.Ordinal)
            ? "The input could not be read. The output says why."
            : success;

    [RelayCommand]
    public void FormatJson()
    {
        OutputText = _devService.FormatText(InputText, DevFormatMode.JsonPrettify);
        StatusMessage = Describe("JSON formatted with 2-space indentation.");
    }

    [RelayCommand]
    public void MinifyJson()
    {
        OutputText = _devService.FormatText(InputText, DevFormatMode.JsonMinify);
        StatusMessage = Describe("JSON minified to single line.");
    }

    [RelayCommand]
    public void FormatXml()
    {
        OutputText = _devService.FormatText(InputText, DevFormatMode.XmlPrettify);
        StatusMessage = Describe("XML formatted with standard indentation.");
    }

    [RelayCommand]
    public void MinifyXml()
    {
        OutputText = _devService.FormatText(InputText, DevFormatMode.XmlMinify);
        StatusMessage = Describe("XML minified.");
    }

    [RelayCommand]
    public void Base64Encode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.Base64Encode);
        StatusMessage = Describe("Encoded UTF-8 string to Base64.");
    }

    [RelayCommand]
    public void Base64Decode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.Base64Decode);
        StatusMessage = Describe("Decoded Base64 string.");
    }

    [RelayCommand]
    public void UrlEncode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.UrlEncode);
        StatusMessage = Describe("URL percent-encoded.");
    }

    [RelayCommand]
    public void UrlDecode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.UrlDecode);
        StatusMessage = Describe("URL percent-decoded.");
    }

    [RelayCommand]
    public void HexEncode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.HexEncode);
        StatusMessage = Describe("Converted bytes to Hex string.");
    }

    [RelayCommand]
    public void HexDecode()
    {
        OutputText = _devService.EncodeDecode(InputText, DevEncodingMode.HexDecode);
        StatusMessage = Describe("Decoded Hex string to text.");
    }

    [RelayCommand]
    public async Task ComputeHashAsync(string algorithm)
    {
        if (Enum.TryParse<HashType>(algorithm, true, out var hashType))
        {
            if (!string.IsNullOrWhiteSpace(InputText) && System.IO.File.Exists(InputText))
            {
                StatusMessage = $"Computing {algorithm.ToUpperInvariant()} checksum for file...";
                try
                {
                    var filePath = InputText;
                    var hashHex = await Task.Run(() =>
                    {
                        using var stream = System.IO.File.OpenRead(filePath);
                        byte[] hash = hashType switch
                        {
                            HashType.Md5 => System.Security.Cryptography.MD5.HashData(stream),
                            HashType.Sha1 => System.Security.Cryptography.SHA1.HashData(stream),
                            HashType.Sha256 => System.Security.Cryptography.SHA256.HashData(stream),
                            HashType.Sha512 => System.Security.Cryptography.SHA512.HashData(stream),
                            _ => HashWithXxHash(stream)
                        };
                        return Convert.ToHexString(hash).ToLowerInvariant();
                    });
                    OutputText = hashHex;
                    StatusMessage = $"Calculated {algorithm.ToUpperInvariant()} checksum for '{System.IO.Path.GetFileName(filePath)}'.";
                    return;
                }
                catch (Exception ex)
                {
                    StatusMessage = $"Failed to read file: {ex.Message}";
                    return;
                }
            }

            OutputText = _devService.ComputeHash(InputText, hashType);
            StatusMessage = $"Calculated {algorithm.ToUpperInvariant()} hash digest.";
        }
    }

    private static byte[] HashWithXxHash(System.IO.Stream stream)
    {
        var hash = new System.IO.Hashing.XxHash64();
        hash.Append(stream);
        return hash.GetCurrentHash();
    }

    public void ComputeHash(string algorithm) => _ = ComputeHashAsync(algorithm);

    [RelayCommand]
    public void InspectJwt()
    {
        JwtResult = _devService.InspectJwt(JwtInput);
        StatusMessage = JwtResult.IsValid ? "JWT decoded successfully." : "Invalid JWT format.";
    }

    [RelayCommand]
    public void RefreshEnvironmentVariables()
    {
        EnvVars.Clear();
        foreach (var item in _devService.GetEnvironmentVariables())
        {
            EnvVars.Add(item);
        }

        PathEntries.Clear();
        int broken = 0;
        foreach (var p in _devService.GetPathEntries())
        {
            PathEntries.Add(p);
            if (p.IsBroken) broken++;
        }
        BrokenPathCount = broken;
        StatusMessage = $"Loaded {EnvVars.Count} environment variables ({broken} broken PATH directories detected).";
    }

    [RelayCommand]
    public void CopyOutput()
    {
        if (string.IsNullOrEmpty(OutputText)) return;
        var data = new DataPackage();
        data.SetText(OutputText);
        Clipboard.SetContent(data);
        StatusMessage = "Output copied to Windows clipboard.";
    }

    #region UUID Generator State & Commands

    [ObservableProperty]
    private string _generatedUuids = string.Empty;

    [ObservableProperty]
    private int _uuidCount = 1;

    [ObservableProperty]
    private bool _uuidUppercase = false;

    [ObservableProperty]
    private bool _uuidHyphens = true;

    [ObservableProperty]
    private bool _uuidBraces = false;

    [RelayCommand]
    public void GenerateUuids()
    {
        var list = _devService.GenerateUuids(UuidCount, UuidUppercase, UuidHyphens, UuidBraces);
        GeneratedUuids = string.Join(Environment.NewLine, list);
        StatusMessage = $"Generated {list.Count} UUID(s).";
    }

    [RelayCommand]
    public void CopyUuids()
    {
        if (string.IsNullOrEmpty(GeneratedUuids)) return;
        var data = new DataPackage();
        data.SetText(GeneratedUuids);
        Clipboard.SetContent(data);
        StatusMessage = "UUIDs copied to clipboard.";
    }

    #endregion

    #region Timestamp & Epoch Converter

    [ObservableProperty]
    private string _epochInput = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();

    [ObservableProperty]
    private string _epochOutput = string.Empty;

    [RelayCommand]
    public void ConvertEpoch()
    {
        if (long.TryParse(EpochInput.Trim(), out var epoch))
        {
            bool isMs = EpochInput.Trim().Length > 11;
            EpochOutput = _devService.ConvertEpochToDate(epoch, isMs);
            StatusMessage = "Epoch converted successfully.";
        }
        else
        {
            EpochOutput = "Invalid numeric epoch value.";
        }
    }

    [RelayCommand]
    public void SetCurrentEpoch()
    {
        EpochInput = DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString();
        ConvertEpoch();
    }

    #endregion

    #region Cryptographic Password & Secret Generator

    [ObservableProperty]
    private int _passwordLength = 24;

    [ObservableProperty]
    private bool _passwordIncludeUpper = true;

    [ObservableProperty]
    private bool _passwordIncludeLower = true;

    [ObservableProperty]
    private bool _passwordIncludeNumbers = true;

    [ObservableProperty]
    private bool _passwordIncludeSymbols = true;

    [ObservableProperty]
    private string _generatedPassword = string.Empty;

    [RelayCommand]
    public void GeneratePassword()
    {
        GeneratedPassword = _devService.GeneratePassword(
            PasswordLength,
            PasswordIncludeUpper,
            PasswordIncludeLower,
            PasswordIncludeNumbers,
            PasswordIncludeSymbols);
        StatusMessage = $"Generated {PasswordLength}-character cryptographic secret.";
    }

    [RelayCommand]
    public void CopyPassword()
    {
        if (string.IsNullOrEmpty(GeneratedPassword)) return;
        var data = new DataPackage();
        data.SetText(GeneratedPassword);
        Clipboard.SetContent(data);
        StatusMessage = "Secret copied to clipboard.";
    }

    #endregion

    #region Hosts File Inspector

    [ObservableProperty]
    private ObservableCollection<HostsEntryItem> _hostsEntries = new();

    [RelayCommand]
    public void RefreshHostsFile()
    {
        HostsEntries.Clear();
        foreach (var entry in _devService.ReadHostsFile())
        {
            HostsEntries.Add(entry);
        }
        StatusMessage = $"Loaded {HostsEntries.Count} hosts file mapping(s) from Windows system driver.";
    }

    #endregion
}
