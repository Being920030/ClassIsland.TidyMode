using System;
using System.IO;

namespace ClassIsland.TidyMode.Services;

/// <summary>
/// 插件自己的日志，写到插件配置目录下的 tidymode.log。
/// </summary>
public static class PluginLog
{
    private static string _path = "";

    public static void Initialize(string configFolder)
    {
        try
        {
            Directory.CreateDirectory(configFolder);
            _path = Path.Combine(configFolder, "tidymode.log");
            if (File.Exists(_path) && new FileInfo(_path).Length > 512 * 1024)
            {
                File.Delete(_path);
            }
        }
        catch
        {
            _path = "";
        }
    }

    public static void Write(string message)
    {
        try
        {
            if (string.IsNullOrEmpty(_path))
            {
                return;
            }

            File.AppendAllText(_path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}");
        }
        catch
        {
            // 日志写不进去不影响功能
        }
    }
}
