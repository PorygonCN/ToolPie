using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using ToolPie.Config;
using ToolPie.Services;
using WinRT.Interop;

namespace ToolPie.Views;

public sealed partial class SettingsWindow
{
    private ListView _appList = null!;

    private UIElement BuildAppsTab()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        _appList = new ListView
        {
            SelectionMode = ListViewSelectionMode.Single,
            Margin = new Thickness(12),
            ItemsSource = _cfg.Apps.Apps,
            DisplayMemberPath = "Name",
        };
        _appList.AllowDrop = true;
        _appList.DragOver += OnAppsDragOver;
        _appList.Drop += OnAppsDrop;

        var buttons = new StackPanel { Margin = new Thickness(12), Width = 180 };
        var add = new Button { Content = "选择可执行文件" };
        var remove = new Button { Content = "移除选中" };
        var tip = new TextBlock
        {
            Text = "添加/移除即时生效，右下角「保存」时写入 toolpie.json",
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
        };

        add.Click += async (_, _) =>
        {
            try
            {
                await PickAndAddAppAsync();
            }
            catch (Exception ex)
            {
                Log.Write("pick app failed: " + ex);
                SetStatus("选择文件失败：" + ex.Message);
            }
        };
        remove.Click += (_, _) =>
        {
            if (_appList.SelectedItem is AppEntry entry)
            {
                _cfg.Apps.Apps.Remove(entry);
                RefreshAppList();
                SetStatus("已移除（未保存）");
            }
        };

        foreach (var c in new FrameworkElement[] { add, remove, tip })
        {
            c.Margin = new Thickness(0, 0, 0, 8);
            buttons.Children.Add(c);
        }

        Grid.SetColumn(_appList, 0);
        Grid.SetColumn(buttons, 1);
        grid.Children.Add(_appList);
        grid.Children.Add(buttons);

        var hint = new TextBlock
        {
            Text = "",
            Margin = new Thickness(12, 0, 12, 12),
            Opacity = 0.7,
        };

        var wrapper = new Grid();
        wrapper.RowDefinitions.Add(new RowDefinition());
        wrapper.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(grid, 0);
        Grid.SetRow(hint, 1);
        wrapper.Children.Add(grid);
        wrapper.Children.Add(hint);

        return wrapper;
    }

    /// <summary>刷新列表。可在任意线程调用（非 UI 线程自动排回 UI 线程执行）。</summary>
    private void RefreshAppList()
    {
        if (_uiQueue != null && !_uiQueue.HasThreadAccess)
        {
            _uiQueue.TryEnqueue(RefreshAppList);
            return;
        }
        _appList.ItemsSource = null;
        _appList.ItemsSource = _cfg.Apps.Apps;
    }

    private void OnAppsDragOver(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        e.AcceptedOperation = Windows.ApplicationModel.DataTransfer.DataPackageOperation.Copy;
    }

    private async void OnAppsDrop(object sender, Microsoft.UI.Xaml.DragEventArgs e)
    {
        try
        {
            await DropAppsAsync(e);
        }
        catch (Exception ex)
        {
            Log.Write("app drop failed: " + ex);
            SetStatus("拖入失败：" + ex.Message);
        }
    }

    private async Task DropAppsAsync(Microsoft.UI.Xaml.DragEventArgs e)
    {
        var added = 0;
        if (e.DataView.Contains("FileDrop"))
        {
            var items = await e.DataView.GetStorageItemsAsync();
            foreach (var item in items)
            {
                if (AddAppFromPath(item.Path)) added++;
            }
        }
        else
        {
            return;
        }

        RefreshAppList();
        SetStatus($"已拖入 {added} 个（未保存）");
    }

    private async Task PickAndAddAppAsync()
    {
        var picker = new Windows.Storage.Pickers.FileOpenPicker();
        picker.FileTypeFilter.Add(".exe");
        picker.FileTypeFilter.Add(".lnk");
        InitializeWithWindow.Initialize(picker, _hwnd);

        var file = await picker.PickSingleFileAsync();
        if (file != null && AddAppFromPath(file.Path))
        {
            RefreshAppList();
            SetStatus("已添加（未保存）");
        }
    }

    private bool AddAppFromPath(string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return false;

        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext != ".exe" && ext != ".lnk") return false;

        if (_cfg.Apps.Apps.Any(a => a.Path == path)) return false;

        _cfg.Apps.Apps.Add(new AppEntry
        {
            Id = "app" + Guid.NewGuid().ToString("N")[..4],
            Name = Path.GetFileNameWithoutExtension(path),
            Path = path,
        });

        return true;
    }
}
