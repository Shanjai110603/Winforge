using System;
using System.Collections.ObjectModel;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Core.Virtualization;

namespace WinForge.App.ViewModels;

public partial class VirtualMachineViewModel : ObservableObject
{
    private readonly IVirtualizationService _vmService;

    private readonly WinForge.App.Services.IConfirmationService _confirmation;

    public VirtualMachineViewModel(IVirtualizationService vmService, WinForge.App.Services.IConfirmationService confirmation)
    {
        _confirmation = confirmation;
        _vmService = vmService;
        _ = RefreshAllAsync();
    }

    [ObservableProperty]
    private VirtualizationEnvironmentStatus _environmentStatus = new();

    [ObservableProperty]
    private ObservableCollection<WslDistroItem> _wslDistros = new();

    [ObservableProperty]
    private ObservableCollection<HyperVvmItem> _hyperVvms = new();

    [ObservableProperty]
    private int _sandboxMemoryMb = 4096;

    [ObservableProperty]
    private string _sandboxSharedFolder = string.Empty;

    [ObservableProperty]
    private bool _isSandboxReadOnly = true;

    [ObservableProperty]
    private bool _isLoading;

    [ObservableProperty]
    private string _statusMessage = "Loading virtualization status...";

    [RelayCommand]
    public async Task RefreshAllAsync()
    {
        IsLoading = true;
        StatusMessage = "Checking Windows Sandbox, WSL, and Hyper-V...";

        try
        {
            EnvironmentStatus = await _vmService.GetEnvironmentStatusAsync();

            var distros = await _vmService.GetWslDistrosAsync();
            WslDistros.Clear();
            foreach (var d in distros) WslDistros.Add(d);

            var vms = await _vmService.GetHyperVvmsAsync();
            HyperVvms.Clear();
            foreach (var vm in vms) HyperVvms.Add(vm);

            StatusMessage = EnvironmentStatus.SummaryText;
        }
        catch (Exception ex)
        {
            StatusMessage = $"Error: {ex.Message}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    public async Task LaunchSandboxAsync()
    {
        StatusMessage = "Starting Windows Sandbox...";
        var config = new SandboxConfig
        {
            MemoryInMB = SandboxMemoryMb,
            MappedHostFolder = string.IsNullOrWhiteSpace(SandboxSharedFolder) ? null : SandboxSharedFolder.Trim(),
            IsReadOnlyFolder = IsSandboxReadOnly
        };

        var res = await _vmService.LaunchSandboxAsync(config);
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task StartWslDistroAsync(string? distroName)
    {
        if (string.IsNullOrEmpty(distroName)) return;
        StatusMessage = $"Starting {distroName}...";
        var res = await _vmService.StartWslDistroAsync(distroName);
        await RefreshAllAsync();
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task TerminateWslDistroAsync(string? distroName)
    {
        if (string.IsNullOrEmpty(distroName)) return;
        StatusMessage = $"Terminating {distroName}...";
        var res = await _vmService.TerminateWslDistroAsync(distroName);
        await RefreshAllAsync();
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task ShutdownWslAsync()
    {
        StatusMessage = "Shutting down WSL subsystem...";
        var res = await _vmService.ShutdownAllWslAsync();
        await RefreshAllAsync();
        StatusMessage = res.Message;
    }

    [RelayCommand]
    public async Task ControlHyperVvmAsync((string VmName, string Action) args)
    {
        if (args.Action == "stop" && !await _confirmation.ConfirmAsync(new WinForge.Common.Models.ActionPreview
            {
                Title = $"Shut down {args.VmName}?",
                Explanation = "Work that is not saved inside the virtual machine may be lost.",
                Risk = WinForge.Common.Enums.ActionRisk.Review
            }, "Shut down")) return;

        StatusMessage = $"{args.Action} VM {args.VmName}...";
        var res = await _vmService.SetHyperVvmStateAsync(args.VmName, args.Action);
        await RefreshAllAsync();
        StatusMessage = res.Message;
    }
}
