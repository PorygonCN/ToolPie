using System;
using System.Diagnostics;
using System.IO;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Core.Layout;
using ToolPie.Services;
using Windows.Graphics;
using WinRT.Interop;

namespace ToolPie.Views;

/// <summary>普通设置窗口：布局可视化编辑 / 参数设置，右侧常驻与 overlay 同构的实时预览。</summary>
public sealed partial class SettingsWindow : Window
{
    private readonly ConfigService _cfg;
    private readonly CanvasHost _preview;
    private readonly TextBlock _status = new() { Margin = new Thickness(12, 6, 12, 10) };
    private readonly IntPtr _hwnd;
    private readonly DispatcherQueue _uiQueue;

    private readonly UIElement _layoutPage;
    private readonly UIElement _settingsPage;
    private ContentControl _contentHost = null!;

    public event Action? ConfigSaved;
    public event Action? ConfigDismissed;

    public SettingsWindow(ConfigService cfg)
    {
        _cfg = cfg;
        _uiQueue = DispatcherQueue.GetForCurrentThread();
        Title = "ToolPie 设置";
        var iconPath = Path.Combine(AppContext.BaseDirectory, "icons", "app.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        _hwnd = WindowNative.GetWindowHandle(this);

        // 预览与 overlay 共用同一渲染组件：同列数格子等比缩小，点击 / 拖放走编辑模式
        _preview = new CanvasHost(
            _cfg.Window, _cfg.Apps, _cfg.Canvas.Widgets,
            persist: null, editMode: true, widgetClicked: OpenWidgetEditor, backgroundFloor: 0.5);
        _preview.Edited += () => SetStatus("布局已改动（尚未保存）");
        _preview.StatusNotified += msg => SetStatus(msg);

        // 页面只构建一次，切换菜单时换 Content，保留各自的编辑状态
        _layoutPage = BuildLayoutTab();
        _settingsPage = BuildSettingsTab();

        _contentHost = new ContentControl { Content = _layoutPage };

        // 仿 Windows Terminal：左侧圆角导航卡片 + 中间内容卡片，右侧常驻预览
        var menu = new ListView
        {
            Width = 180,
            Background = null,
            ItemsSource = new[] { "布局", "设置" },
            SelectedIndex = 0,
        };
        menu.SelectionChanged += (_, e) =>
        {
            _contentHost.Content = menu.SelectedIndex switch
            {
                0 => _layoutPage,
                _ => _settingsPage,
            };
        };

        var navCard = new Border
        {
            Child = menu,
            Background = UiColor.Brush("#2B2B2B", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 11, 14),
            Padding = new Thickness(6, 8, 6, 8),
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        var contentCard = new Border
        {
            Child = _contentHost,
            Background = UiColor.Brush("#262626", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 11, 14),
            Padding = new Thickness(12),
        };

        // 右侧常驻预览：与左侧设置区对半分配宽度，高随窗口，CanvasHost 按实际
        // 可用宽高重算格子度量，实现与 overlay 完全一致的等比缩放，切换菜单页不消失
        var previewCard = new Border
        {
            Background = UiColor.Brush("#262626", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(0, 0, 14, 14),
            Padding = new Thickness(10),
            MinWidth = 300,
        };
        previewCard.Child = BuildPreviewColumn();

        var body = new Grid();
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });                       // 左列：大分组菜单
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 左半：设置明细
        body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // 右半：预览
        Grid.SetColumn(navCard, 0);
        Grid.SetColumn(contentCard, 1);
        Grid.SetColumn(previewCard, 2);
        body.Children.Add(navCard);
        body.Children.Add(contentCard);
        body.Children.Add(previewCard);

        // 顶部标题行：说明文字
        var header = new Grid { Margin = new Thickness(14, 12, 14, 10) };
        var hint = new TextBlock
        {
            Text = "改动保存后立即生效：下次唤出时会刷新；面板正在显示时也会即时重绘。",
            VerticalAlignment = VerticalAlignment.Center,
            Opacity = 0.8,
        };
        header.Children.Add(hint);

        // 底部操作栏卡片：左侧状态文本，右侧固定的 取消/保存
        var cancel = new Button { Content = "取消" };
        var save = new Button
        {
            Content = "保存",
            Style = (Style)Application.Current.Resources["AccentButtonStyle"],
        };
        cancel.Click += (_, _) => CancelAll();
        save.Click += (_, _) => SaveAll();

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
        };
        actions.Children.Add(cancel);
        actions.Children.Add(save);

        // 操作栏最左侧：打开配置文件（三合一 toolpie.json）
        var openJson = new Button { Content = "打开 JSON", Margin = new Thickness(0, 0, 14, 0) };
        openJson.Click += (_, _) => OpenJsonFile();

        var footerBar = new Grid();
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footerBar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(openJson, 0);
        Grid.SetColumn(_status, 1);
        Grid.SetColumn(actions, 2);
        footerBar.Children.Add(openJson);
        footerBar.Children.Add(_status);
        footerBar.Children.Add(actions);

        var footer = new Border
        {
            Child = footerBar,
            Background = UiColor.Brush("#2B2B2B", 1),
            CornerRadius = new CornerRadius(8),
            Margin = new Thickness(14, 0, 14, 14),
            Padding = new Thickness(14, 8, 14, 8),
        };

        var root = new Grid { Background = UiColor.Brush("#1C1C1C", 1) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(header, 0);
        Grid.SetRow(body, 1);
        Grid.SetRow(footer, 2);
        root.Children.Add(header);
        root.Children.Add(body);
        root.Children.Add(footer);

        Content = root;
        AppWindow.Resize(new SizeInt32(1420, 820));
        Activate();
    }

    /// <summary>右侧常驻预览列：标题 + 新建按钮 + 与 overlay 同构的 CanvasHost。</summary>
    private UIElement BuildPreviewColumn()
    {
        var head = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 2, 10) };
        var title = new TextBlock
        {
            Text = "实时预览（与面板一致）",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var add = new Button
        {
            Content = "＋ 新建程序框",
            Margin = new Thickness(0, 0, 0, 0),
            Padding = new Thickness(10, 4, 10, 4),
        };
        add.Click += (_, _) => { _preview.AddWidget(); SetStatus("已新建程序框，记得保存"); };
        head.Children.Add(title);
        head.Children.Add(add);

        // 预览占满余下高度，尺寸变化时 CanvasHost 自动重算格子等比缩放
        var column = new Grid();
        column.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        column.RowDefinitions.Add(new RowDefinition());
        Grid.SetRow(head, 0);
        Grid.SetRow(_preview, 1);
        column.Children.Add(head);
        column.Children.Add(_preview);

        var hint = new TextBlock
        {
            Text = "提示：把 exe / 快捷方式直接拖到某个程序框上即可装入；点击程序框可编辑应用列表。",
            TextWrapping = TextWrapping.Wrap,
            FontSize = 11,
            Opacity = 0.55,
            Margin = new Thickness(2, 8, 2, 0),
        };
        var result = new Grid();
        result.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        result.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(column, 0);
        Grid.SetRow(hint, 1);
        result.Children.Add(column);
        result.Children.Add(hint);
        return result;
    }

    /// <summary>点击预览中的程序框：弹出该框的编辑对话框（增删程序、提示尺寸）。</summary>
    private void OpenWidgetEditor(WidgetInstance widget)
    {
        try
        {
            var dlg = new WidgetEditorDialog(Content.XamlRoot, _hwnd, _uiQueue, _cfg.Apps, _cfg.Window.Widget, widget);
            dlg.Committed += () =>
            {
                _preview.Render();
                SetStatus($"程序框「{widget.Id}」已更新（保存后生效）");
            };
            _ = dlg.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Write("open widget editor failed: " + ex);
            SetStatus("打开程序框编辑失败：" + ex.Message);
        }
    }

    /// <summary>右下角「保存」：设置页控件 + 应用库 + 画布布局全部写入单个 toolpie.json。</summary>
    private void SaveAll()
    {
        try
        {
            SaveWindowConfig();                                                     // 收集设置页控件 → 内存
            ConfigService.SaveAll(_cfg.Window, _cfg.Apps, _cfg.Canvas);             // 三合一落盘
            var issues = LayoutValidator.Validate(_cfg.Canvas.Widgets, _cfg.Window.Widget, _cfg.Apps);
            if (issues.Count == 0)
            {
                SetStatus("已全部保存到 toolpie.json（正在显示的面板即时刷新）");
            }
            else
            {
                Log.Write("layout check: " + string.Join("；", issues));
                SetStatus($"已保存，但有 {issues.Count} 处布局异常（详见弹窗）");
                _ = new ContentDialog
                {
                    XamlRoot = Content.XamlRoot,
                    Title = $"布局有 {issues.Count} 处异常",
                    Content = new ScrollViewer
                    {
                        MaxHeight = 320,
                        Content = new TextBlock
                        {
                            Text = "· " + string.Join("\n· ", issues),
                            TextWrapping = TextWrapping.Wrap,
                        },
                    },
                    CloseButtonText = "知道了",
                }.ShowAsync();
            }
            ConfigSaved?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Write("save all failed: " + ex);
            SetStatus("保存失败：" + ex.Message);
        }
    }

    /// <summary>用系统默认编辑器打开配置文件（不存在则先落盘默认值）。</summary>
    private void OpenJsonFile()
    {
        try
        {
            if (!File.Exists(ConfigService.ConfigFile))
                ConfigService.SaveAll(_cfg.Window, _cfg.Apps, _cfg.Canvas);
            Process.Start(new ProcessStartInfo(ConfigService.ConfigFile) { UseShellExecute = true });
            SetStatus("已用默认程序打开 toolpie.json");
        }
        catch (Exception ex)
        {
            Log.Write("open json failed: " + ex.Message);
            SetStatus("打开 JSON 失败：" + ex.Message);
        }
    }

    /// <summary>右下角「取消」：放弃全部内存改动（从盘重读），确保再唤出的面板还是 json 里的样子。</summary>
    private void CancelAll()
    {
        _cfg.Reload();
        ConfigDismissed?.Invoke();
        Close();
    }

    private UIElement BuildLayoutTab()
    {
        var panel = new StackPanel { Spacing = 14, Margin = new Thickness(6, 4, 6, 4) };

        var card = new Border
        {
            Background = UiColor.Brush("#1E1E1E", 1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 12, 14, 12),
        };
        var tips = new StackPanel { Spacing = 8 };
        tips.Children.Add(new TextBlock
        {
            Text = "布局操作",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            FontSize = 15,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 右侧预览就是面板的等比缩小版：拖动程序框可换位，长按拖动可排序",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 把 exe 或快捷方式直接拖到某个程序框上，即可装入该框",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 点击程序框弹出编辑窗：增删该框的应用、调整尺寸说明",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        tips.Children.Add(new TextBlock
        {
            Text = "· 以上改动都要点右下角「保存」才会写入 toolpie.json",
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.75,
        });
        card.Child = tips;

        panel.Children.Add(card);
        return panel;
    }

    

    /// <summary>
    /// 状态栏提示。非 UI 线程调用（如 FileOpenPicker 的 await 完成回调）会自动排回 UI 线程，
    /// 避免 RPC_E_WRONG_THREAD(0x8001010E) 闪退。
    /// </summary>
    private void SetStatus(string text)
    {
        if (_uiQueue != null && !_uiQueue.HasThreadAccess)
        {
            _uiQueue.TryEnqueue(() => SetStatus(text));
            return;
        }
        _status.Text = text;
    }
}
