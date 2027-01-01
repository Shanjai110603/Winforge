using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Network;

namespace WinForge.App.ViewModels;

public partial class NetworkCenterViewModel : ObservableObject
{
    private readonly INetworkService _networkService;
    private readonly List<SocketConnectionItem> _allConnections = new();

    public NetworkCenterViewModel(INetworkService networkService)
    {
        _networkService = networkService;
        _ = LoadInitialDataAsync();
    }

    [ObservableProperty]
    private ObservableCollection<SocketConnectionItem> _filteredConnections = new();

    [ObservableProperty]
    private ObservableCollection<NetworkAdapterDetails> _adapters = new();

    [ObservableProperty]
    private ObservableCollection<AppConnectionsItem> _appConnections = new();

    [ObservableProperty]
    private ObservableCollection<SavedWifiProfile> _wifiProfiles = new();

    [ObservableProperty]
    private ObservableCollection<PortScanResultItem> _portScanResults = new();

    [ObservableProperty]
    private NetworkDoctorResult? _doctorResult;

    [ObservableProperty]
    private bool _isDoctorRunning;

    [ObservableProperty]
    private string _searchQuery = string.Empty;

    [ObservableProperty]
    private string _pingTarget = "1.1.1.1";

    [ObservableProperty]
    private PingResultItem? _latestPing;

    [ObservableProperty]
    private string _dnsTarget = "github.com";

    [ObservableProperty]
    private DnsLookupResultItem? _latestDns;

    [ObservableProperty]
    private string _statusMessage = "Ready.";

    [ObservableProperty]
    private bool _isScanning;

    partial void OnSearchQueryChanged(string value) => ApplyFilter();

    public async Task LoadInitialDataAsync()
    {
        await RefreshConnectionsAsync();
        await RefreshAdaptersAsync();
        await RefreshAppConnectionsAsync();
        await RefreshWifiProfilesAsync();
    }

    [RelayCommand]
    public async Task RefreshAdaptersAsync()
    {
        try
        {
            var list = await _networkService.GetAdaptersAsync();
            Adapters.Clear();
            foreach (var a in list) Adapters.Add(a);
        }
        catch { }
    }

    [RelayCommand]
    public async Task RefreshAppConnectionsAsync()
    {
        try
        {
            var list = await _networkService.GetAppConnectionsAsync();
            AppConnections.Clear();
            foreach (var b in list) AppConnections.Add(b);
        }
        catch { }
    }

    [RelayCommand]
    public async Task RefreshWifiProfilesAsync()
    {
        try
        {
            var list = await _networkService.GetSavedWifiProfilesAsync();
            WifiProfiles.Clear();
            foreach (var p in list) WifiProfiles.Add(p);
        }
        catch { }
    }

    [RelayCommand]
    public async Task RevealWifiPasswordAsync(SavedWifiProfile? profile)
    {
        if (profile == null) return;
        StatusMessage = $"Extracting security key for {profile.ProfileName}...";
        var pwd = await _networkService.RevealWifiPasswordAsync(profile.ProfileName);
        if (!string.IsNullOrEmpty(pwd))
        {
            profile.RevealedPassword = pwd;
            StatusMessage = $"✓ Password for '{profile.ProfileName}' is shown in the list.";
            // Refresh collection to trigger UI bindings
            var idx = WifiProfiles.IndexOf(profile);
            if (idx >= 0)
            {
                WifiProfiles.RemoveAt(idx); // Putting the same object back in place would not redraw it
                WifiProfiles.Insert(idx, profile);
            }
        }
        else
        {
            StatusMessage = $"Could not reveal password for '{profile.ProfileName}' (Windows may show it to administrators only).";
        }
    }

    [RelayCommand]
    public async Task RunNetworkDoctorAsync()
    {
        IsDoctorRunning = true;
        StatusMessage = "🩺 Network Doctor: Diagnosing connection, flushing caches, renewing IP...";

        try
        {
            DoctorResult = await _networkService.RunNetworkDoctorAsync();
            StatusMessage = DoctorResult.DiagnosticSummary;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Doctor error: {ex.Message}";
        }
        finally
        {
            IsDoctorRunning = false;
        }
    }

    [RelayCommand]
    public async Task ApplyDnsPresetAsync(string presetName)
    {
        var activeAdapter = Adapters.FirstOrDefault(a => a.IsActive) ?? Adapters.FirstOrDefault();
        if (activeAdapter == null)
        {
            StatusMessage = "No active network adapter found to configure DNS.";
            return;
        }

        DnsPreset preset = presetName switch
        {
            "Cloudflare" => DnsPreset.CloudflarePrivacy,
            "Family" => DnsPreset.CloudflareFamily,
            "Google" => DnsPreset.GooglePublic,
            "Quad9" => DnsPreset.Quad9Security,
            _ => DnsPreset.AutomaticDhcp
        };

        StatusMessage = $"Applying {presetName} DNS to '{activeAdapter.Name}'...";
        var res = await _networkService.SetDnsPresetAsync(activeAdapter.Name, preset);
        StatusMessage = res.Message;
        await RefreshAdaptersAsync();
    }

    [RelayCommand]
    public async Task ScanPortsAsync(string? targetHost)
    {
        string host = string.IsNullOrWhiteSpace(targetHost) ? "127.0.0.1" : targetHost.Trim();
        StatusMessage = $"Scanning common ports on {host}...";
        var results = await _networkService.ScanCommonPortsAsync(host);
        PortScanResults.Clear();
        foreach (var r in results) PortScanResults.Add(r);
        StatusMessage = $"Scanned {results.Count} common ports on {host}.";
    }

    [RelayCommand]
    public async Task RefreshConnectionsAsync()
    {
        IsScanning = true;
        StatusMessage = "Enumerating live TCP/IP sockets...";

        try
        {
            var conns = await _networkService.GetActiveConnectionsAsync();
            _allConnections.Clear();
            _allConnections.AddRange(conns);

            ApplyFilter();
            StatusMessage = $"Monitored {conns.Count} active network connections.";
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void ApplyFilter()
    {
        FilteredConnections.Clear();
        var q = SearchQuery.Trim().ToLowerInvariant();

        var query = string.IsNullOrWhiteSpace(q)
            ? _allConnections
            : _allConnections.Where(c =>
                c.ProcessName.ToLowerInvariant().Contains(q) ||
                c.LocalEndpoint.Contains(q) ||
                c.RemoteEndpoint.Contains(q) ||
                c.State.ToLowerInvariant().Contains(q));

        foreach (var item in query)
        {
            FilteredConnections.Add(item);
        }
    }

    [RelayCommand]
    public async Task PingHostAsync()
    {
        StatusMessage = $"Pinging {PingTarget}...";
        LatestPing = await _networkService.PingHostAsync(PingTarget);
        StatusMessage = $"Ping {LatestPing.Host}: {LatestPing.Status} ({LatestPing.LatencyMs}ms).";
    }

    [RelayCommand]
    public async Task LookupDnsAsync()
    {
        StatusMessage = $"Querying DNS for {DnsTarget}...";
        LatestDns = await _networkService.LookupDnsAsync(DnsTarget);
        StatusMessage = $"DNS {LatestDns.Host}: {LatestDns.FormattedAddresses} in {LatestDns.ElapsedMs}ms.";
    }

    [RelayCommand]
    public async Task FlushDnsAsync()
    {
        StatusMessage = "Flushing DNS resolver cache...";
        var res = await _networkService.FlushDnsCacheAsync();
        StatusMessage = res.Message;
    }
}
