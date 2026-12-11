using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Plugins;
using zBannerAds7MC.Config;
using zBannerAds7MC.Services;

namespace zBannerAds7MC;

[PluginMetadata(Id = "zBannerAds7MC", Version = "3.5.0", Name = "zBannerAds7MC", Author = "vhming", Description = "")]
public partial class zBannerAds7MC : BasePlugin
{
    private ServiceProvider? _serviceProvider;

    public zBannerAds7MC(ISwiftlyCore core) : base(core)
    {
    }

    public override void ConfigureSharedInterface(IInterfaceManager interfaceManager)
    {
    }

    public override void UseSharedInterface(IInterfaceManager interfaceManager)
    {
    }

    public override void Load(bool hotReload)
    {
        try
        {
            Core.Configuration
                .InitializeWithTemplate("config.jsonc", "template.jsonc")
                .Configure(builder =>
                {
                    builder.AddJsonFile("config.jsonc", optional: false, reloadOnChange: true);
                });

            var services = new ServiceCollection();
            services.AddSwiftly(Core);
            services.AddOptionsWithValidateOnStart<BannerAdsConfig>()
                .BindConfiguration("BannerAds");

            services.AddSingleton<LocalizationService>();
            services.AddSingleton<ChatAdsService>();
            services.AddSingleton<DeathBannerService>();
            services.AddSingleton<AdsCommands>();

            _serviceProvider = services.BuildServiceProvider();

            var chatAds = _serviceProvider.GetRequiredService<ChatAdsService>();
            var deathBanners = _serviceProvider.GetRequiredService<DeathBannerService>();
            _ = _serviceProvider.GetRequiredService<AdsCommands>();

            Core.Logger.LogInformation(
                "zBannerAds7MC loaded successfully (HotReload={HotReload}, ChatAds={ChatCount}, DeathBanners={BannerCount}).",
                hotReload,
                chatAds.GetEnabledCount(),
                deathBanners.GetEnabledCount());
        }
        catch (Exception ex)
        {
            Core.Logger.LogError(ex, "Failed to load zBannerAds7MC.");
        }
    }

    public override void Unload()
    {
        try
        {
            _serviceProvider?.Dispose();
        }
        catch (Exception ex)
        {
            Core.Logger.LogError(ex, "Error while unloading zBannerAds7MC.");
        }
        finally
        {
            _serviceProvider = null;
        }

        Core.Logger.LogInformation("zBannerAds7MC unloaded.");
    }
}
