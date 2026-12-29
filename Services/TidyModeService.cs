using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Threading;
using Avalonia.VisualTree;
using ClassIsland.Core;
using ClassIsland.Core.Abstractions.Services;
using ClassIsland.Core.Controls;
using ClassIsland.Core.Models.Components;
using ClassIsland.Shared;
using ClassIsland.TidyMode.Models;
using Microsoft.Extensions.Hosting;

namespace ClassIsland.TidyMode.Services;

/// <summary>
/// 整洁模式：让主界面只显示勾选的组件（默认日期、时间、课程表）。
/// 做法是运行时把组件逐个收起，用 ClassIsland 自己的组件隐藏状态，不新建布局、
/// 不改写任何布局文件，关掉就把所有组件原样放回来。
/// </summary>
public sealed class TidyModeService : IHostedService
{
    private static readonly string[] DefaultKeepGuids =
    {
        "df3f8295-21f6-482e-bada-fa0e5f14bb66", // 日期
        "9e1af71d-8f77-4b21-a342-448787104dd9", // 时钟
        "1db2017d-e374-4bc6-9d57-0b4adf03a6b8"  // 课程表
    };

    // 名字里带这些词的一律当日期 / 时间 / 课表，第三方日期组件也能自动选中
    private static readonly string[] DefaultKeepKeywords = { "日期", "时间", "时钟", "课程表", "课表" };

    public static TidyModeService? Instance { get; private set; }

    private readonly IComponentsService _components;
    private readonly TidySettings _settings;
    private readonly NotificationGate _notifications = new();

    // 只记我们自己收起来的组件，关掉时也只放回这些，别去动组件自己的显示逻辑。
    // 要连"原来是否可见"一起记：ClassIsland 会在隐藏期间把 IsVisibleInternal=false 写进组件模型，
    // 只把 IsVisibleInternal 改回 true 是放不回来的。
    private readonly Dictionary<ComponentPresenter, PresenterSnapshot> _hidden = new();

    private readonly record struct PresenterSnapshot(bool Internal, bool Model);

    private DispatcherTimer? _ticker;
    private DispatcherTimer? _trayTimer;
    private DispatcherTimer? _videoTimer;
    private NativeMenuItem? _trayItem;
    private DateTime _trayStarted = DateTime.MinValue;
    private bool _active;
    private bool _reported;
    private bool _notificationLogged;
    private bool _videoAutoOn;
    private string _videoAutoMode = "";
    private bool _videoSuppressed;
    private int _soundStreak;

    /// <summary>开关状态变化时触发，设置页用它刷新界面。</summary>
    public event EventHandler? StateChanged;

    public TidyModeService(IComponentsService components, TidySettings settings)
    {
        _components = components;
        _settings = settings;
        Instance = this;
    }

    public TidySettings Settings => _settings;

    public bool IsTidyActive => _active;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        Dispatcher.UIThread.Post(() =>
        {
            try
            {
                _trayStarted = DateTime.Now;

                _ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
                _ticker.Tick += (_, _) => Tick();
                _ticker.Start();

                _trayTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
                _trayTimer.Tick += (_, _) => TryAddTrayItem();
                _trayTimer.Start();

                _videoTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _videoTimer.Tick += (_, _) => VideoTick();
                _videoTimer.Start();

                if (_settings.Enabled)
                {
                    _active = true;
                    PluginLog.Write("启动检查：恢复整洁模式。");
                    RaiseState();
                }

                // 上次开着整洁模式被直接关掉的话，提醒还停在我们关掉的状态，这里按原值对上
                ApplyNotificationState();
            }
            catch (Exception ex)
            {
                PluginLog.Write("整洁模式启动失败：" + ex.Message);
            }
        });

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _ticker?.Stop();
        _trayTimer?.Stop();
        _videoTimer?.Stop();
        return Task.CompletedTask;
    }

    /// <summary>打开整洁模式。</summary>
    public bool Enable(out string message) => SetTidy(true, false, out message);

    /// <summary>关掉整洁模式，岛上的组件全部放回来。</summary>
    public bool Disable(out string message) => SetTidy(false, false, out message);

    private bool SetTidy(bool enable, bool byVideo, out string message)
    {
        message = "";
        try
        {
            if (!byVideo)
            {
                // 用户自己动过开关，就别再替他"自动"改回去了；这一场全屏也不再自动插手
                _videoAutoOn = false;
                _videoAutoMode = "";
                _videoSuppressed = true;
            }

            _settings.Enabled = enable;
            _settings.Save();

            if (enable)
            {
                _active = true;
                ApplyNotificationState();

                var kept = ApplyNow();
                message = kept < 0
                    ? "已打开整洁模式，主界面出来后就只剩勾选的组件。"
                    : $"已打开整洁模式，岛上留下 {kept} 个组件。";
            }
            else
            {
                _active = false;
                ApplyNotificationState();
                Restore();

                message = "已关掉整洁模式，岛上的组件都回来了。";
            }

            PluginLog.Write(message);
            SyncTrayCheck();
            RaiseState();
            return true;
        }
        catch (Exception ex)
        {
            message = (enable ? "打开整洁模式失败：" : "关掉整洁模式失败：") + ex.Message;
            PluginLog.Write(message);
            return false;
        }
    }

    /// <summary>勾选变化后立刻重画一次。</summary>
    public void Reapply()
    {
        if (_active)
        {
            ApplyNow();
        }
    }

    /// <summary>列出主界面上的组件，供设置页勾选。</summary>
    public List<TidyComponent> ListComponents()
    {
        var result = new List<TidyComponent>();
        try
        {
            var lines = _components.CurrentComponents.Lines;
            for (var i = 0; i < lines.Count; i++)
            {
                foreach (var child in lines[i].Children)
                {
                    Collect(child, i + 1, result);
                }
            }
        }
        catch (Exception ex)
        {
            PluginLog.Write("读取组件清单失败：" + ex.Message);
        }

        return result;
    }

    private static void Collect(ComponentSettings settings, int lineNumber, List<TidyComponent> sink)
    {
        var name = settings.AssociatedComponentInfo?.Name;
        var isContainer = settings.Children is { Count: > 0 };
        sink.Add(new TidyComponent(
            settings.Id,
            string.IsNullOrWhiteSpace(name) ? "未命名组件" : name!,
            lineNumber,
            isContainer));

        if (settings.Children == null)
        {
            return;
        }

        foreach (var child in settings.Children)
        {
            Collect(child, lineNumber, sink);
        }
    }

    /// <summary>当前应该保留的组件 Id 集合。</summary>
    public List<string> EffectiveKeepIds()
    {
        if (_settings.KeepCustomized)
        {
            return _settings.KeepIds.ToList();
        }

        return DetectDefaultKeepIds();
    }

    private List<string> DetectDefaultKeepIds()
    {
        var ids = new List<string>(DefaultKeepGuids);
        foreach (var component in ListComponents())
        {
            var matched = DefaultKeepKeywords.Any(k => component.Name.Contains(k, StringComparison.Ordinal));
            if (matched && !ids.Any(x => string.Equals(x, component.Id, StringComparison.OrdinalIgnoreCase)))
            {
                ids.Add(component.Id);
            }
        }

        return ids;
    }

    public bool IsKept(string id)
    {
        return EffectiveKeepIds().Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>勾选 / 取消勾选一个组件；整洁模式开着时立刻生效。</summary>
    public void SetKept(string id, bool keep)
    {
        var list = EffectiveKeepIds();
        var existed = list.Any(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        if (keep && !existed)
        {
            list.Add(id);
        }
        else if (!keep && existed)
        {
            list.RemoveAll(x => string.Equals(x, id, StringComparison.OrdinalIgnoreCase));
        }

        _settings.KeepIds = list;
        _settings.KeepCustomized = true;
        _settings.Save();

        Reapply();
        RaiseState();
    }

    /// <summary>把勾选恢复成日期 / 时间 / 课程表。</summary>
    public void ResetKeepToDefaults()
    {
        _settings.KeepIds = new List<string>();
        _settings.KeepCustomized = false;
        _settings.Save();

        Reapply();
        RaiseState();
    }

    public bool TrayMenuItem
    {        get => _settings.TrayMenuItem;
        set
        {
            _settings.TrayMenuItem = value;
            _settings.Save();

            if (value)
            {
                _trayStarted = DateTime.Now;
                _trayTimer?.Start();
                TryAddTrayItem();
            }
            else
            {
                RemoveTrayItem();
            }

            RaiseState();
        }
    }

    /// <summary>给设置页和托盘用的状态文字。</summary>
    public string StatusText()
    {
        var kept = _active ? CountKeptVisuals() : -1;
        var target = EffectiveKeepIds().Count;
        var voice = _settings.SilenceNotifications ? "，提醒已静音" : "，提醒照常";
        var video = !_settings.VideoAutoEnabled
            ? "，看视频时不动"
            : _settings.VideoAction == VideoAutoAction.Tidy
                ? "，看视频时自动整洁"
                : "，看视频时自动隐藏";
        if (_videoAutoOn)
        {
            video += "（现在正因全屏让开）";
        }

        if (_active)
        {
            return kept >= 0
                ? $"整洁模式已开启，岛上现在 {kept} 个组件（保留清单 {target} 项）{voice}{video}。"
                : $"整洁模式已开启，主界面出来后会只剩勾选的组件（保留清单 {target} 项）{voice}{video}。";
        }

        return "整洁模式已关闭，岛上的组件都在" + video + "。";
    }

    /// <summary>整洁模式下是否连提醒一起静音。</summary>
    public bool SilenceNotifications
    {
        get => _settings.SilenceNotifications;
        set
        {
            _settings.SilenceNotifications = value;
            _settings.Save();
            ApplyNotificationState();
            RaiseState();
        }
    }

    private void ApplyNotificationState()
    {
        if (_active && _settings.SilenceNotifications)
        {
            if (!_settings.NotificationSilenced)
            {
                // 第一次静音：记下用户原本的提醒开关，之后关掉整洁模式就还原成这个值
                if (_notifications.TryRead(out var original))
                {
                    _settings.NotificationRestoreTo = original;
                }

                _settings.NotificationSilenced = true;
                _settings.Save();
            }

            if (_notifications.TryWrite(false) && !_notificationLogged)
            {
                _notificationLogged = true;
                PluginLog.Write($"已接管提醒开关（用户原本：{(_settings.NotificationRestoreTo ? "开" : "关")}），整洁模式下不弹提醒。");
            }
        }
        else if (_settings.NotificationSilenced)
        {
            var restored = _notifications.TryWritePersisted(_settings.NotificationRestoreTo);
            _settings.NotificationSilenced = false;
            _settings.Save();
            _notificationLogged = false;
            PluginLog.Write(restored
                ? $"已还原提醒开关（{(_settings.NotificationRestoreTo ? "开" : "关")}）。"
                : "还原提醒开关失败，需要手动去设置里打开提醒。");
        }
    }

    /// <summary>看视频时是否自动让开。</summary>
    public bool VideoAutoEnabled
    {
        get => _settings.VideoAutoEnabled;
        set
        {
            _settings.VideoAutoEnabled = value;
            _settings.Save();
            if (!value)
            {
                EndVideoAuto("已关掉「看视频时自动让开」");
            }

            RaiseState();
        }
    }

    /// <summary>看视频时怎么让开：整洁模式还是整块隐藏。</summary>
    public VideoAutoAction VideoAction
    {
        get => _settings.VideoAction;
        set
        {
            if (_settings.VideoAction == value)
            {
                return;
            }

            _settings.VideoAction = value;
            _settings.Save();
            EndVideoAuto("让开方式改了，先恢复原样");
            RaiseState();
        }
    }

    /// <summary>什么情况算"在放视频"。</summary>
    public VideoTrigger VideoTrigger
    {
        get => _settings.VideoTrigger;
        set
        {
            if (_settings.VideoTrigger == value)
            {
                return;
            }

            _settings.VideoTrigger = value;
            _settings.Save();
            EndVideoAuto("触发条件改了，先恢复原样");
            RaiseState();
        }
    }

    public bool IsVideoAutoOn => _videoAutoOn;

    /// <summary>每秒看一眼前台是不是全屏、或者有没有程序在出声，是就让开、不是就回来。</summary>
    private void VideoTick()
    {
        try
        {
            if (!_settings.VideoAutoEnabled)
            {
                EndVideoAuto("看视频时自动让开已关闭");
                return;
            }

            var fullscreen = FullscreenWatcher.IsForegroundFullscreen(out var windowTitle);
            var sound = AudioSessionWatcher.IsAnyActiveSession(out var appName);

            // 提示音之类的一两下不算，连续两秒才算在放东西
            _soundStreak = sound ? _soundStreak + 1 : 0;
            var playing = _soundStreak >= 2;

            var trigger = _settings.VideoTrigger switch
            {
                VideoTrigger.Fullscreen => fullscreen,
                VideoTrigger.Sound => playing,
                _ => fullscreen || playing
            };

            if (!trigger)
            {
                _videoSuppressed = false;
                _soundStreak = 0;
                EndVideoAuto("不再有全屏也没有声音了，主界面回来了");
                return;
            }

            if (_videoSuppressed)
            {
                // 你刚刚自己关掉了，这一场就不再动它了
                return;
            }

            var reason = fullscreen
                ? $"全屏窗口：{(string.IsNullOrWhiteSpace(windowTitle) ? "未命名窗口" : windowTitle)}"
                : $"正在出声：{(string.IsNullOrWhiteSpace(appName) ? "未知程序" : appName)}";
            StartVideoAuto(reason);
        }
        catch (Exception ex)
        {
            PluginLog.Write("看视频检测失败：" + ex.Message);
            _videoTimer?.Stop();
        }
    }

    private void StartVideoAuto(string reason)
    {
        if (_videoAutoOn)
        {
            return;
        }

        if (_settings.VideoAction == VideoAutoAction.HideWindow)
        {
            var window = GetMainWindow();
            if (window == null)
            {
                return;
            }

            if (!window.IsVisible)
            {
                _videoAutoOn = true;
                _videoAutoMode = "already-hidden";
                return;
            }

            window.Hide();
            _videoAutoOn = true;
            _videoAutoMode = "hide";
            PluginLog.Write($"检测到在放视频（{reason}），已隐藏整个主界面。");
            RaiseState();
            return;
        }

        if (_active)
        {
            // 本来就开着整洁模式，不用再动，也不接管
            _videoAutoOn = true;
            _videoAutoMode = "already-tidy";
            return;
        }

        if (SetTidy(true, true, out var message))
        {
            _videoAutoOn = true;
            _videoAutoMode = "tidy";
            PluginLog.Write($"检测到在放视频（{reason}），已自动打开整洁模式。");
        }
        else
        {
            PluginLog.Write("看视频时自动打开整洁模式失败：" + message);
        }
    }

    private void EndVideoAuto(string reason)
    {
        if (!_videoAutoOn)
        {
            return;
        }

        var mode = _videoAutoMode;
        _videoAutoOn = false;
        _videoAutoMode = "";

        switch (mode)
        {
            case "tidy":
                SetTidy(false, true, out _);
                PluginLog.Write(reason + "，已收起整洁模式。");
                break;
            case "hide":
                try
                {
                    GetMainWindow()?.Show();
                    PluginLog.Write(reason + "，主界面已回来。");
                }
                catch (Exception ex)
                {
                    PluginLog.Write("恢复主界面失败：" + ex.Message);
                }

                break;
            case "already-tidy":
                PluginLog.Write(reason + "，整洁模式本来就是你开着的，保持不动。");
                break;
            case "already-hidden":
                PluginLog.Write(reason + "，主界面本来就是隐藏状态，保持不动。");
                break;
        }

        RaiseState();
    }

    private void Tick()
    {
        if (!_active)
        {
            return;
        }

        try
        {
            ApplyNow(quiet: true);

            // 集控重载设置之类的操作可能把提醒又打开，这里保持静音
            if (_settings.SilenceNotifications && _notifications.TryRead(out var enabled) && enabled)
            {
                _notifications.TryWrite(false);
            }
        }
        catch (Exception ex)
        {
            PluginLog.Write("整洁模式重画失败：" + ex.Message);
            _ticker?.Stop();
        }
    }

    /// <summary>把主界面的显示状态按保留清单同步一遍，返回还留在岛上的组件数。</summary>
    private int ApplyNow(bool quiet = false)
    {
        var window = GetMainWindow();
        if (window == null)
        {
            return -1;
        }

        var presenters = window.GetVisualDescendants().OfType<ComponentPresenter>().ToList();
        if (presenters.Count == 0)
        {
            return -1;
        }

        var keep = new HashSet<string>(EffectiveKeepIds(), StringComparer.OrdinalIgnoreCase);
        var changed = false;
        foreach (var presenter in presenters)
        {
            var settings = presenter.Settings;
            if (settings == null || string.IsNullOrEmpty(settings.Id) || presenter.IsPresentingSettings)
            {
                continue;
            }

            if (IsKeptInTree(settings, keep))
            {
                if (_hidden.Remove(presenter, out var snapshot))
                {
                    ApplySnapshot(presenter, snapshot);
                    changed = true;
                }
            }
            else if (presenter.IsVisibleInternal)
            {
                _hidden[presenter] = new PresenterSnapshot(presenter.IsVisibleInternal, settings.IsVisible);
                presenter.IsVisibleInternal = false;
                SetModelVisible(settings, false);
                changed = true;
            }

            // 已经是隐藏状态的：是我们收起的就继续记着，不是我们干的就不去碰
        }

        if (changed)
        {
            // 父容器的"整块收起"是按子组件可见状态算的，必须从里往外重算
            RefreshTree(window);
        }

        SyncLines(window);

        var keptCount = presenters.Count(x => x.IsVisible && !x.IsPresentingSettings);
        if (!_reported)
        {
            _reported = true;
            PluginLog.Write($"主界面组件 {presenters.Count} 个，保留 {keptCount} 个，收起 {_hidden.Count} 个。");
        }

        return keptCount;
    }

    private static bool IsKeptInTree(ComponentSettings settings, HashSet<string> keep)
    {
        if (keep.Contains(settings.Id))
        {
            return true;
        }

        return settings.Children is { Count: > 0 } && settings.Children.Any(child => IsKeptInTree(child, keep));
    }

    private int CountKeptVisuals()
    {
        var window = GetMainWindow();
        if (window == null)
        {
            return -1;
        }

        var presenters = window.GetVisualDescendants().OfType<ComponentPresenter>()
            .Where(x => !x.IsPresentingSettings).ToList();
        return presenters.Count == 0 ? -1 : presenters.Count(x => x.IsVisible);
    }

    /// <summary>关掉整洁模式：所有组件和行都放回来。</summary>
    private void Restore()
    {
        try
        {
            var window = GetMainWindow();
            if (window == null)
            {
                return;
            }

            var latched = _hidden.Values.Count(x => !x.Model);
            foreach (var (presenter, snapshot) in _hidden.ToList())
            {
                ApplySnapshot(presenter, snapshot);
            }

            var hiddenCount = _hidden.Count;
            _hidden.Clear();

            RefreshTree(window);
            SyncLines(window);

            var visible = window.GetVisualDescendants().OfType<ComponentPresenter>()
                .Count(x => x.IsVisible && !x.IsPresentingSettings);
            PluginLog.Write($"已恢复主界面全部组件（放回 {hiddenCount} 个，其中 {latched} 个模型被带成隐藏，现在 {visible} 个可见）。");
        }
        catch (Exception ex)
        {
            PluginLog.Write("恢复组件失败：" + ex.Message);
        }
    }

    /// <summary>把一个组件放回我们收起来之前的样子（既能看见，也让 ClassIsland 的模型跟着对回来）。</summary>
    private static void ApplySnapshot(ComponentPresenter presenter, PresenterSnapshot snapshot)
    {
        presenter.IsVisibleInternal = snapshot.Internal;
        if (presenter.Settings is { } settings)
        {
            SetModelVisible(settings, snapshot.Model);
        }
    }

    /// <summary>按从里到外的顺序让每个组件重算隐藏状态；父容器要用子组件的结果。</summary>
    private static void RefreshTree(Window window)
    {
        var presenters = window.GetVisualDescendants().OfType<ComponentPresenter>()
            .OrderByDescending(Depth)
            .ToList();
        foreach (var presenter in presenters)
        {
            RefreshPresenterHidState(presenter);
        }
    }

    private static int Depth(ComponentPresenter presenter)
    {
        var depth = 0;
        for (var parent = presenter.GetVisualParent(); parent != null; parent = parent.GetVisualParent())
        {
            if (parent is ComponentPresenter)
            {
                depth++;
            }
        }

        return depth;
    }

    /// <summary>写组件模型的 IsVisible（setter 是 internal，走反射）。</summary>
    private static void SetModelVisible(ComponentSettings settings, bool value)
    {
        try
        {
            settings.GetType().GetProperty("IsVisible")?.GetSetMethod(true)?.Invoke(settings, new object?[] { value });
        }
        catch (Exception ex)
        {
            PluginLog.Write("写组件可见状态失败：" + ex.Message);
        }
    }

    /// <summary>让 ClassIsland 自己重算这个组件的隐藏状态，并把变化冒泡给所在的行。</summary>
    private static void RefreshPresenterHidState(ComponentPresenter presenter)
    {
        try
        {
            presenter.GetType()
                .GetMethod("UpdateComponentHidState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                ?.Invoke(presenter, null);
        }
        catch (Exception ex)
        {
            PluginLog.Write("刷新组件隐藏状态失败：" + ex.Message);
        }
    }

    /// <summary>让每条行按组件真实的可见情况重算"整行是否收起"。</summary>
    private static void SyncLines(Window window)
    {
        foreach (var line in window.GetVisualDescendants().OfType<Control>()
                     .Where(x => x.GetType().Name == "MainWindowLine"))
        {
            try
            {
                line.GetType()
                    .GetMethod("UpdateHiddenState", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    ?.Invoke(line, null);
            }
            catch (Exception ex)
            {
                PluginLog.Write("刷新行状态失败：" + ex.Message);
            }
        }
    }

    private static Window? GetMainWindow()
    {
        try
        {
            return AppBase.Current?.MainWindow;
        }
        catch
        {
            return null;
        }
    }

    private void SyncTrayCheck()
    {
        if (_trayItem != null)
        {
            _trayItem.IsChecked = _active;
        }
    }

    private void TryAddTrayItem()
    {
        if (_trayItem != null)
        {
            _trayTimer?.Stop();
            return;
        }

        if (!_settings.TrayMenuItem)
        {
            _trayTimer?.Stop();
            return;
        }

        try
        {
            var tray = IAppHost.TryGetService<ITaskBarIconService>();
            if (tray == null)
            {
                StopTrayTimerIfTimeout();
                return;
            }

            // 托盘菜单要等主界面建出来才存在，取不到时会抛异常，过一会儿再试
            var items = tray.MoreOptionsMenuItems;
            if (items == null)
            {
                StopTrayTimerIfTimeout();
                return;
            }

            var item = new NativeMenuItem
            {
                Header = "整洁模式",
                ToggleType = NativeMenuItemToggleType.CheckBox,
                IsChecked = _active
            };
            item.Click += (_, _) =>
            {
                var ok = _active ? Disable(out var message) : Enable(out message);
                PluginLog.Write("托盘切换整洁模式：" + message);
                SyncTrayCheck();
                if (!ok)
                {
                    RaiseState();
                }
            };

            tray.MoreOptionsMenuItems.Add(item);
            _trayItem = item;
            _trayTimer?.Stop();
            PluginLog.Write("整洁模式已加进托盘「更多选项」");
        }
        catch (Exception ex)
        {
            // 主界面还没把菜单建好，等下一轮再试
            StopTrayTimerIfTimeout();
            if ((DateTime.Now - _trayStarted).TotalSeconds > 90)
            {
                PluginLog.Write("挂托盘菜单失败，放弃：" + ex.Message);
            }
        }
    }

    private void StopTrayTimerIfTimeout()
    {
        if ((DateTime.Now - _trayStarted).TotalSeconds > 90)
        {
            _trayTimer?.Stop();
        }
    }

    private void RemoveTrayItem()
    {
        try
        {
            if (_trayItem == null)
            {
                return;
            }

            var tray = IAppHost.TryGetService<ITaskBarIconService>();
            tray?.MoreOptionsMenuItems.Remove(_trayItem);
            _trayItem = null;
            PluginLog.Write("已从托盘移除整洁模式");
        }
        catch (Exception ex)
        {
            PluginLog.Write("移除托盘菜单失败：" + ex.Message);
        }
    }

    private void RaiseState()
    {
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>主界面上的一个组件，供设置页勾选。</summary>
public sealed record TidyComponent(string Id, string Name, int LineNumber, bool IsContainer);

