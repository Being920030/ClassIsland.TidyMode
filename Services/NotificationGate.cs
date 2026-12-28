using System;
using System.Linq;
using System.Reflection;
using ClassIsland.Shared;

namespace ClassIsland.TidyMode.Services;

/// <summary>
/// 提醒总开关的运行时闸门：直接读写 Settings.IsNotificationEnabled 的私有字段，
/// 不触发 PropertyChanged，也就不会主动触发一次保存；关掉整洁模式时按记下的原值还原。
/// </summary>
public sealed class NotificationGate
{
    private object? _settings;
    private PropertyInfo? _property;
    private FieldInfo? _field;

    public bool IsReady => _property != null && _settings != null && _field != null;

    private bool EnsureBinding()
    {
        if (IsReady)
        {
            return true;
        }

        try
        {
            var services = IAppHost.Host?.Services;
            if (services == null)
            {
                PluginLog.Write("连接提醒开关失败：取不到应用主机。");
                return false;
            }

            var serviceType = AppDomain.CurrentDomain.GetAssemblies()
                .Select(a => a.GetType("ClassIsland.Services.SettingsService", false))
                .FirstOrDefault(t => t != null);
            if (serviceType == null)
            {
                PluginLog.Write("连接提醒开关失败：找不到 SettingsService 类型。");
                return false;
            }

            var instance = services.GetService(serviceType);
            var settingsObject = serviceType.GetProperty("Settings")?.GetValue(instance);
            if (settingsObject == null)
            {
                PluginLog.Write($"连接提醒开关失败：取不到 Settings 对象（服务={(instance != null)}）。");
                return false;
            }

            var property = settingsObject.GetType().GetProperty("IsNotificationEnabled");
            FieldInfo? field = null;
            foreach (var name in new[] { "_isNotificationEnabled", "<IsNotificationEnabled>k__BackingField" })
            {
                field = settingsObject.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic);
                if (field != null)
                {
                    break;
                }
            }

            if (property == null || field == null)
            {
                PluginLog.Write($"连接提醒开关失败：属性={(property != null)}，字段={(field != null)}");
                return false;
            }

            _settings = settingsObject;
            _property = property;
            _field = field;
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("连接提醒开关失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>读当前是否开着提醒。</summary>
    public bool TryRead(out bool value)
    {
        value = true;
        if (!EnsureBinding())
        {
            return false;
        }

        try
        {
            value = (bool)(_property!.GetValue(_settings) ?? true);
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("读取提醒开关失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>写提醒开关（直接改字段，不触发保存）。</summary>
    public bool TryWrite(bool value)
    {
        if (!EnsureBinding())
        {
            return false;
        }

        try
        {
            _field!.SetValue(_settings, value);
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("写入提醒开关失败：" + ex.Message);
            return false;
        }
    }

    /// <summary>走属性 setter 写提醒开关，顺便让 ClassIsland 把这个值存进设置文件。</summary>
    public bool TryWritePersisted(bool value)
    {
        if (!EnsureBinding())
        {
            return false;
        }

        try
        {
            _property!.SetValue(_settings, value);
            _field!.SetValue(_settings, value);
            return true;
        }
        catch (Exception ex)
        {
            PluginLog.Write("写入提醒开关（保存）失败：" + ex.Message);
            return false;
        }
    }
}
