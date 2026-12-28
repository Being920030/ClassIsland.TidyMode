using System.IO;
using ClassIsland.Core.Abstractions;
using ClassIsland.Core.Attributes;
using ClassIsland.Core.Extensions.Registry;
using ClassIsland.TidyMode.Models;
using ClassIsland.TidyMode.Services;
using ClassIsland.TidyMode.Views;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace ClassIsland.TidyMode;

/// <summary>
/// 整洁模式插件入口。
/// </summary>
[PluginEntrance]
public class Plugin : PluginBase
{
    public override void Initialize(HostBuilderContext context, IServiceCollection services)
    {
        PluginLog.Initialize(PluginConfigFolder);

        var settings = TidySettings.Load(Path.Combine(PluginConfigFolder, "settings.json"));
        services.AddSingleton(settings);

        services.AddSingleton<TidyModeService>();
        services.AddSingleton<IHostedService>(sp => sp.GetRequiredService<TidyModeService>());

        // 应用设置 → 整洁模式
        services.AddSettingsPage<TidyModeSettingsPage>();

        PluginLog.Write("整洁模式插件初始化完成。");
    }
}
