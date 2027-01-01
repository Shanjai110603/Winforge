using System.Runtime.InteropServices;
using System.Xml.Linq;

namespace WinForge.Core.Network;

/// <summary>Reads saved Wi-Fi networks from Windows itself, so it works in every display language.</summary>
public static class WifiProfiles
{
    private const uint PlainTextKey = 4;

    /// <summary>Empty on a PC without Wi-Fi.</summary>
    public static IReadOnlyList<SavedWifiProfile> GetAll()
    {
        var list = new List<SavedWifiProfile>();
        ForEachProfile((name, xml) =>
        {
            if (list.All(p => p.ProfileName != name)) list.Add(Read(name, xml));
            return true;
        }, 0);
        return list.OrderBy(p => p.ProfileName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Null if Windows keeps the password from this account, which it may do for non-administrators.</summary>
    public static string? GetPassword(string profileName)
    {
        string? password = null;
        ForEachProfile((name, xml) =>
        {
            if (name != profileName) return true;
            password = ReadPassword(xml);
            return password == null;
        }, PlainTextKey);
        return password;
    }

    public static SavedWifiProfile Read(string name, string xml)
    {
        var authentication = Find(xml, "authentication");
        return new SavedWifiProfile
        {
            ProfileName = name,
            HasKey = Find(xml, "keyMaterial") != null,
            Authentication = authentication switch
            {
                "open" => "Open, no password",
                "WEP" or "shared" => "WEP (unsafe)",
                "WPAPSK" => "WPA (old)",
                "WPA2PSK" => "WPA2",
                "WPA3SAE" => "WPA3",
                "WPA" or "WPA2" or "WPA3" or "WPA3ENT" or "WPA3ENT192" => "Work or school account",
                null => "Unknown",
                _ => authentication
            }
        };
    }

    public static string? ReadPassword(string xml) => Find(xml, "protected") == "false" ? Find(xml, "keyMaterial") : null;

    private static string? Find(string xml, string element) =>
        XDocument.Parse(xml).Descendants().FirstOrDefault(e => e.Name.LocalName == element)?.Value;

    private static void ForEachProfile(Func<string, string, bool> handle, uint flags)
    {
        if (!OperatingSystem.IsWindows()) return;
        IntPtr client;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out client) != 0) return; // The Wi-Fi service is off
        }
        catch (DllNotFoundException)
        {
            return; // Windows Server without Wi-Fi
        }

        var interfaces = IntPtr.Zero;
        try
        {
            if (WlanEnumInterfaces(client, IntPtr.Zero, out interfaces) != 0) return;
            const int header = 8, interfaceSize = 532, profileSize = 516;
            for (var i = 0; i < Marshal.ReadInt32(interfaces); i++)
            {
                var id = Marshal.PtrToStructure<Guid>(interfaces + header + i * interfaceSize);
                if (WlanGetProfileList(client, id, IntPtr.Zero, out var profiles) != 0) continue;
                try
                {
                    for (var p = 0; p < Marshal.ReadInt32(profiles); p++)
                    {
                        var name = Marshal.PtrToStringUni(profiles + header + p * profileSize) ?? string.Empty;
                        var options = flags;
                        if (WlanGetProfile(client, id, name, IntPtr.Zero, out var text, ref options, out _) != 0) continue;
                        string xml;
                        try { xml = Marshal.PtrToStringUni(text) ?? string.Empty; }
                        finally { WlanFreeMemory(text); }
                        if (!handle(name, xml)) return;
                    }
                }
                finally
                {
                    WlanFreeMemory(profiles);
                }
            }
        }
        finally
        {
            if (interfaces != IntPtr.Zero) WlanFreeMemory(interfaces);
            WlanCloseHandle(client, IntPtr.Zero);
        }
    }

    [DllImport("wlanapi.dll")] private static extern uint WlanOpenHandle(uint version, IntPtr reserved, out uint negotiated, out IntPtr client);
    [DllImport("wlanapi.dll")] private static extern uint WlanCloseHandle(IntPtr client, IntPtr reserved);
    [DllImport("wlanapi.dll")] private static extern uint WlanEnumInterfaces(IntPtr client, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll")] private static extern uint WlanGetProfileList(IntPtr client, in Guid id, IntPtr reserved, out IntPtr list);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)]
    private static extern uint WlanGetProfile(IntPtr client, in Guid id, string name, IntPtr reserved, out IntPtr xml, ref uint flags, out uint access);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(IntPtr memory);
}
