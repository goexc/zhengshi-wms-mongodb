namespace ZhengshiWMS.Core.Services;

public sealed class TreeRowNode<T>
{
    public required T Data { get; init; }
    public required string Key { get; init; }
    public required int Depth { get; init; }
    public required bool HasChildren { get; init; }
    public bool IsExpanded { get; set; }
    public List<TreeRowNode<T>> Children { get; } = [];
}

/// <summary>
/// 通用树形数据扁平化适配器：驱动原生 WPF DataGrid 高性能展示可展开/折叠的树形表格，零三方商业控件依赖。
/// </summary>
public sealed class TreeTableAdapter<T>
{
    private readonly List<TreeRowNode<T>> _roots = [];
    private readonly Dictionary<string, TreeRowNode<T>> _byKey = new(StringComparer.Ordinal);

    public IReadOnlyList<TreeRowNode<T>> Roots => _roots;

    public void Load(
        IEnumerable<T> roots,
        Func<T, string> keySelector,
        Func<T, IEnumerable<T>?> childrenSelector,
        bool expandAllByDefault = true)
    {
        _roots.Clear();
        _byKey.Clear();

        TreeRowNode<T> Build(T item, int depth)
        {
            var key = keySelector(item);
            var rawChildren = childrenSelector(item)?.ToList() ?? [];
            var node = new TreeRowNode<T>
            {
                Data = item,
                Key = key,
                Depth = depth,
                HasChildren = rawChildren.Count > 0,
                IsExpanded = expandAllByDefault && rawChildren.Count > 0
            };
            if (!string.IsNullOrEmpty(key))
            {
                _byKey[key] = node;
            }
            foreach (var child in rawChildren)
            {
                node.Children.Add(Build(child, depth + 1));
            }
            return node;
        }

        foreach (var root in roots)
        {
            _roots.Add(Build(root, 0));
        }
    }

    public List<TreeRowNode<T>> GetVisibleRows()
    {
        var visible = new List<TreeRowNode<T>>();
        void Walk(IEnumerable<TreeRowNode<T>> nodes)
        {
            foreach (var node in nodes)
            {
                visible.Add(node);
                if (node.HasChildren && node.IsExpanded)
                {
                    Walk(node.Children);
                }
            }
        }
        Walk(_roots);
        return visible;
    }

    public bool ToggleExpand(string key)
    {
        if (!_byKey.TryGetValue(key, out var node) || !node.HasChildren)
        {
            return false;
        }
        node.IsExpanded = !node.IsExpanded;
        return true;
    }

    public void SetExpandAll(bool expanded)
    {
        void Walk(IEnumerable<TreeRowNode<T>> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.HasChildren)
                {
                    node.IsExpanded = expanded;
                    Walk(node.Children);
                }
            }
        }
        Walk(_roots);
    }
}
