using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;
using ToolPie.Services;
using VirtualKey = Windows.System.VirtualKey;

namespace ToolPie.Views;

public sealed partial class SettingsWindow
{
    private TextBox _hotkeyBox = null!;
    private NumberBox _columnsBox = null!;
    private NumberBox _cellMinBox = null!;
    private readonly List<(CheckBox Box, Action<bool> Setter)> _toggles = new();

    private UIElement BuildSettingsTab()
    {
        var panel = new ScrollViewer { Margin = new Thickness(12) };
        var stack = new StackPanel { Spacing = 8 };
        panel.Content = stack;

        // --- 热键 ---
        stack.Children.Add(Section("热键"));
        _hotkeyBox = new TextBox { Text = _cfg.Window.Hotkey.Primary, Width = 240 };
        _hotkeyBox.KeyDown += OnHotkeyKeyDown;
        var hotkeyRow = Row("主唤起键（点击后直接按下组合键即可录入）", _hotkeyBox);
        stack.Children.Add(hotkeyRow);

        // --- 画布 ---
        stack.Children.Add(Section("画布"));
        _columnsBox = new NumberBox { Value = _cfg.Window.Canvas.Columns, Minimum = 1, Maximum = 64 };
        _cellMinBox = new NumberBox { Value = _cfg.Window.Canvas.CellMinSize, Minimum = 20, Maximum = 400 };
        stack.Children.Add(Row("网格列数", _columnsBox));
        stack.Children.Add(Row("格子最小边长", _cellMinBox));

        // --- 外观 ---
        stack.Children.Add(Section("外观"));
        var acrylic = Check("启用毛玻璃（Acrylic）", _cfg.Window.Overlay.Acrylic, v => _cfg.Window.Overlay.Acrylic = v);
        stack.Children.Add(acrylic);

        // --- 交互开关 ---
        stack.Children.Add(Section("交互（全部可配置）"));
        stack.Children.Add(Check("点空白处关闭面板", _cfg.Window.Behavior.CloseOnBlankClick, v => _cfg.Window.Behavior.CloseOnBlankClick = v));
        stack.Children.Add(Check("按 Esc 关闭面板", _cfg.Window.Behavior.CloseOnEscape, v => _cfg.Window.Behavior.CloseOnEscape = v));
        stack.Children.Add(Check("再次按热键关闭面板", _cfg.Window.Behavior.ToggleOnHotkey, v => _cfg.Window.Behavior.ToggleOnHotkey = v));
        stack.Children.Add(Check("失去焦点自动关闭", _cfg.Window.Behavior.CloseOnFocusLost, v => _cfg.Window.Behavior.CloseOnFocusLost = v));
        stack.Children.Add(Check("启动应用后关闭面板", _cfg.Window.Behavior.CloseAfterLaunch, v => _cfg.Window.Behavior.CloseAfterLaunch = v));
        stack.Children.Add(Check("抵抗全屏应用抢占置顶（可能闪烁）", _cfg.Window.Behavior.ResistFullscreenApps, v => _cfg.Window.Behavior.ResistFullscreenApps = v));
        stack.Children.Add(Check("F11 式独占全屏（取消勾选则回到置顶覆盖）", _cfg.Window.Behavior.FullscreenMode == "exclusive",
            v => _cfg.Window.Behavior.FullscreenMode = v ? "exclusive" : "topmost"));
        stack.Children.Add(Check("关闭后尝试把焦点交给新应用", _cfg.Window.Behavior.FocusTargetAfterLaunch, v => _cfg.Window.Behavior.FocusTargetAfterLaunch = v));

        var save = new Button { Content = "保存设置", Margin = new Thickness(0, 12, 0, 0) };
        save.Click += (_, _) => SaveWindowConfig();
        stack.Children.Add(save);

        return panel;
    }

    private static TextBlock Section(string text)
        => new() { Text = text, Margin = new Thickness(0, 12, 0, 0), Opacity = 0.9 };

    private static UIElement Row(string label, FrameworkElement input)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(input, 1);
        grid.Children.Add(input);
        return grid;
    }

    private UIElement Check(string label, bool current, Action<bool> setter)
    {
        var box = new CheckBox { Content = label, IsChecked = current };
        _toggles.Add((box, setter));
        return box;
    }

    private void OnHotkeyKeyDown(object sender, Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e)
    {
        var key = e.Key;
        if (key is VirtualKey.Shift or VirtualKey.Control or VirtualKey.Menu or VirtualKey.LeftWindows or VirtualKey.RightWindows)
            return;

        var parts = new List<string>();
        if (IsDown(VirtualKey.LeftWindows) || IsDown(VirtualKey.RightWindows)) parts.Add("Win");
        if (IsDown(VirtualKey.Control)) parts.Add("Ctrl");
        if (IsDown(VirtualKey.Menu)) parts.Add("Alt");
        if (IsDown(VirtualKey.Shift)) parts.Add("Shift");
        parts.Add(key.ToString());

        _hotkeyBox.Text = string.Join("+", parts);
        e.Handled = true;
    }

    private static bool IsDown(VirtualKey key)
        => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    private void SaveWindowConfig()
    {
        _cfg.Window.Hotkey.Primary = _HotkeyText();
        _cfg.Window.Canvas.Columns = (int)_columnsBox.Value;
        _cfg.Window.Canvas.CellMinSize = (int)_cellMinBox.Value;

        foreach (var (box, setter) in _toggles)
            setter(box.IsChecked ?? false);

        ConfigService.WriteAtomic(ConfigService.WindowFile, _cfg.Window,
            "// ToolPie 窗口与交互配置（支持 // 注释，保存后自动生效）");

        SetStatus("设置已保存到 window.json（热键需重新注册，见下方说明）");
        ConfigSaved?.Invoke();
    }

    private string _HotkeyText() => _hotkeyBox.Text;
}
