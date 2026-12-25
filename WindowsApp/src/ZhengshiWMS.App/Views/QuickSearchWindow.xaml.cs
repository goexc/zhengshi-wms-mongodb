using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Wpf.Ui.Controls;
using ZhengshiWMS.App.Navigation;

namespace ZhengshiWMS.App.Views;

public partial class QuickSearchWindow : FluentWindow
{
    private readonly IReadOnlyList<QuickSearchEntry> _allEntries;

    public string? SelectedRoutePath { get; private set; }

    public QuickSearchWindow(IReadOnlyList<QuickSearchEntry> entries)
    {
        InitializeComponent();
        _allEntries = entries ?? [];
        ApplyFilter(string.Empty);
        Loaded += (_, _) => SearchBox.Focus();
    }

    private void ApplyFilter(string keyword)
    {
        var q = (keyword ?? string.Empty).Trim();
        var filtered = string.IsNullOrEmpty(q)
            ? _allEntries.ToList()
            : _allEntries.Where(e =>
                e.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.GroupTitle.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Description.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.RoutePath.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Badge.Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();

        ResultList.ItemsSource = filtered;
        if (filtered.Count > 0)
        {
            ResultList.SelectedIndex = 0;
        }
    }

    private void ConfirmSelection()
    {
        if (ResultList.SelectedItem is QuickSearchEntry entry)
        {
            SelectedRoutePath = entry.RoutePath;
            DialogResult = true;
            Close();
        }
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
        => ApplyFilter(SearchBox.Text);

    private void OnResultDoubleClick(object sender, MouseButtonEventArgs e)
        => ConfirmSelection();

    private void OnConfirmClick(object sender, RoutedEventArgs e)
        => ConfirmSelection();

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            DialogResult = false;
            Close();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            ConfirmSelection();
            e.Handled = true;
        }
        else if (e.Key == Key.Down && ResultList.Items.Count > 0)
        {
            ResultList.SelectedIndex = Math.Min(ResultList.Items.Count - 1, ResultList.SelectedIndex + 1);
            ResultList.ScrollIntoView(ResultList.SelectedItem);
            e.Handled = true;
        }
        else if (e.Key == Key.Up && ResultList.Items.Count > 0)
        {
            ResultList.SelectedIndex = Math.Max(0, ResultList.SelectedIndex - 1);
            ResultList.ScrollIntoView(ResultList.SelectedItem);
            e.Handled = true;
        }
    }
}
