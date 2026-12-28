using System.Collections.Generic;
using System.IO;
using ClassIsland.Shared.Helpers;

namespace ClassIsland.TidyMode.Models;

/// <summary>
/// 插件自己的配置，存放在插件配置目录下的 settings.json。
/// </summary>
public sealed class TidySettings
{
    private static string _path = "";

    /// <summary>整洁模式开关。上次开着的话，下次启动继续生效。</summary>
    public bool Enabled { get; set; }

    /// <summary>岛上要保留的组件 Id（GUID 小写）。</summary>
    public List<string> KeepIds { get; set; } = new();

    /// <summary>是否已经手动挑过保留清单。为 false 时按日期 / 时间 / 课程表自动识别。</summary>
    public bool KeepCustomized { get; set; }

    /// <summary>整洁模式下连提醒一起静音（课前/上课/下课提醒、遮罩、音效）。</summary>
    public bool SilenceNotifications { get; set; } = true;

    /// <summary>我们是否已经替用户把提醒关掉了（关掉整洁模式时按下面的原值还原）。</summary>
    public bool NotificationSilenced { get; set; }

    /// <summary>静音前用户原本的提醒开关。</summary>
    public bool NotificationRestoreTo { get; set; } = true;

    /// <summary>在任务栏图标的「更多选项」里放一个整洁模式开关。</summary>
    public bool TrayMenuItem { get; set; } = true;

    public static TidySettings Load(string path)
    {
        _path = path;
        try
        {
            if (File.Exists(path))
            {
                var loaded = ConfigureFileHelper.LoadConfig<TidySettings>(path);
                if (loaded != null)
                {
                    loaded.KeepIds ??= new List<string>();
                    return loaded;
                }
            }
        }
        catch
        {
            // 配置坏了就从默认开始
        }

        var fresh = new TidySettings();
        fresh.Save();
        return fresh;
    }

    public void Save()
    {
        try
        {
            if (string.IsNullOrEmpty(_path))
            {
                return;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path) ?? ".");
            ConfigureFileHelper.SaveConfig(_path, this);
        }
        catch
        {
            // 保存失败下次仍按默认走
        }
    }
}
