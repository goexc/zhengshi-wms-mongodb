namespace ZhengshiWMS.Core.Services;

public sealed class TriStateNode<T>
{
    public required T Data { get; init; }
    public required string Key { get; init; }
    public required string Label { get; init; }
    public string SecondaryText { get; init; } = string.Empty;
    public required int Depth { get; init; }
    public TriStateNode<T>? Parent { get; init; }
    public List<TriStateNode<T>> Children { get; } = [];
    public bool HasChildren => Children.Count > 0;

    /// <summary>
    /// 标识该节点是否为纯分组容器（如 API 树中 Type==1 的模块节点）。
    /// 空容器本身不代表可授权叶子权限，既不参与父节点全选统计，也不会单独作为有效权限提交。
    /// </summary>
    public bool IsContainer { get; init; }

    public bool IsEmptyContainer => IsContainer && !HasChildren;
    public bool IsExpanded { get; set; } = true;

    /// <summary>
    /// true = 全选，false = 未选，null = 半选（存在已选子孙但并非全部已选；或节点本身已勾选但子按钮未勾选）。
    /// </summary>
    public bool? CheckState { get; set; } = false;
}

/// <summary>
/// 通用三态级联权限树引擎（供角色分配菜单树、角色分配 API 树共享）：
/// - 回显时仅勾选「叶子节点」，再自底向上推导父节点全选/半选态（防父节点级联误勾未授权兄弟节点）；
/// - 可选 preserveSelectedParentWithoutCheckedChildren：用于菜单树中「菜单已授权但子按钮一个未选」的只读页面回显，避免保存时丢失菜单本身；
/// - 可选 isContainerSelector：用于 API 树识别空模块容器，避免勾选空模块导致提交无效模块 ID 误清空 Casbin 规则；
/// - 勾选/取消时向下级联至全部子孙并向上重算全部祖先；
/// - 提交时导出全选 + 半选祖先 ID 集合（确保后端 /account/menu 组装多级菜单不丢失父分组）。
/// </summary>
public sealed class TriStateCheckTree<T>
{
    private readonly List<TriStateNode<T>> _roots = [];
    private readonly Dictionary<string, TriStateNode<T>> _byKey = new(StringComparer.Ordinal);
    private bool _preserveSelectedParentWithoutCheckedChildren;

    public IReadOnlyList<TriStateNode<T>> Roots => _roots;
    public int TotalNodeCount => _byKey.Count;

    public void Load(
        IEnumerable<T> roots,
        Func<T, string> keySelector,
        Func<T, string> labelSelector,
        Func<T, IEnumerable<T>?> childrenSelector,
        IEnumerable<string>? initiallySelectedIds = null,
        Func<T, string>? secondarySelector = null,
        bool expandAllByDefault = true,
        Func<T, bool>? isContainerSelector = null,
        bool preserveSelectedParentWithoutCheckedChildren = false)
    {
        _roots.Clear();
        _byKey.Clear();
        _preserveSelectedParentWithoutCheckedChildren = preserveSelectedParentWithoutCheckedChildren;

        var selectedSet = (initiallySelectedIds ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim())
            .ToHashSet(StringComparer.Ordinal);

        TriStateNode<T> Build(T item, int depth, TriStateNode<T>? parent)
        {
            var key = keySelector(item);
            var rawChildren = childrenSelector(item)?.ToList() ?? [];
            var isContainer = isContainerSelector?.Invoke(item) ?? false;
            var node = new TriStateNode<T>
            {
                Data = item,
                Key = key,
                Label = labelSelector(item),
                SecondaryText = secondarySelector?.Invoke(item) ?? string.Empty,
                Depth = depth,
                Parent = parent,
                IsContainer = isContainer,
                IsExpanded = expandAllByDefault && rawChildren.Count > 0,
                CheckState = false
            };

            if (!string.IsNullOrEmpty(key))
            {
                _byKey[key] = node;
            }

            foreach (var child in rawChildren)
            {
                node.Children.Add(Build(child, depth + 1, node));
            }

            // 关键：回显依据叶子节点推导；空容器不视为可勾叶子；菜单只读页面可保留父节点半选态
            if (!node.HasChildren)
            {
                node.CheckState = !node.IsContainer && !string.IsNullOrEmpty(key) && selectedSet.Contains(key);
            }
            else
            {
                var computed = ComputeParentState(node);
                if (computed == false
                    && _preserveSelectedParentWithoutCheckedChildren
                    && !node.IsContainer
                    && !string.IsNullOrEmpty(key)
                    && selectedSet.Contains(key))
                {
                    // 节点自身已授权但下级按钮未选：置为半选（null），既不误勾按钮，保存时又保留该菜单权限
                    node.CheckState = null;
                }
                else
                {
                    node.CheckState = computed;
                }
            }

            return node;
        }

        foreach (var root in roots)
        {
            _roots.Add(Build(root, 0, null));
        }
    }

    public bool ToggleCheck(string key)
    {
        if (!_byKey.TryGetValue(key, out var node)) return false;
        if (node.IsEmptyContainer || !HasEffectiveLeaves(node)) return false;
        var next = node.CheckState != true;
        SetCheckState(key, next);
        return true;
    }

    public bool SetCheckState(string key, bool isChecked)
    {
        if (!_byKey.TryGetValue(key, out var node)) return false;
        if (node.IsEmptyContainer || !HasEffectiveLeaves(node)) return false;
        CascadeDown(node, isChecked);
        RecalculateAncestors(node.Parent);
        return true;
    }

    public void SetAllChecked(bool isChecked)
    {
        foreach (var root in _roots)
        {
            if (HasEffectiveLeaves(root))
            {
                CascadeDown(root, isChecked);
            }
            else
            {
                root.CheckState = false;
            }
        }
    }

    public bool ToggleExpand(string key)
    {
        if (!_byKey.TryGetValue(key, out var node) || !node.HasChildren) return false;
        node.IsExpanded = !node.IsExpanded;
        return true;
    }

    public void SetExpandAll(bool expanded)
    {
        void Walk(IEnumerable<TriStateNode<T>> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.HasChildren)
                {
                    n.IsExpanded = expanded;
                    Walk(n.Children);
                }
            }
        }
        Walk(_roots);
    }

    public List<TriStateNode<T>> GetVisibleNodes(string? keyword = null)
    {
        var kw = (keyword ?? string.Empty).Trim();
        var visible = new List<TriStateNode<T>>();

        if (string.IsNullOrEmpty(kw))
        {
            void WalkNormal(IEnumerable<TriStateNode<T>> nodes)
            {
                foreach (var n in nodes)
                {
                    visible.Add(n);
                    if (n.HasChildren && n.IsExpanded)
                    {
                        WalkNormal(n.Children);
                    }
                }
            }
            WalkNormal(_roots);
            return visible;
        }

        // 关键词过滤模式：若节点本身或任一子孙命中，则显示整条路径
        bool MatchesSubtree(TriStateNode<T> node)
        {
            var selfMatch = node.Label.Contains(kw, StringComparison.OrdinalIgnoreCase)
                            || node.SecondaryText.Contains(kw, StringComparison.OrdinalIgnoreCase);
            return selfMatch || node.Children.Any(MatchesSubtree);
        }

        void WalkFiltered(IEnumerable<TriStateNode<T>> nodes)
        {
            foreach (var n in nodes)
            {
                if (!MatchesSubtree(n)) continue;
                visible.Add(n);
                WalkFiltered(n.Children);
            }
        }

        WalkFiltered(_roots);
        return visible;
    }

    /// <summary>
    /// 收集全部全选（true）及半选（null）有效节点 ID，供 POST /role/menus 与 POST /role/apis 提交。
    /// 自动跳过空容器（不含任何有效可授权叶子的容器节点）。
    /// </summary>
    public List<string> GetCheckedAndIndeterminateKeys()
    {
        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        void Walk(IEnumerable<TriStateNode<T>> nodes)
        {
            foreach (var n in nodes)
            {
                if (n.CheckState != false
                    && HasEffectiveLeaves(n)
                    && !string.IsNullOrWhiteSpace(n.Key)
                    && seen.Add(n.Key))
                {
                    result.Add(n.Key);
                }
                if (n.HasChildren)
                {
                    Walk(n.Children);
                }
            }
        }

        Walk(_roots);
        return result;
    }

    public int CountCheckedLeaves()
    {
        var count = 0;
        void Walk(IEnumerable<TriStateNode<T>> nodes)
        {
            foreach (var n in nodes)
            {
                if (!n.HasChildren)
                {
                    if (!n.IsContainer && n.CheckState == true) count++;
                }
                else
                {
                    Walk(n.Children);
                }
            }
        }
        Walk(_roots);
        return count;
    }

    private static bool HasEffectiveLeaves(TriStateNode<T> node)
    {
        if (!node.HasChildren)
        {
            return !node.IsContainer;
        }
        foreach (var child in node.Children)
        {
            if (HasEffectiveLeaves(child)) return true;
        }
        return false;
    }

    private static void CascadeDown(TriStateNode<T> node, bool isChecked)
    {
        if (node.IsEmptyContainer || !HasEffectiveLeaves(node))
        {
            node.CheckState = false;
            return;
        }
        node.CheckState = isChecked;
        foreach (var child in node.Children)
        {
            CascadeDown(child, isChecked);
        }
    }

    private static void RecalculateAncestors(TriStateNode<T>? current)
    {
        while (current is not null)
        {
            current.CheckState = ComputeParentState(current);
            current = current.Parent;
        }
    }

    private static bool? ComputeParentState(TriStateNode<T> node)
    {
        if (!node.HasChildren) return node.IsContainer ? false : node.CheckState;
        var hasEffectiveChild = false;
        var allTrue = true;
        var allFalse = true;
        foreach (var child in node.Children)
        {
            if (!HasEffectiveLeaves(child)) continue;
            hasEffectiveChild = true;
            if (child.CheckState == true)
            {
                allFalse = false;
            }
            else if (child.CheckState == false)
            {
                allTrue = false;
            }
            else
            {
                allTrue = false;
                allFalse = false;
            }
        }
        if (!hasEffectiveChild) return false;
        if (allTrue) return true;
        if (allFalse) return false;
        return null;
    }
}
