using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;

namespace ToolPie.Services;

/// <summary>可视化树查找辅助。</summary>
public static class VisualTree
{
    /// <summary>从 d 起沿可视化树向上找第一个 T 类型祖先（含自身）。</summary>
    public static T? FindParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }
}
