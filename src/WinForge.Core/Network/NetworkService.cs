using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using WinForge.Common.Models;
using WinForge.Core.Storage;

namespace WinForge.Core.Network;

public interface INetworkService
{
    Task<IReadOnlyList<SocketConnectionItem>> GetActiveConnectionsAsync(CancellationToken cancellationToken = default);
    Task<PingResultItem> PingHostAsync(string host, int timeoutMs = 2000);
    Task<DnsLookupResultItem> LookupDnsAsync(string host);
    Task<ActionResult> FlushDnsCacheAsync();
    Task<IReadOnlyList<NetworkAdapterDetails>> GetAdaptersAsync(CancellationToken ct = default);
    Task<ActionResult> SetAdapterStateAsync(string adapterName, bool enable, CancellationToken ct = default);
    Task<ActionResult> SetDnsPresetAsync(string adapterName, DnsPreset preset, CancellationToken ct = default);
    Task<IReadOnlyList<SavedWifiProfile>> GetSavedWifiProfilesAsync(CancellationToken ct = default);
    Task<string?> RevealWifiPasswordAsync(string profileName, CancellationToken ct = default);
    Task<NetworkDoctorResult> RunNetworkDoctorAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AppConnectionsItem>> GetAppConnectionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<PortScanResultItem>> ScanCommonPortsAsync(string host = "127.0.0.1", CancellationToken ct = default);
}

[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public class NetworkService : INetworkService
{
    private readonly ICommandRunner _commands;

    public NetworkService(ICommandRunner? commands = null)
    {
        _commands = commands ?? new CommandRunner();
    }

    private const int AF_INET = 2;
    private const int TCP_TABLE_OWNER_PID_ALL = 5;

    [DllImport("iphlpapi.dll", SetLastError = true)]
    private static extern uint GetExtendedTcpTable(IntPtr pTcpTable, ref int pdwSize, bool bOrder, uint ulAf, int TableClass, uint Reserved);

    [DllImport("dnsapi.dll", EntryPoint = "DnsFlushResolverCache")]
    private static extern int DnsFlushResolverCache();

    public async Task<IReadOnlyList<SocketConnectionItem>> GetActiveConnectionsAsync(CancellationToken cancellationToken = default)
    {
        return await Task.Run(() =>
        {
            var results = new List<SocketConnectionItem>();
            var processCache = new Dictionary<int, string>();

            try
            {
                var processList = Process.GetProcesses();
                foreach (var p in processList)
                {
                    try { processCache[p.Id] = p.ProcessName; }
                    catch { }
                }
            }
            catch { }

            try
            {
                int bufferSize = 0;
                GetExtendedTcpTable(IntPtr.Zero, ref bufferSize, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);

                if (bufferSize > 0)
                {
                    var buffer = Marshal.AllocHGlobal(bufferSize);
                    try
                    {
                        var ret = GetExtendedTcpTable(buffer, ref bufferSize, false, AF_INET, TCP_TABLE_OWNER_PID_ALL, 0);
                        if (ret == 0)
                        {
                            int numEntries = Marshal.ReadInt32(buffer);
                            IntPtr rowPtr = IntPtr.Add(buffer, 4);
                            int rowSize = Marshal.SizeOf<MIB_TCPROW_OWNER_PID>();

                            for (int i = 0; i < numEntries; i++)
                            {
                                var row = Marshal.PtrToStructure<MIB_TCPROW_OWNER_PID>(rowPtr);
                                rowPtr = IntPtr.Add(rowPtr, rowSize);

                                var localIp = new IPAddress(BitConverter.GetBytes(row.dwLocalAddr)).ToString();
                                var remoteIp = new IPAddress(BitConverter.GetBytes(row.dwRemoteAddr)).ToString();
                                int localPort = ((row.dwLocalPort & 0xFF) << 8) | ((row.dwLocalPort >> 8) & 0xFF);
                                int remotePort = ((row.dwRemotePort & 0xFF) << 8) | ((row.dwRemotePort >> 8) & 0xFF);
                                int pid = row.dwOwningPid;
                                string pName = processCache.TryGetValue(pid, out var n) ? n : (pid == 0 ? "System Idle" : "System / Unknown");

                                string state = row.dwState switch
                                {
                                    1 => "Closed",
                                    2 => "Listening",
                                    3 => "Syn_Sent",
                                    4 => "Syn_Rcvd",
                                    5 => "Established",
                                    6 => "Fin_Wait1",
                                    7 => "Fin_Wait2",
                                    8 => "Close_Wait",
                                    9 => "Closing",
                                    10 => "Last_Ack",
                                    11 => "Time_Wait",
                                    12 => "Delete_TCB",
                                    _ => "Unknown"
                                };

                                results.Add(new SocketConnectionItem
                                {
                                    LocalAddress = localIp,
                                    LocalPort = localPort,
                                    RemoteAddress = remoteIp,
                                    RemotePort = remotePort,
                                    State = state,
                                    ProcessId = pid,
                                    ProcessName = pName
                                });
                            }
                        }
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(buffer);
                    }
                }
            }
            catch { }

            return (IReadOnlyList<SocketConnectionItem>)results;
        }, cancellationToken);
    }

    public async Task<PingResultItem> PingHostAsync(string host, int timeoutMs = 2000)
    {
        return await Task.Run(() =>
        {
            try
            {
                using var ping = new Ping();
                var reply = ping.Send(host, timeoutMs);
                return new PingResultItem
                {
                    Host = host,
                    LatencyMs = reply.Status == IPStatus.Success ? reply.RoundtripTime : -1,
                    Status = reply.Status.ToString()
                };
            }
            catch (Exception ex)
            {
                return new PingResultItem
                {
                    Host = host,
                    LatencyMs = -1,
                    Status = $"Error: {ex.Message}"
                };
            }
        });
    }

    public async Task<DnsLookupResultItem> LookupDnsAsync(string host)
    {
        var sw = Stopwatch.StartNew();
        try
        {
            var addresses = await Dns.GetHostAddressesAsync(host);
            sw.Stop();
            return new DnsLookupResultItem
            {
                Host = host,
                Addresses = addresses.Select(a => a.ToString()).ToList(),
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }
        catch
        {
            sw.Stop();
            return new DnsLookupResultItem
            {
                Host = host,
                Addresses = new[] { "Lookup failed or host not found" },
                ElapsedMs = sw.ElapsedMilliseconds
            };
        }
    }

    public Task<ActionResult> FlushDnsCacheAsync()
    {
        return Task.Run(() =>
        {
            try
            {
                int res = DnsFlushResolverCache();
                if (res != 0)
                {
                    return ActionResult.Ok("Flushed Windows DNS resolver cache successfully.");
                }
                return ActionResult.Fail("Windows DNS cache could not be flushed directly via Win32 API.");
            }
            catch (Exception ex)
            {
                return ActionResult.Fail($"Flush DNS failed: {ex.Message}");
            }
        });
    }

    public async Task<IReadOnlyList<NetworkAdapterDetails>> GetAdaptersAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var list = new List<NetworkAdapterDetails>();
            try
            {
                var interfaces = NetworkInterface.GetAllNetworkInterfaces();
                foreach (var nic in interfaces)
                {
                    // Filter out internal tunnel and loopback
                    if (nic.NetworkInterfaceType == NetworkInterfaceType.Loopback ||
                        nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel)
                        continue;

                    var props = nic.GetIPProperties();
                    var unicast = props.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
                    var gateway = props.GatewayAddresses.FirstOrDefault(g => g.Address.AddressFamily == AddressFamily.InterNetwork);
                    var dnsList = props.DnsAddresses.Where(d => d.AddressFamily == AddressFamily.InterNetwork).Select(d => d.ToString()).ToList();

                    string ifaceType = nic.NetworkInterfaceType switch
                    {
                        NetworkInterfaceType.Wireless80211 => "Wi-Fi",
                        NetworkInterfaceType.Ethernet => "Ethernet",
                        _ => "Virtual / Adapter"
                    };

                    bool isDhcp = false;
                    try { isDhcp = props.GetIPv4Properties()?.IsDhcpEnabled ?? false; }
                    catch { }

                    list.Add(new NetworkAdapterDetails
                    {
                        Id = nic.Id,
                        Name = nic.Name,
                        Description = nic.Description,
                        Status = nic.OperationalStatus == OperationalStatus.Up ? "Connected" : "Disconnected",
                        IpAddress = unicast?.Address.ToString() ?? "0.0.0.0",
                        SubnetMask = unicast?.IPv4Mask?.ToString() ?? "255.255.255.0",
                        Gateway = gateway?.Address.ToString() ?? "None",
                        DnsServers = dnsList,
                        MacAddress = string.Join(":", nic.GetPhysicalAddress().GetAddressBytes().Select(b => b.ToString("X2"))),
                        SpeedMbps = nic.Speed > 0 ? nic.Speed / 1_000_000 : 0,
                        IsDhcpEnabled = isDhcp,
                        IsActive = nic.OperationalStatus == OperationalStatus.Up && gateway != null,
                        Type = ifaceType
                    });
                }
            }
            catch { }

            return (IReadOnlyList<NetworkAdapterDetails>)list;
        }, ct);
    }

    public async Task<ActionResult> SetAdapterStateAsync(string adapterName, bool enable, CancellationToken ct = default)
    {
        if (!IsSafeAdapterName(adapterName)) return ActionResult.Fail($"WinForge cannot change an adapter named '{adapterName}'.");
        var exitCode = await _commands.RunElevatedAsync(Netsh, $"interface set interface name=\"{adapterName}\" admin={(enable ? "ENABLED" : "DISABLED")}", ct);
        return exitCode switch
        {
            null => ActionResult.Fail("Nothing was changed, because administrator permission was not given."),
            0 => ActionResult.Ok($"'{adapterName}' is {(enable ? "on" : "off")}."),
            _ => ActionResult.Fail($"Windows did not accept the change to '{adapterName}'.")
        };
    }

    private static string Netsh => Path.Combine(Environment.SystemDirectory, "netsh.exe");

    // The name becomes part of a command that runs as administrator.
    private static bool IsSafeAdapterName(string name) => name.Length > 0 && name.IndexOfAny(new[] { '"', '&', '|', '<', '>', '^', '%', '\r', '\n' }) < 0;

    public async Task<ActionResult> SetDnsPresetAsync(string adapterName, DnsPreset preset, CancellationToken ct = default)
    {
        if (!IsSafeAdapterName(adapterName)) return ActionResult.Fail($"WinForge cannot change an adapter named '{adapterName}'.");

        var servers = preset switch
        {
            DnsPreset.CloudflarePrivacy => new[] { "1.1.1.1", "1.0.0.1" },
            DnsPreset.CloudflareFamily => new[] { "1.1.1.3", "1.0.0.3" },
            DnsPreset.GooglePublic => new[] { "8.8.8.8", "8.8.4.4" },
            DnsPreset.Quad9Security => new[] { "9.9.9.9", "149.112.112.112" },
            _ => Array.Empty<string>()
        };

        // One command line, so Windows asks for permission once.
        var set = $"\"{Netsh}\" interface ipv4 {{0}} dnsservers name=\"{adapterName}\"";
        var command = servers.Length == 0
            ? string.Format(set, "set") + " source=dhcp"
            : $"{string.Format(set, "set")} static {servers[0]} primary validate=no && {string.Format(set, "add")} {servers[1]} index=2 validate=no";
        var exitCode = await _commands.RunElevatedAsync(Path.Combine(Environment.SystemDirectory, "cmd.exe"), $"/d /s /c \"{command}\"", ct);
        if (exitCode == null) return ActionResult.Fail("Nothing was changed, because administrator permission was not given.");
        if (exitCode != 0) return ActionResult.Fail($"Windows did not accept the DNS change on '{adapterName}'.");

        DnsFlushResolverCache();
        if (servers.Length == 0) return ActionResult.Ok($"'{adapterName}' uses the DNS of your router again.");

        var now = (await GetAdaptersAsync(ct)).FirstOrDefault(a => a.Name == adapterName);
        return now != null && servers.All(now.DnsServers.Contains)
            ? ActionResult.Ok($"'{adapterName}' now uses {servers[0]} and {servers[1]}.")
            : ActionResult.Fail($"The command worked, but '{adapterName}' still shows other DNS servers. A VPN or your workplace may set them.");
    }

    public Task<IReadOnlyList<SavedWifiProfile>> GetSavedWifiProfilesAsync(CancellationToken ct = default) => Task.Run(WifiProfiles.GetAll, ct);

    public Task<string?> RevealWifiPasswordAsync(string profileName, CancellationToken ct = default) => Task.Run(() => WifiProfiles.GetPassword(profileName), ct);

    public async Task<NetworkDoctorResult> RunNetworkDoctorAsync(CancellationToken ct = default)
    {
        return await Task.Run(() =>
        {
            var steps = new List<string>();
            long latency = -1;

            try
            {
                steps.Add(DnsFlushResolverCache() != 0 ? "✓ Forgot old website addresses (DNS cache)" : "⚠️ The DNS cache could not be cleared");

                // Only adapters that get their address from the router can ask for a new one.
                steps.Add(RunProcess("ipconfig.exe", "/renew") == 0
                    ? "✓ Asked the router for a new address"
                    : "⚠️ The router gave no new address, or this PC has a fixed one");

                // Step 4: Test connection
                using var ping = new Ping();
                try
                {
                    var reply = ping.Send("1.1.1.1", 1500);
                    if (reply.Status == IPStatus.Success)
                    {
                        latency = reply.RoundtripTime;
                        steps.Add($"✓ Connectivity confirmed: 1.1.1.1 responded in {latency}ms");
                    }
                    else
                    {
                        steps.Add("⚠️ No answer from the internet (1.1.1.1)");
                    }
                }
                catch
                {
                    steps.Add("⚠️ The internet could not be reached (1.1.1.1)");
                }

                bool ok = latency >= 0;
                string summary = ok
                    ? $"🟢 You are online. The answer took {latency} ms."
                    : "🟡 Still no answer from the internet.";

                string advice = ok
                    ? "If one website still fails, the problem is most likely with that website."
                    : "Check the cable or Wi-Fi, restart the router, or ask your internet provider. Some workplaces block this test.";

                return new NetworkDoctorResult
                {
                    Success = ok,
                    StepsCompleted = steps,
                    LatencyMs = latency,
                    DiagnosticSummary = summary,
                    FriendlyAdvice = advice
                };
            }
            catch (Exception ex)
            {
                steps.Add($"Error: {ex.Message}");
                return new NetworkDoctorResult
                {
                    Success = false,
                    StepsCompleted = steps,
                    DiagnosticSummary = "Network Doctor encountered an issue.",
                    FriendlyAdvice = ex.Message
                };
            }
        }, ct);
    }

    public async Task<IReadOnlyList<AppConnectionsItem>> GetAppConnectionsAsync(CancellationToken ct = default) =>
        CountByApp(await GetActiveConnectionsAsync(ct));

    public static IReadOnlyList<AppConnectionsItem> CountByApp(IEnumerable<SocketConnectionItem> connections)
    {
        // Programs also connect to themselves. That is not internet use.
        var outside = connections
            .Where(c => c.ProcessId > 0 && c.IsActive && !(IPAddress.TryParse(c.RemoteAddress.Trim('[', ']'), out var ip) && IPAddress.IsLoopback(ip)))
            .ToList();

        return outside
            .GroupBy(c => new { c.ProcessId, c.ProcessName })
            .Select(g => new AppConnectionsItem
            {
                ProcessId = g.Key.ProcessId,
                ProcessName = g.Key.ProcessName,
                ConnectionCount = g.Count(),
                PercentageOfTotal = Math.Round(100.0 * g.Count() / outside.Count, 1)
            })
            .OrderByDescending(a => a.ConnectionCount)
            .Take(10)
            .ToList();
    }

    public async Task<IReadOnlyList<PortScanResultItem>> ScanCommonPortsAsync(string host = "127.0.0.1", CancellationToken ct = default)
    {
        return await Task.Run(async () =>
        {
            var commonPorts = new (int Port, string Name, string Desc)[]
            {
                (80, "HTTP Web", "Standard unencrypted web server"),
                (443, "HTTPS Web", "Secure encrypted web server"),
                (22, "SSH", "Secure remote terminal shell"),
                (3389, "RDP", "Windows Remote Desktop connection"),
                (445, "SMB", "Windows local file and printer sharing"),
                (53, "DNS", "Domain Name System resolution server"),
                (8080, "HTTP-Alt", "Secondary Web / Proxy port")
            };

            var results = new List<PortScanResultItem>();

            foreach (var (port, name, desc) in commonPorts)
            {
                bool isOpen = false;
                try
                {
                    using var client = new TcpClient();
                    var connectTask = client.ConnectAsync(host, port);
                    if (await Task.WhenAny(connectTask, Task.Delay(300, ct)) == connectTask && client.Connected)
                    {
                        isOpen = true;
                    }
                }
                catch { }

                results.Add(new PortScanResultItem
                {
                    Port = port,
                    ServiceName = name,
                    IsOpen = isOpen,
                    Description = desc
                });
            }

            return (IReadOnlyList<PortScanResultItem>)results;
        }, ct);
    }

    private static int RunProcess(string fileName, string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = args,
            UseShellExecute = false,
            CreateNoWindow = true
        };

        using var process = Process.Start(psi);
        return process != null && process.WaitForExit(30000) ? process.ExitCode : -1;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MIB_TCPROW_OWNER_PID
    {
        public uint dwState;
        public uint dwLocalAddr;
        public int dwLocalPort;
        public uint dwRemoteAddr;
        public int dwRemotePort;
        public int dwOwningPid;
    }
}
