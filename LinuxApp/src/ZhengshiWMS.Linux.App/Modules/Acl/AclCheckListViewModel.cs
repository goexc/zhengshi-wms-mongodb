using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace ZhengshiWMS.Linux.App.Modules.Acl;

public sealed partial class AclCheckOptionVm : ObservableObject
{
    public string Id { get; }
    public string Label { get; }
    public string SubText { get; }
    public int Depth { get; }
    public string IndentedLabel => Depth > 0 ? $"{new string('　', Depth)}├ {Label}" : Label;

    [ObservableProperty] private bool _isSelected;

    public AclCheckOptionVm(string id, string label, string subText, int depth, bool isSelected)
    {
        Id = id;
        Label = label;
        SubText = subText;
        Depth = depth;
        _isSelected = isSelected;
    }
}

public sealed partial class AclCheckListViewModel : ObservableObject
{
    private readonly List<AclCheckOptionVm> _allOptions;
    private readonly Func<IReadOnlyList<string>, Task> _saveAction;

    public string WindowTitle { get; }
    public string Subtitle { get; }
    public ObservableCollection<AclCheckOptionVm> FilteredOptions { get; } = [];

    [ObservableProperty] private string _keyword = string.Empty;
    [ObservableProperty] private bool _isSaving;
    [ObservableProperty] private string _errorMessage = string.Empty;

    public bool HasError => !string.IsNullOrWhiteSpace(ErrorMessage);
    public string SelectedCountText => $"已勾选 {_allOptions.Count(o => o.IsSelected)} / {_allOptions.Count} 项";

    public event Action<bool>? RequestClose;

    public AclCheckListViewModel(
        string title,
        string subtitle,
        IEnumerable<AclCheckOptionVm> options,
        Func<IReadOnlyList<string>, Task> saveAction)
    {
        WindowTitle = title;
        Subtitle = subtitle;
        _allOptions = options.ToList();
        _saveAction = saveAction;

        foreach (var opt in _allOptions)
        {
            opt.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(AclCheckOptionVm.IsSelected))
                    OnPropertyChanged(nameof(SelectedCountText));
            };
        }
        ApplyFilter();
    }

    partial void OnKeywordChanged(string value) => ApplyFilter();
    partial void OnErrorMessageChanged(string value) => OnPropertyChanged(nameof(HasError));

    private void ApplyFilter()
    {
        var kw = Keyword?.Trim() ?? string.Empty;
        FilteredOptions.Clear();
        foreach (var o in _allOptions)
        {
            if (string.IsNullOrEmpty(kw)
                || o.Label.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || o.SubText.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                FilteredOptions.Add(o);
            }
        }
    }

    [RelayCommand] private void SelectAllVisible() { foreach (var o in FilteredOptions) o.IsSelected = true; }
    [RelayCommand] private void ClearAllVisible() { foreach (var o in FilteredOptions) o.IsSelected = false; }

    [RelayCommand]
    private async Task SaveAsync()
    {
        if (IsSaving) return;
        IsSaving = true;
        ErrorMessage = string.Empty;
        try
        {
            var ids = _allOptions.Where(o => o.IsSelected).Select(o => o.Id).ToList();
            await _saveAction(ids);
            RequestClose?.Invoke(true);
        }
        catch (Exception ex) { ErrorMessage = $"保存失败：{ex.Message}"; }
        finally { IsSaving = false; }
    }

    [RelayCommand] private void Cancel() { if (!IsSaving) RequestClose?.Invoke(false); }
}
