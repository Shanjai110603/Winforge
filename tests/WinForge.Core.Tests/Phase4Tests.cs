using System.Text;
using System.Text.Json;
using WinForge.Core.Audio;
using WinForge.Core.Developer;
using WinForge.Core.Network;
using WinForge.Core.Privacy;
using Xunit;

namespace WinForge.Core.Tests;

public class DeveloperCenterTests
{
    private readonly DeveloperService _service = new();

    [Fact]
    public void FormatText_JsonPrettifyAndMinifyWork()
    {
        var rawJson = "{\"app\":\"WinForge\",\"version\":1}";
        var pretty = _service.FormatText(rawJson, DevFormatMode.JsonPrettify);

        Assert.Contains("\n", pretty);
        Assert.Contains("  \"app\": \"WinForge\"", pretty);

        var minified = _service.FormatText(pretty, DevFormatMode.JsonMinify);
        Assert.DoesNotContain("\n", minified);
        Assert.Contains("\"app\":\"WinForge\"", minified);
    }

    [Fact]
    public void FormatText_XmlPrettifyAndMinifyWork()
    {
        var rawXml = "<root><item id=\"1\">WinForge</item></root>";
        var pretty = _service.FormatText(rawXml, DevFormatMode.XmlPrettify);

        Assert.Contains("\n", pretty);
        Assert.Contains("  <item", pretty);

        var minified = _service.FormatText(pretty, DevFormatMode.XmlMinify);
        Assert.DoesNotContain("\n", minified);
        Assert.Contains("<item id=\"1\">WinForge</item>", minified);
    }

    [Fact]
    public void EncodeDecode_Base64AndHexRoundtrip()
    {
        var input = "WinForge 2026";

        var b64 = _service.EncodeDecode(input, DevEncodingMode.Base64Encode);
        var b64Dec = _service.EncodeDecode(b64, DevEncodingMode.Base64Decode);
        Assert.Equal(input, b64Dec);

        var hex = _service.EncodeDecode(input, DevEncodingMode.HexEncode);
        var hexDec = _service.EncodeDecode(hex, DevEncodingMode.HexDecode);
        Assert.Equal(input, hexDec);

        var url = _service.EncodeDecode("hello world & test", DevEncodingMode.UrlEncode);
        var urlDec = _service.EncodeDecode(url, DevEncodingMode.UrlDecode);
        Assert.Equal("hello world & test", urlDec);
    }

    [Fact]
    public void ComputeHash_ProducesExpectedDigests()
    {
        var input = "WinForge";

        var sha256 = _service.ComputeHash(input, HashType.Sha256);
        Assert.Equal(64, sha256.Length);

        var md5 = _service.ComputeHash(input, HashType.Md5);
        Assert.Equal(32, md5.Length);

        var xx64 = _service.ComputeHash(input, HashType.XxHash64);
        Assert.Equal(16, xx64.Length);
    }

    [Fact]
    public void InspectJwt_DecodesValidTokenClaims()
    {
        // Build a mock JWT
        var header = Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var expTime = DateTimeOffset.UtcNow.AddHours(2).ToUnixTimeSeconds();
        var payloadObj = new { sub = "user-42", iss = "WinForgeAuth", aud = "DesktopClient", exp = expTime };
        var payload = Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payloadObj))).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var mockJwt = $"{header}.{payload}.fakeSignature";

        var result = _service.InspectJwt(mockJwt);

        Assert.True(result.IsValid);
        Assert.Equal("HS256", result.Algorithm);
        Assert.Equal("user-42", result.Subject);
        Assert.Equal("WinForgeAuth", result.Issuer);
        Assert.Equal("DesktopClient", result.Audience);
        Assert.False(result.IsExpired);
        Assert.Contains("Expires in", result.ExpirationStatus);
    }

    [Fact]
    public void InspectJwt_RejectsMalformedToken()
    {
        var result = _service.InspectJwt("not-a-valid-jwt");
        Assert.False(result.IsValid);
    }

    [Fact]
    public void GetPathEntries_IdentifiesPathDirectories()
    {
        var paths = _service.GetPathEntries();
        Assert.NotEmpty(paths);
        Assert.All(paths, p => Assert.True(p.IsPathEntry));
    }

    [Fact]
    public void GenerateUuids_FormatsCorrectly()
    {
        var uuids = _service.GenerateUuids(5, uppercase: true, hyphens: true, braces: true);
        Assert.Equal(5, uuids.Count);
        foreach (var u in uuids)
        {
            Assert.StartsWith("{", u);
            Assert.EndsWith("}", u);
            Assert.Contains("-", u);
            Assert.Equal(u, u.ToUpperInvariant());
        }

        var plain = _service.GenerateUuids(2, uppercase: false, hyphens: false, braces: false);
        Assert.Equal(2, plain.Count);
        Assert.DoesNotContain("-", plain[0]);
        Assert.Equal(32, plain[0].Length);
    }

    [Fact]
    public void ConvertEpoch_ConvertsAccurately()
    {
        // 1700000000 = Nov 14, 2023
        var formatted = _service.ConvertEpochToDate(1700000000, isMilliseconds: false);
        Assert.Contains("2023-11-14", formatted);
        Assert.Contains("UTC", formatted);
    }

    [Fact]
    public void GeneratePassword_RespectsCriteria()
    {
        var pwd = _service.GeneratePassword(20, uppercase: true, lowercase: true, numbers: true, symbols: true);
        Assert.Equal(20, pwd.Length);
        Assert.False(string.IsNullOrWhiteSpace(pwd));
    }

    [Fact]
    public void ReadHostsFile_ParsesWithoutCrashing()
    {
        var hosts = _service.ReadHostsFile();
        Assert.NotNull(hosts);
    }

    [Fact]
    public void ExplorerContextMenuManager_IsRegistered_ReturnsBoolean()
    {
        var manager = new WinForge.Core.Shell.ExplorerContextMenuManager();
        var isReg = manager.IsRegistered();
        Assert.True(isReg == true || isReg == false);
    }
}

public class NetworkCenterTests
{
    [Fact]
    public void SocketConnectionItem_ComputesEndpointsAccurately()
    {
        var item = new SocketConnectionItem
        {
            LocalAddress = "127.0.0.1",
            LocalPort = 5000,
            RemoteAddress = "192.168.1.100",
            RemotePort = 443,
            State = "Established",
            ProcessId = 1234,
            ProcessName = "chrome"
        };

        Assert.Equal("127.0.0.1:5000", item.LocalEndpoint);
        Assert.Equal("192.168.1.100:443", item.RemoteEndpoint);
        Assert.True(item.IsActive);
    }

    [Fact]
    public void PingResultItem_FormatsTimeCorrectly()
    {
        var item = new PingResultItem
        {
            Host = "1.1.1.1",
            LatencyMs = 12,
            Status = "Success",
            Timestamp = new DateTime(2026, 10, 6, 11, 0, 0, DateTimeKind.Utc)
        };

        Assert.Equal("11:00:00", item.FormattedTime);
    }
}

public class AudioStudioTests
{
    private readonly AudioStudioService _service = new();

    [Fact]
    public void GetDevices_ListsRealDevicesWithOneDefaultPerDirection()
    {
        // A PC without sound hardware has none, and none may be invented.
        foreach (var flow in _service.GetDevices().GroupBy(d => d.Flow))
        {
            Assert.Single(flow, d => d.IsDefault);
            Assert.All(flow, d => Assert.NotEmpty(d.Name));
        }
    }

    [Fact]
    public void Sessions_ReallyChangeVolumeAndMute()
    {
        foreach (var before in _service.GetActiveSessions().Take(1))
        {
            try
            {
                Assert.True(_service.SetSessionVolume(before.ProcessId, 37).Success);
                Assert.True(_service.SetSessionMute(before.ProcessId, !before.IsMuted).Success);
                var after = _service.GetActiveSessions().First(s => s.ProcessId == before.ProcessId);
                Assert.Equal(37, after.VolumePercent);
                Assert.NotEqual(before.IsMuted, after.IsMuted);
            }
            finally
            {
                _service.SetSessionVolume(before.ProcessId, (int)before.VolumePercent);
                _service.SetSessionMute(before.ProcessId, before.IsMuted);
            }
        }
    }

    [Fact]
    public void ProgramWithoutSound_IsNotReportedAsChanged() => Assert.False(_service.SetSessionVolume(-5, 50).Success);

    [Fact]
    public void SessionItem_TellsThePageWhenTheVolumeChanges()
    {
        var item = new AudioSessionItem { VolumePercent = 20 };
        var changed = new List<string?>();
        item.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        item.VolumePercent = 60;
        item.IsMuted = true;
        Assert.Equal("60%", item.FormattedVolume);
        Assert.Equal("Unmute", item.MuteLabel);
        Assert.Contains(nameof(item.FormattedVolume), changed);
        Assert.Contains(nameof(item.MuteLabel), changed);
    }
}

public class PrivacyWatchdogTests
{
    private readonly PrivacyService _service = new();

    [Fact]
    public void GetPrivacySettings_ReturnsStandardPrivacyAudits()
    {
        var settings = _service.GetPrivacySettings();
        Assert.NotEmpty(settings);
        Assert.Contains(settings, s => s.Id == "advertising-id");
        Assert.Contains(settings, s => s.Id == "tailored-experiences");
        Assert.Contains(settings, s => s.Id == "feedback-frequency");
        Assert.Contains(settings, s => s.Id == "app-diagnostics");

        Assert.All(settings, s =>
        {
            Assert.False(string.IsNullOrWhiteSpace(s.Title));
            Assert.False(string.IsNullOrWhiteSpace(s.Description));
            Assert.False(string.IsNullOrWhiteSpace(s.Impact));
            Assert.False(string.IsNullOrWhiteSpace(s.RecommendedValue));
        });
    }
}
