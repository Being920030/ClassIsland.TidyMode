using System;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using ClassIsland.Core.Abstractions.Controls;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Enums.SettingsWindow;
using ClassIsland.TidyMode.Models;
using ClassIsland.TidyMode.Services;

namespace ClassIsland.TidyMode.Views;

/// <summary>
/// 插件设置页：一个开关 + 一份「岛上保留哪些组件」的清单。
/// </summary>
[SettingsPageInfo("classisland.tidymode.settings", "整洁模式", "\ue751", "\ue751", SettingsPageCategory.External)]
public class TidyModeSettingsPage : SettingsPageBase
{
    private static readonly IBrush Divider = new SolidColorBrush(Color.Parse("#22808080"));

    private readonly StackPanel _listPanel = new() { Spacing = 0 };
    private readonly TextBlock _status = new()
    {
        FontSize = 12,
        Opacity = 0.62,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 0)
    };

    private readonly TextBlock _listHint = new()
    {
        FontSize = 12,
        Opacity = 0.62,
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 2, 0, 8)
    };

    private readonly ToggleSwitch _enableToggle;
    private readonly ToggleSwitch _trayToggle;
    private readonly ToggleSwitch _silenceToggle;
    private readonly ToggleSwitch _videoToggle;
    private readonly ComboBox _videoTriggerBox;
    private readonly ComboBox _videoActionBox;

    private bool _loading;
    private TidyModeService? _service;

    public TidyModeSettingsPage()
    {
        _service = TidyModeService.Instance;
        _loading = true;

        var root = new StackPanel
        {
            Spacing = 0,
            Margin = new Thickness(20, 14, 0, 24),
            MaxWidth = 900,
            HorizontalAlignment = HorizontalAlignment.Left
        };

        root.Children.Add(new TextBlock
        {
            Text = "整洁模式",
            FontSize = 24,
            FontWeight = FontWeight.SemiBold
        });

        root.Children.Add(new TextBlock
        {
            Text = "让岛上只留日期、时间和课程表。打开后主界面只显示勾选的组件，其余就地收起；不会新建布局，也不会改写你的布局文件，关掉立刻全部放回来。",
            FontSize = 13,
            Opacity = 0.7,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 8)
        });

        root.Children.Add(SectionTitle("开关"));

        _enableToggle = new ToggleSwitch
        {
            IsChecked = _service?.IsTidyActive == true,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        _enableToggle.IsCheckedChanged += (_, _) => ApplyEnable(_enableToggle.IsChecked == true);

        _trayToggle = new ToggleSwitch
        {
            IsChecked = _service?.TrayMenuItem ?? true,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        _trayToggle.IsCheckedChanged += (_, _) =>
        {
            if (_loading || _service == null)
            {
                return;
            }

            _service.TrayMenuItem = _trayToggle.IsChecked == true;
        };

        root.Children.Add(Row("启用整洁模式",
            "立刻让主界面只剩勾选的组件；关掉就全部放回来。开关状态会记住，下次启动自动生效。",
            _enableToggle));

        _silenceToggle = new ToggleSwitch
        {
            IsChecked = _service?.SilenceNotifications ?? true,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        _silenceToggle.IsCheckedChanged += (_, _) =>
        {
            if (_loading || _service == null)
            {
                return;
            }

            _service.SilenceNotifications = _silenceToggle.IsChecked == true;
            _status.Text = _service.StatusText();
        };

        root.Children.Add(Row("整洁模式下不弹提醒",
            "上课、下课、课前准备的提醒，连同遮罩和音效一起不弹。插件会记住你原本的提醒开关，关掉整洁模式立刻回到原样；即使开整洁模式时直接关机，下次启动也会自动对回来。",
            _silenceToggle));

        root.Children.Add(Row("在托盘菜单里放一个开关",
            "右键任务栏里的 ClassIsland 图标 →「更多选项」→「整洁模式」，一点就切，不用每次翻设置。",
            _trayToggle));

        root.Children.Add(_status);

        root.Children.Add(SectionTitle("看视频时"));

        _videoToggle = new ToggleSwitch
        {
            IsChecked = _service?.VideoAutoEnabled ?? true,
            OnContent = null,
            OffContent = null,
            VerticalAlignment = VerticalAlignment.Center,
            MinWidth = 0
        };
        _videoToggle.IsCheckedChanged += (_, _) =>
        {
            if (_loading || _service == null)
            {
                return;
            }

            _service.VideoAutoEnabled = _videoToggle.IsChecked == true;
            _status.Text = _service.StatusText();
        };

        root.Children.Add(Row("全屏看视频时自动让开",
            "前台有窗口铺满整个屏幕时自动让开，退出全屏就回来。全屏视频、全屏网页播放器、全屏课件都算；判定只看窗口有没有盖满屏幕，不去读你在看什么。",
            _videoToggle));

        _videoTriggerBox = new ComboBox
        {
            ItemsSource = new[] { "只看全屏窗口", "只要有程序在出声", "全屏或有声音" },
            SelectedIndex = (int)(_service?.VideoTrigger ?? VideoTrigger.FullscreenOrSound),
            MinWidth = 150,
            VerticalAlignment = VerticalAlignment.Center
        };
        _videoTriggerBox.SelectionChanged += (_, _) =>
        {
            if (_loading || _service == null)
            {
                return;
            }

            _service.VideoTrigger = (VideoTrigger)Math.Clamp(_videoTriggerBox.SelectedIndex, 0, 2);
            _status.Text = _service.StatusText();
        };

        root.Children.Add(Row("什么情况算在放视频",
            "只看全屏窗口：最稳、零误报。只要有程序在出声：窗口化播放也能认出来，按 Windows 音频会话加扬声器电平判定，纯听歌软件和系统提示音都不算。全屏或有声音：两者任一就触发。",
            _videoTriggerBox));

        _videoActionBox = new ComboBox
        {
            ItemsSource = new[] { "打开整洁模式", "隐藏整个主界面" },
            SelectedIndex = _service?.VideoAction == VideoAutoAction.HideWindow ? 1 : 0,
            MinWidth = 150,
            VerticalAlignment = VerticalAlignment.Center
        };
        _videoActionBox.SelectionChanged += (_, _) =>
        {
            if (_loading || _service == null)
            {
                return;
            }

            _service.VideoAction = _videoActionBox.SelectedIndex == 1
                ? VideoAutoAction.HideWindow
                : VideoAutoAction.Tidy;
            _status.Text = _service.StatusText();
        };

        root.Children.Add(Row("让开的方式",
            "打开整洁模式：岛上只留日期、时间、课程表，提醒按上面的静音设置走。隐藏整个主界面：一个组件都不留，全屏结束再原样出现。",
            _videoActionBox));

        root.Children.Add(SectionTitle("岛上保留"));

        root.Children.Add(_listHint);
        root.Children.Add(new Border
        {
            Background = new SolidColorBrush(Color.Parse("#0F808080")),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(14, 4, 14, 4),
            Child = _listPanel
        });

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            Margin = new Thickness(0, 14, 0, 0)
        };

        var resetButton = new Button { Content = "只留日期、时间、课程表", Padding = new Thickness(16, 6) };
        resetButton.Click += (_, _) =>
        {
            if (_service == null)
            {
                _loading = true;
                RefreshAll();
                return;
            }

            _service.ResetKeepToDefaults();
            _status.Text = "已按日期、时间、课程表重新勾选。";
            _loading = true;
            RefreshAll();
        };

        var refreshButton = new Button { Content = "刷新组件清单", Padding = new Thickness(16, 6) };
        refreshButton.Click += (_, _) =>
        {
            _loading = true;
            RefreshAll();
            _status.Text = "已按主界面当前组件刷新清单。";
        };

        buttonRow.Children.Add(resetButton);
        buttonRow.Children.Add(refreshButton);
        root.Children.Add(buttonRow);

        root.Children.Add(new TextBlock
        {
            Text = "改勾选时如果整洁模式开着，主界面会立刻按新勾选重画一次。想保留某个第三方日期组件（比如「日期显示（ATI）」），在这里勾上就行。",
            FontSize = 12,
            Opacity = 0.62,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0)
        });

        Content = new ScrollViewer
        {
            Content = root,
            HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled
        };

        _loading = true;
        RefreshAll();
    }

    private void ApplyEnable(bool want)
    {
        if (_loading || _service == null)
        {
            return;
        }

        string message;
        var ok = want ? _service.Enable(out message) : _service.Disable(out message);
        var actual = _service.IsTidyActive;

        _loading = true;
        _enableToggle.IsChecked = actual;
        RefreshAll();
        _status.Text = ok ? message : "没切成：" + message;
    }

    private void RefreshAll()
    {
        if (_service == null)
        {
            _service = TidyModeService.Instance;
        }

        _loading = true;
        if (_service != null)
        {
            _enableToggle.IsChecked = _service.IsTidyActive;
            _trayToggle.IsChecked = _service.TrayMenuItem;
            _silenceToggle.IsChecked = _service.SilenceNotifications;
            _videoToggle.IsChecked = _service.VideoAutoEnabled;
            _videoTriggerBox.SelectedIndex = (int)_service.VideoTrigger;
            _videoActionBox.SelectedIndex = _service.VideoAction == VideoAutoAction.HideWindow ? 1 : 0;
        }

        _status.Text = _service?.StatusText() ?? "插件还没启动完，稍等再试。";

        _listPanel.Children.Clear();
        if (_service == null)
        {
            _listHint.Text = "插件还没启动完，稍等再试。";
            _loading = false;
            return;
        }

        var components = _service.ListComponents();
        if (components.Count == 0)
        {
            _listHint.Text = "主界面上还没读到组件，稍等几秒再点「刷新组件清单」。";
            _loading = false;
            return;
        }

        _listHint.Text = "勾谁岛上就留谁，其余全部收起。日期、时间、课程表已经按特征自动勾好了。";

        foreach (var component in components)
        {
            var check = new CheckBox
            {
                IsChecked = _service.IsKept(component.Id),
                VerticalAlignment = VerticalAlignment.Center,
                MinWidth = 0
            };

            check.IsCheckedChanged += (_, _) =>
            {
                if (_loading || _service == null)
                {
                    return;
                }

                _service.SetKept(component.Id, check.IsChecked == true);
                _status.Text = _service.StatusText();
            };

            var line = component.IsContainer
                ? $"第 {component.LineNumber} 行 · 容器（按内部组件决定去留）"
                : $"第 {component.LineNumber} 行";
            _listPanel.Children.Add(Row(component.Name, line, check));
        }

        _loading = false;
    }

    private static TextBlock SectionTitle(string text) => new()
    {
        Text = text,
        FontSize = 17,
        FontWeight = FontWeight.SemiBold,
        Margin = new Thickness(0, 20, 0, 4)
    };

    private static Border Row(string title, string description, Control right)
    {
        var left = new StackPanel
        {
            Spacing = 3,
            VerticalAlignment = VerticalAlignment.Center
        };
        left.Children.Add(new TextBlock { Text = title, FontSize = 15 });
        left.Children.Add(new TextBlock
        {
            Text = description,
            FontSize = 12,
            Opacity = 0.62,
            TextWrapping = TextWrapping.Wrap
        });

        right.VerticalAlignment = VerticalAlignment.Center;
        right.Margin = new Thickness(16, 0, 0, 0);

        var grid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto")
        };
        Grid.SetColumn(left, 0);
        Grid.SetColumn(right, 1);
        grid.Children.Add(left);
        grid.Children.Add(right);

        return new Border
        {
            Child = grid,
            Padding = new Thickness(0, 12),
            BorderThickness = new Thickness(0, 0, 0, 1),
            BorderBrush = Divider
        };
    }
}
