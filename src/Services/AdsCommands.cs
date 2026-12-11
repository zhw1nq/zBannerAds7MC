using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Commands;
using zBannerAds7MC.Config;

namespace zBannerAds7MC.Services;

public sealed class AdsCommands
{
    private readonly ISwiftlyCore _core;
    private readonly IOptionsMonitor<BannerAdsConfig> _configMonitor;
    private readonly LocalizationService _localization;
    private readonly ChatAdsService _chatAdsService;
    private readonly DeathBannerService _deathBannerService;

    public AdsCommands(
        ISwiftlyCore core,
        IOptionsMonitor<BannerAdsConfig> configMonitor,
        LocalizationService localization,
        ChatAdsService chatAdsService,
        DeathBannerService deathBannerService)
    {
        _core = core;
        _configMonitor = configMonitor;
        _localization = localization;
        _chatAdsService = chatAdsService;
        _deathBannerService = deathBannerService;

        _core.Registrator.Register(this);
    }

    [Command("ads_test_chat", false)]
    public void OnTestChatCommand(ICommandContext context)
    {
        if (!context.IsSentByPlayer || context.Sender is null || !context.Sender.IsValid)
        {
            context.Reply(_localization.FormatReply(context, "command.player_only"));
            return;
        }

        if (!HasPermission(context, _configMonitor.CurrentValue.Permissions.Test))
        {
            context.Reply(_localization.FormatReply(context, "command.no_permission"));
            return;
        }

        if (!_chatAdsService.TrySendTestAd(context.Sender, out var displayIndex))
        {
            context.Reply(_localization.FormatReply(context, "command.test_chat.empty"));
            return;
        }

        context.Reply(_localization.FormatReply(context, "command.test_chat.sent", displayIndex));
    }

    [Command("ads_test_center", false)]
    public void OnTestCenterCommand(ICommandContext context)
    {
        if (!context.IsSentByPlayer || context.Sender is null || !context.Sender.IsValid)
        {
            context.Reply(_localization.FormatReply(context, "command.player_only"));
            return;
        }

        if (!HasPermission(context, _configMonitor.CurrentValue.Permissions.Test))
        {
            context.Reply(_localization.FormatReply(context, "command.no_permission"));
            return;
        }

        if (!_deathBannerService.TrySendTestBanner(context.Sender, out var displayIndex, out var hasImage, out var durationMs))
        {
            context.Reply(_localization.FormatReply(context, "command.test_center.empty"));
            return;
        }

        var localizer = _localization.GetContextLocalizer(context);
        var modeLabel = _localization.GetTranslation(localizer, hasImage ? "mode.image" : "mode.content");
        context.Reply(_localization.FormatReply(context, "command.test_center.sent", displayIndex, modeLabel, durationMs));
    }

    [Command("ads_status", false)]
    public void OnStatusCommand(ICommandContext context)
    {
        var config = _configMonitor.CurrentValue;
        if (!HasPermission(context, config.Permissions.Status))
        {
            context.Reply(_localization.FormatReply(context, "command.no_permission"));
            return;
        }

        var localizer = _localization.GetContextLocalizer(context);
        var statusLabel = _localization.GetTranslation(
            localizer,
            config.Enabled ? "command.status.enabled" : "command.status.disabled");

        context.Reply(_localization.FormatReply(
            context,
            "command.status.summary",
            statusLabel,
            _chatAdsService.GetEnabledCount(),
            config.ChatAds.IntervalSeconds,
            _deathBannerService.GetEnabledCount()));
    }

    private bool HasPermission(ICommandContext context, string requiredPermission)
    {
        if (!context.IsSentByPlayer || context.Sender is null || string.IsNullOrWhiteSpace(requiredPermission))
        {
            return true;
        }

        return _core.Permission.PlayerHasPermission(context.Sender.SteamID, requiredPermission);
    }
}
