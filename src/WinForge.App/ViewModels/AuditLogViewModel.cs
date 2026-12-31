using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WinForge.Common.Enums;
using WinForge.Common.Models;
using WinForge.Core.Actions;
using WinForge.Database.Repositories;

namespace WinForge.App.ViewModels;

public partial class AuditLogViewModel : ObservableObject
{
    private readonly IAuditRepository _auditRepo;
    private readonly IActionEngine _actionEngine;

    [ObservableProperty]
    private string _filterText = string.Empty;

    [ObservableProperty]
    private string _statusMessage = string.Empty;

    public ObservableCollection<AuditEntry> AuditLogs { get; } = new();

    public AuditLogViewModel(IAuditRepository auditRepo, IActionEngine actionEngine)
    {
        _auditRepo = auditRepo;
        _actionEngine = actionEngine;
        LoadLogs();
    }

    public void LoadLogs()
    {
        AuditLogs.Clear();
        var logs = _auditRepo.GetRecent(100);
        foreach (var log in logs)
        {
            AuditLogs.Add(log);
        }
    }

    [RelayCommand]
    private async Task UndoActionAsync(AuditEntry? entry)
    {
        if (entry == null || !entry.IsUndoable || string.IsNullOrEmpty(entry.UndoDataJson))
        {
            StatusMessage = "This action is irreversible or has already been undone.";
            return;
        }

        StatusMessage = $"Reversing action #{entry.Id} ({entry.ActionId})...";
        var result = await _actionEngine.UndoAsync(entry.Id, entry.ActionId, entry.UndoDataJson);

        if (result.Success)
        {
            _auditRepo.MarkUndone(entry.Id);
            StatusMessage = $"✓ Successfully reversed action #{entry.Id}.";
            LoadLogs();
        }
        else
        {
            StatusMessage = $"✗ Undo failed: {result.ErrorMessage}";
        }
    }
}
