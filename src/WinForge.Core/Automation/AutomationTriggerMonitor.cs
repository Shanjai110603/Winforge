namespace WinForge.Core.Automation;

/// <summary>
/// Watches the PC and starts the rules whose trigger happens. It looks every few seconds, so a
/// program that opens and closes between two looks is missed. Things already true when watching
/// begins (a program that is open, a network that is connected) do not count as happening.
/// </summary>
public sealed class AutomationTriggerMonitor : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(3);

    // After sleep or a long stall, times further back than this are not caught up on.
    private static readonly TimeSpan LongestCatchUp = TimeSpan.FromMinutes(2);

    private readonly IAutomationEngineService _engine;
    private readonly IAutomationSignals _signals;
    private readonly Action<Exception>? _onError;
    private readonly CancellationTokenSource _stop = new();
    private bool _started;

    private IReadOnlySet<string>? _processes;
    private bool _networkKnown;
    private string? _network;
    private DateTime? _lastLook;

    public AutomationTriggerMonitor(IAutomationEngineService engine, IAutomationSignals signals, Action<Exception>? onError = null)
    {
        _engine = engine;
        _signals = signals;
        _onError = onError;
    }

    public void Start()
    {
        if (_started) return;
        _started = true;
        _ = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(Interval);
            try
            {
                do
                {
                    // Not awaited, so a rule with a slow script does not hold up the other rules.
                    foreach (var run in Look(DateTime.Now)) _ = ReportErrorsAsync(run);
                } while (await timer.WaitForNextTickAsync(_stop.Token));
            }
            catch (OperationCanceledException) { }
        });
    }

    /// <summary>Checks everything once and returns the rule runs it started.</summary>
    public IReadOnlyList<Task<int>> Look(DateTime now)
    {
        var runs = new List<Task<int>>();
        var wanted = _engine.GetWorkflows().Where(r => r.IsEnabled).Select(r => r.Trigger.Type).ToHashSet();

        Try(() => LookAtProcesses(wanted, runs));
        Try(() => LookAtNetwork(wanted, runs));
        Try(() => LookAtBattery(wanted, runs));
        LookAtClock(now, wanted, runs);
        return runs;
    }

    private void LookAtProcesses(HashSet<TriggerType> wanted, List<Task<int>> runs)
    {
        if (!wanted.Contains(TriggerType.ProcessStarted) && !wanted.Contains(TriggerType.ProcessExited))
        {
            _processes = null;
            return;
        }

        var before = _processes;
        var now = _signals.GetProcessNames();
        _processes = now;
        if (before == null) return;
        foreach (var name in now.Where(n => !before.Contains(n))) runs.Add(_engine.ProcessTriggerAsync(TriggerType.ProcessStarted, name));
        foreach (var name in before.Where(n => !now.Contains(n))) runs.Add(_engine.ProcessTriggerAsync(TriggerType.ProcessExited, name));
    }

    private void LookAtNetwork(HashSet<TriggerType> wanted, List<Task<int>> runs)
    {
        if (!wanted.Contains(TriggerType.NetworkConnected))
        {
            _networkKnown = false;
            return;
        }

        var before = _network;
        var wasKnown = _networkKnown;
        _network = _signals.GetNetworkName();
        _networkKnown = true;
        if (wasKnown && _network != null && _network != before) runs.Add(_engine.ProcessTriggerAsync(TriggerType.NetworkConnected, _network));
    }

    private void LookAtBattery(HashSet<TriggerType> wanted, List<Task<int>> runs)
    {
        if (!wanted.Contains(TriggerType.BatteryThreshold)) return;
        if (_signals.GetBattery() is not { } battery) return;
        if (battery.Discharging) runs.Add(_engine.ProcessTriggerAsync(TriggerType.BatteryThreshold, battery.Percent.ToString()));
        else _engine.ResetBatteryTriggers();
    }

    private void LookAtClock(DateTime now, HashSet<TriggerType> wanted, List<Task<int>> runs)
    {
        var last = _lastLook ?? now;
        _lastLook = now;
        if (!wanted.Contains(TriggerType.TimeSchedule)) return;
        if (now - last > LongestCatchUp) last = now - LongestCatchUp;

        // Every minute that began since the last look, so none is skipped or run twice.
        var minute = new DateTime(last.Year, last.Month, last.Day, last.Hour, last.Minute, 0).AddMinutes(1);
        for (; minute <= now; minute = minute.AddMinutes(1)) runs.Add(_engine.ProcessTriggerAsync(TriggerType.TimeSchedule, minute.ToString("HH:mm")));
    }

    private void Try(Action look)
    {
        try { look(); }
        catch (Exception ex) { _onError?.Invoke(ex); }
    }

    private async Task ReportErrorsAsync(Task run)
    {
        try { await run; }
        catch (Exception ex) { _onError?.Invoke(ex); }
    }

    public void Dispose() => _stop.Cancel();
}
