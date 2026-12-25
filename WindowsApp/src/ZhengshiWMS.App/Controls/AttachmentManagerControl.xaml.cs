using System.Collections;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ZhengshiWMS.App.Controls;

public sealed record AttachmentItemModel(string Reference, string DisplayName, string TypeBadge, bool IsImage)
{
    public static AttachmentItemModel FromReference(string reference)
    {
        var clean = (reference ?? string.Empty).Trim();
        var fileName = Path.GetFileName(clean.Split('?', '#')[0]);
        if (string.IsNullOrWhiteSpace(fileName)) fileName = clean;
        var ext = Path.GetExtension(fileName).ToLowerInvariant();
        var isImage = ext is ".png" or ".jpg" or ".jpeg" or ".bmp" or ".gif" or ".webp";
        var badge = ext switch
        {
            ".pdf" => "PDF",
            ".ofd" => "OFD",
            ".doc" or ".docx" => "WORD",
            ".xls" or ".xlsx" or ".csv" => "EXCEL",
            _ when isImage => "图片",
            _ => "文件"
        };
        return new AttachmentItemModel(clean, fileName, badge, isImage);
    }
}

public partial class AttachmentManagerControl : UserControl
{
    public static readonly DependencyProperty HeaderTitleProperty =
        DependencyProperty.Register(nameof(HeaderTitle), typeof(string), typeof(AttachmentManagerControl),
            new PropertyMetadata("凭证附件"));

    public static readonly DependencyProperty HelperTextProperty =
        DependencyProperty.Register(nameof(HelperText), typeof(string), typeof(AttachmentManagerControl),
            new PropertyMetadata("支持拖拽或选择图片、PDF、OFD、Word、Excel 文件（单文件 ≤ 20 MB）"));

    public static readonly DependencyProperty ItemsSourceProperty =
        DependencyProperty.Register(nameof(ItemsSource), typeof(IEnumerable), typeof(AttachmentManagerControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty IsReadOnlyProperty =
        DependencyProperty.Register(nameof(IsReadOnly), typeof(bool), typeof(AttachmentManagerControl),
            new PropertyMetadata(false));

    public static readonly DependencyProperty UploadCommandProperty =
        DependencyProperty.Register(nameof(UploadCommand), typeof(ICommand), typeof(AttachmentManagerControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty PreviewCommandProperty =
        DependencyProperty.Register(nameof(PreviewCommand), typeof(ICommand), typeof(AttachmentManagerControl),
            new PropertyMetadata(null));

    public static readonly DependencyProperty RemoveCommandProperty =
        DependencyProperty.Register(nameof(RemoveCommand), typeof(ICommand), typeof(AttachmentManagerControl),
            new PropertyMetadata(null));

    public event Action<IReadOnlyList<string>>? FilesDropped;

    public string HeaderTitle
    {
        get => (string)GetValue(HeaderTitleProperty);
        set => SetValue(HeaderTitleProperty, value);
    }

    public string HelperText
    {
        get => (string)GetValue(HelperTextProperty);
        set => SetValue(HelperTextProperty, value);
    }

    public IEnumerable? ItemsSource
    {
        get => (IEnumerable?)GetValue(ItemsSourceProperty);
        set => SetValue(ItemsSourceProperty, value);
    }

    public bool IsReadOnly
    {
        get => (bool)GetValue(IsReadOnlyProperty);
        set => SetValue(IsReadOnlyProperty, value);
    }

    public ICommand? UploadCommand
    {
        get => (ICommand?)GetValue(UploadCommandProperty);
        set => SetValue(UploadCommandProperty, value);
    }

    public ICommand? PreviewCommand
    {
        get => (ICommand?)GetValue(PreviewCommandProperty);
        set => SetValue(PreviewCommandProperty, value);
    }

    public ICommand? RemoveCommand
    {
        get => (ICommand?)GetValue(RemoveCommandProperty);
        set => SetValue(RemoveCommandProperty, value);
    }

    public AttachmentManagerControl()
    {
        InitializeComponent();
    }

    private void OnDropAreaDragOver(object sender, DragEventArgs e)
    {
        if (IsReadOnly || !e.Data.GetDataPresent(DataFormats.FileDrop))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        e.Effects = DragDropEffects.Copy;
        e.Handled = true;
    }

    private void OnDropAreaDrop(object sender, DragEventArgs e)
    {
        if (IsReadOnly || !e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
        {
            FilesDropped?.Invoke(files.Where(File.Exists).ToList());
        }
    }
}
