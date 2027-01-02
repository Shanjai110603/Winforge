using System.Collections.ObjectModel;
using System.ComponentModel;

namespace WinForge.Core.Storage;

/// <summary>A list of files to choose from, and how many of them are ticked.</summary>
public class DeletionSelection : INotifyPropertyChanged
{
    private DeletionAdvice? _lastClicked;
    private bool _isChangingMany;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ObservableCollection<DeletionAdvice> Items { get; private set; } = new();
    public IReadOnlyList<DeletionAdvice> Ticked { get; private set; } = Array.Empty<DeletionAdvice>();
    public bool HasItems => Items.Count > 0;
    public bool HasTicked => Ticked.Count > 0;
    public bool CanTick => Items.Any(i => i.CanRecycle);

    /// <summary>Null when only some are ticked.</summary>
    public bool? AllTicked => Ticked.Count == 0 ? false : Ticked.Count == Items.Count(i => i.CanRecycle) ? true : null;

    public string DeleteText => HasTicked
        ? $"Delete selected ({Ticked.Count:N0}, {DeletionAdvisor.FormatBytes(Ticked.Sum(i => i.SizeBytes))})..."
        : "Delete selected...";

    public void Show(IEnumerable<DeletionAdvice> items)
    {
        foreach (var item in Items) item.PropertyChanged -= OnItemChanged;
        Items = new ObservableCollection<DeletionAdvice>(items);
        foreach (var item in Items) item.PropertyChanged += OnItemChanged;
        _lastClicked = null;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Items)));
        Refresh();
    }

    public void Remove(Func<DeletionAdvice, bool> match)
    {
        foreach (var item in Items.Where(match).ToList())
        {
            item.PropertyChanged -= OnItemChanged;
            Items.Remove(item);
            if (_lastClicked == item) _lastClicked = null;
        }
        Refresh();
    }

    /// <summary>Ticks or unticks an item. With <paramref name="extend"/>, also everything between it and the one clicked before.</summary>
    public void Set(DeletionAdvice item, bool isTicked, bool extend = false)
    {
        int to = Items.IndexOf(item);
        if (to < 0 || !item.CanRecycle) return;
        int from = extend && _lastClicked != null ? Items.IndexOf(_lastClicked) : to;
        if (from < 0) from = to;
        ChangeMany(Items.Skip(Math.Min(from, to)).Take(Math.Abs(from - to) + 1), _ => isTicked);
        _lastClicked = item;
    }

    public void SetAll(Func<DeletionAdvice, bool> isTicked) => ChangeMany(Items, isTicked);

    private void ChangeMany(IEnumerable<DeletionAdvice> items, Func<DeletionAdvice, bool> isTicked)
    {
        _isChangingMany = true;
        try
        {
            foreach (var item in items) item.IsSelected = item.CanRecycle && isTicked(item);
        }
        finally
        {
            _isChangingMany = false;
        }
        Refresh();
    }

    private void OnItemChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (!_isChangingMany) Refresh();
    }

    private void Refresh()
    {
        Ticked = Items.Where(i => i.IsSelected && i.CanRecycle).ToList();
        foreach (var name in new[] { nameof(Ticked), nameof(HasItems), nameof(HasTicked), nameof(CanTick), nameof(AllTicked), nameof(DeleteText) })
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }
}
