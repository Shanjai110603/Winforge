using System.Runtime.InteropServices;

namespace WinForge.Core.Hardware;

public interface IGpuUsageReader : IDisposable
{
    /// <summary>Percent since the previous call. Null on the first call, or if this PC does not report it.</summary>
    double? Read();
}

/// <summary>Reads the same Windows counters as Task Manager's GPU figure.</summary>
public sealed class GpuUsageReader : IGpuUsageReader
{
    private const string Counter = @"\GPU Engine(*)\Utilization Percentage";
    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const uint PDH_MORE_DATA = 0x800007D2;

    private readonly object _lock = new();
    private IntPtr _query;
    private IntPtr _counter;
    private bool _unavailable;
    private bool _hasBaseline;

    public double? Read()
    {
        lock (_lock)
        {
            if (_unavailable || !OperatingSystem.IsWindows()) return null;
            if (_query == IntPtr.Zero && !Open()) return null;
            if (PdhCollectQueryData(_query) != 0) return null;
            if (!_hasBaseline)
            {
                _hasBaseline = true;
                return null;
            }

            uint size = 0;
            if (PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out _, IntPtr.Zero) != PDH_MORE_DATA) return null;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(_counter, PDH_FMT_DOUBLE, ref size, out var count, buffer) != 0) return null;
                var itemSize = Marshal.SizeOf<CounterItem>();
                var values = new List<(string, double)>((int)count);
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<CounterItem>(buffer + i * itemSize);
                    if (item.Value.Status <= 1) values.Add((Marshal.PtrToStringUni(item.Name) ?? string.Empty, item.Value.Number));
                }
                return Combine(values);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
    }

    /// <summary>
    /// There is one value per program and GPU engine ("pid_12_luid_0x0_0x1_phys_0_eng_3_engtype_3D").
    /// An engine is as busy as all programs on it together, and the GPU as busy as its busiest engine.
    /// </summary>
    public static double? Combine(IEnumerable<(string Instance, double Percent)> values)
    {
        var engines = values
            .GroupBy(v => v.Instance[Math.Max(0, v.Instance.IndexOf("luid_", StringComparison.Ordinal))..])
            .Select(g => g.Sum(v => v.Percent))
            .ToList();
        return engines.Count == 0 ? null : Math.Clamp(engines.Max(), 0, 100);
    }

    private bool Open()
    {
        if (PdhOpenQueryW(null, IntPtr.Zero, out _query) == 0 && PdhAddEnglishCounterW(_query, Counter, IntPtr.Zero, out _counter) == 0) return true;
        _unavailable = true;
        Close();
        return false;
    }

    private void Close()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _unavailable = true;
            Close();
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterValue
    {
        public uint Status;
        public double Number;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CounterItem
    {
        public IntPtr Name;
        public CounterValue Value;
    }

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhOpenQueryW(string? source, IntPtr userData, out IntPtr query);
    [DllImport("pdh.dll", CharSet = CharSet.Unicode)] private static extern uint PdhAddEnglishCounterW(IntPtr query, string path, IntPtr userData, out IntPtr counter);
    [DllImport("pdh.dll")] private static extern uint PdhCollectQueryData(IntPtr query);
    [DllImport("pdh.dll")] private static extern uint PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, out uint itemCount, IntPtr buffer);
    [DllImport("pdh.dll")] private static extern uint PdhCloseQuery(IntPtr query);
}
