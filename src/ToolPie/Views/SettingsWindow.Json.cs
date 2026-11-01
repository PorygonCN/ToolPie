using System;
using System.IO;
using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using ToolPie.Config;
using ToolPie.Services;

namespace ToolPie.Views;

public sealed partial class SettingsWindow
{
    private ComboBox _jsonPicker = null!;
    private TextBox _jsonBox = null!;
    private readonly TextBlock _jsonError = new() { Margin = new Thickness(12, 0, 12, 12) };
    private string _currentJsonFile = ConfigService.WindowFile;

    private static readonly JsonSerializerOptions JsonRead = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    private UIElement BuildJsonTab()
    {
        var grid = new Grid();
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition());
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        _jsonPicker = new ComboBox { MinWidth = 140 };
        _jsonPicker.Items.Add(Path.GetFileName(ConfigService.WindowFile));
        _jsonPicker.Items.Add(Path.GetFileName(ConfigService.AppsFile));
        _jsonPicker.Items.Add(Path.GetFileName(ConfigService.CanvasFile));
        _jsonPicker.SelectedIndex = 0;
        _jsonPicker.SelectionChanged += (_, _) => LoadJson();

        var load = new Button { Content = "重新加载" };
        var save = new Button { Content = "保存并校验" };
        load.Click += (_, _) => LoadJson();
        save.Click += (_, _) => SaveJson();

        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12) };
        foreach (var b in new FrameworkElement[] { _jsonPicker, load, save })
        {
            b.Margin = new Thickness(0, 0, 8, 0);
            bar.Children.Add(b);
        }

        Grid.SetRow(bar, 0);
        grid.Children.Add(bar);

        _jsonBox = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.NoWrap,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Margin = new Thickness(12, 0, 12, 8),
        };
        Grid.SetRow(_jsonBox, 1);
        grid.Children.Add(_jsonBox);

        Grid.SetRow(_jsonError, 2);
        grid.Children.Add(_jsonError);

        LoadJson();
        return grid;
    }

    private void LoadJson()
    {
        var name = _jsonPicker.SelectedItem?.ToString() ?? "window.json";
        _currentJsonFile = name.Contains("apps") ? ConfigService.AppsFile
                         : name.Contains("canvas") ? ConfigService.CanvasFile
                         : ConfigService.WindowFile;

        _jsonBox.Text = File.Exists(_currentJsonFile) ? File.ReadAllText(_currentJsonFile) : "";
        _jsonError.Text = "";
    }

    private void SaveJson()
    {
        if (!Validate()) return;

        var tmp = _currentJsonFile + ".tmp";
        File.WriteAllText(tmp, _jsonBox.Text);
        File.Move(tmp, _currentJsonFile, true);

        _jsonError.Text = "";
        SetStatus(Path.GetFileName(_currentJsonFile) + " 已保存");
        ConfigSaved?.Invoke();
    }

    private bool Validate()
    {
        try
        {
            if (_currentJsonFile == ConfigService.AppsFile)
                JsonSerializer.Deserialize<AppsConfig>(_jsonBox.Text, JsonRead);
            else if (_currentJsonFile == ConfigService.CanvasFile)
                JsonSerializer.Deserialize<CanvasFile>(_jsonBox.Text, JsonRead);
            else
                JsonSerializer.Deserialize<WindowConfig>(_jsonBox.Text, JsonRead);
            return true;
        }
        catch (JsonException ex)
        {
            _jsonError.Text = "JSON 无效：" + ex.Message;
            SetStatus("JSON 无效，未写入");
            return false;
        }
    }
}
