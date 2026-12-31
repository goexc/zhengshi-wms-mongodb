using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using ZhengshiWMS.Linux.App.Navigation;

namespace ZhengshiWMS.Linux.App.ViewModels;

public sealed partial class QuickSearchViewModel : ObservableObject
{
    private readonly IReadOnlyList<QuickSearchEntry> _allEntries;

    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private QuickSearchEntry? _selectedEntry;

    public ObservableCollection<QuickSearchEntry> FilteredEntries { get; } = [];
    public event Action<string?>? RequestClose;

    public QuickSearchViewModel(IReadOnlyList<QuickSearchEntry> entries)
    {
        _allEntries = entries;
        ApplyFilter();
    }

    partial void OnKeywordChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var kw = (Keyword ?? string.Empty).Trim();
        FilteredEntries.Clear();
        foreach (var e in _allEntries)
        {
            if (string.IsNullOrEmpty(kw)
                || e.Title.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || e.GroupTitle.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || e.RoutePath.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || e.Description.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredEntries.Add(e);
            }
        }
        SelectedEntry = FilteredEntries.FirstOrDefault();
    }

    [RelayCommand]
    private void ConfirmSelection()
    {
        if (SelectedEntry is not null)
        {
            RequestClose?.Invoke(SelectedEntry.RoutePath);
        }
    }

    [RelayCommand]
    private void PickEntry(QuickSearchEntry? entry)
    {
        if (entry is not null)
        {
            RequestClose?.Invoke(entry.RoutePath);
        }
    }

    [RelayCommand]
    private void Cancel() => RequestClose?.Invoke(null);
}
