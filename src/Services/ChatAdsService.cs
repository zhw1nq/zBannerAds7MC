using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Players;
using zBannerAds7MC.Config;

namespace zBannerAds7MC.Services;

public sealed class ChatAdsService : IDisposable
{
    private readonly ISwiftlyCore _core;
    private readonly ILogger<ChatAdsService> _logger;
    private readonly IOptionsMonitor<BannerAdsConfig> _configMonitor;
    private readonly LocalizationService _localization;
    private readonly AdsSelector<ChatAdEntry> _selector = new();
    private readonly IDisposable? _configSubscription;
    private CancellationTokenSource? _timerCts;
    private bool _disposed;

    public ChatAdsService(
        ISwiftlyCore core,
        ILogger<ChatAdsService> logger,
        IOptionsMonitor<BannerAdsConfig> configMonitor,
        LocalizationService localization)
    {
        _core = core;
        _logger = logger;
        _configMonitor = configMonitor;
        _localization = localization;

        _configSubscription = _configMonitor.OnChange(OnConfigChanged);
        RestartTimer();
    }

    public int GetEnabledCount() => GetActiveEntries(_configMonitor.CurrentValue).Count;

    public bool TrySendTestAd(IPlayer player, out int displayIndex)
    {
        displayIndex = 0;
        var config = _configMonitor.CurrentValue;
        var entries = GetActiveEntries(config);
        if (!_selector.TryPickNext(entries, out var entry, out displayIndex))
        {
            return false;
        }

        SendEntryToPlayer(player, entry, config.ChatAds.ShowPrefix);
        return true;
    }

    private void OnConfigChanged(BannerAdsConfig newConfig)
    {
        if (_disposed)
        {
            return;
        }

        _core.Scheduler.NextTick(() =>
        {
            if (_disposed)
            {
                return;
            }

            _selector.Reset();
            RestartTimer();
            _logger.LogInformation(
                "Reloaded ChatAds config: Enabled={Enabled}, Interval={Interval}s, ActiveMessages={Count}.",
                newConfig.Enabled && newConfig.ChatAds.Enabled,
                newConfig.ChatAds.IntervalSeconds,
                GetActiveEntries(newConfig).Count);
        });
    }

    private void RestartTimer()
    {
        CancelTimer();

        var config = _configMonitor.CurrentValue;
        if (!config.Enabled || !config.ChatAds.Enabled)
        {
            return;
        }

        var entries = GetActiveEntries(config);
        if (entries.Count == 0)
        {
            _logger.LogWarning("ChatAds is enabled but there are no active messages configured.");
            return;
        }

        var intervalSeconds = Math.Max(5.0f, config.ChatAds.IntervalSeconds);
        _timerCts = _core.Scheduler.DelayAndRepeatBySeconds(intervalSeconds, intervalSeconds, BroadcastNextAd);
    }

    private void BroadcastNextAd()
    {
        if (_disposed)
        {
            return;
        }

        var config = _configMonitor.CurrentValue;
        if (!config.Enabled || !config.ChatAds.Enabled)
        {
            return;
        }

        var realPlayers = new List<IPlayer>();
        foreach (var player in _core.PlayerManager.GetAllValidPlayers())
        {
            if (player.IsValid && !player.IsFakeClient)
            {
                realPlayers.Add(player);
            }
        }

        if (realPlayers.Count < Math.Max(0, config.ChatAds.MinPlayers))
        {
            return;
        }

        var entries = GetActiveEntries(config);
        if (!_selector.TryPickNext(entries, out var entry, out _))
        {
            return;
        }

        foreach (var player in realPlayers)
        {
            SendEntryToPlayer(player, entry, config.ChatAds.ShowPrefix);
        }
    }

    private void SendEntryToPlayer(IPlayer player, ChatAdEntry entry, bool showPrefix)
    {
        var raw = _localization.ResolveLocalizedText(entry.Content, player);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return;
        }

        var rendered = _localization.RenderPlaceholders(raw, player);
        var formatted = _localization.FormatChatForPlayer(player, rendered, showPrefix);
        player.SendChat(formatted);
    }

    private static List<ChatAdEntry> GetActiveEntries(BannerAdsConfig config)
    {
        var list = new List<ChatAdEntry>();
        foreach (var entry in config.ChatAds.Messages)
        {
            if (!entry.Enabled)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(entry.Content.En) && string.IsNullOrWhiteSpace(entry.Content.Vn))
            {
                continue;
            }

            list.Add(entry);
        }

        return list;
    }

    private void CancelTimer()
    {
        if (_timerCts is null)
        {
            return;
        }

        try
        {
            _timerCts.Cancel();
            _timerCts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
        finally
        {
            _timerCts = null;
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _configSubscription?.Dispose();
        CancelTimer();
    }
}
