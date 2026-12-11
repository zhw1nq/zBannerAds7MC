using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Events;
using SwiftlyS2.Shared.GameEventDefinitions;
using SwiftlyS2.Shared.Menus;
using SwiftlyS2.Shared.Misc;
using SwiftlyS2.Shared.Players;
using SwiftlyS2.Shared.Scheduler;
using zBannerAds7MC.Config;

namespace zBannerAds7MC.Services;

public sealed class DeathBannerService : IDisposable
{
    private const int FallbackBannerDurationMs = 5000;
    private const int MenuCheckRetryMs = 250;

    private sealed class PlayerBannerSession
    {
        public ulong SteamId { get; init; }
        public AdsSelector<DeathBannerEntry> Selector { get; } = new();
        public CancellationTokenSource? Cts { get; set; }
        public bool Stopped { get; set; }
        public bool WaitingForMenuClose { get; set; }
    }

    private readonly ISwiftlyCore _core;
    private readonly ILogger<DeathBannerService> _logger;
    private readonly IOptionsMonitor<BannerAdsConfig> _configMonitor;
    private readonly LocalizationService _localization;
    private readonly AdsSelector<DeathBannerEntry> _testSelector = new();
    private readonly Dictionary<int, PlayerBannerSession> _sessions = new();
    private readonly object _sessionsLock = new();
    private readonly IDisposable? _configSubscription;
    private readonly EventDelegates.OnClientDisconnected _onClientDisconnected;
    private Guid _deathHookGuid;
    private Guid _spawnHookGuid;
    private Guid _teamHookGuid;
    private bool _disposed;

    public DeathBannerService(
        ISwiftlyCore core,
        ILogger<DeathBannerService> logger,
        IOptionsMonitor<BannerAdsConfig> configMonitor,
        LocalizationService localization)
    {
        _core = core;
        _logger = logger;
        _configMonitor = configMonitor;
        _localization = localization;

        _deathHookGuid = _core.GameEvent.HookPost<EventPlayerDeath>(OnPlayerDeathPost);
        _spawnHookGuid = _core.GameEvent.HookPost<EventPlayerSpawn>(OnPlayerSpawnPost);
        _teamHookGuid = _core.GameEvent.HookPost<EventPlayerTeam>(OnPlayerTeamPost);

        _onClientDisconnected = OnClientDisconnected;
        _core.Event.OnClientDisconnected += _onClientDisconnected;
#pragma warning disable CS0618
        _core.MenusAPI.MenuClosed += OnMenuClosed;
#pragma warning restore CS0618
        _configSubscription = _configMonitor.OnChange(OnConfigChanged);

        SyncAllPlayers();
    }

    public int GetEnabledCount() => GetActiveEntries(_configMonitor.CurrentValue).Count;

    public bool TrySendTestBanner(IPlayer player, out int displayIndex, out bool hasImage, out int durationMs)
    {
        displayIndex = 0;
        hasImage = false;
        durationMs = 0;
        var config = _configMonitor.CurrentValue;
        var entries = GetActiveEntries(config);
        if (!_testSelector.TryPickNext(entries, out var entry, out displayIndex))
        {
            return false;
        }

        hasImage = entry.HasImage;
        durationMs = ResolveDurationMs(entry);
        return SendBannerToPlayer(player, entry, durationMs);
    }

    private void SyncAllPlayers()
    {
        var config = _configMonitor.CurrentValue;
        if (!config.Enabled || !config.DeathCenterAds.Enabled)
        {
            return;
        }

        foreach (var player in _core.PlayerManager.GetAllValidPlayers())
        {
            if (ShouldShowBanner(player))
            {
                EnsureSession(player.PlayerID, player.SteamID);
            }
        }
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

            _testSelector.Reset();
            StopAllSessions();
            SyncAllPlayers();
            _logger.LogInformation(
                "Reloaded DeathCenterAds config: Enabled={Enabled}, ActiveBanners={Count}.",
                newConfig.Enabled && newConfig.DeathCenterAds.Enabled,
                GetActiveEntries(newConfig).Count);
        });
    }

    private HookResult OnPlayerDeathPost(EventPlayerDeath @event)
    {
        if (_disposed)
        {
            return HookResult.Continue;
        }

        var config = _configMonitor.CurrentValue;
        if (!config.Enabled || !config.DeathCenterAds.Enabled)
        {
            return HookResult.Continue;
        }

        var victim = @event.UserIdPlayer;
        if (victim is null || !victim.IsValid || victim.IsFakeClient)
        {
            return HookResult.Continue;
        }

        StartSession(victim.PlayerID, victim.SteamID);
        return HookResult.Continue;
    }

    private HookResult OnPlayerSpawnPost(EventPlayerSpawn @event)
    {
        if (_disposed)
        {
            return HookResult.Continue;
        }

        var player = @event.UserIdPlayer;
        if (player is null || !player.IsValid || player.IsFakeClient)
        {
            return HookResult.Continue;
        }

        var playerId = player.PlayerID;
        var steamId = player.SteamID;
        _core.Scheduler.NextTick(() => SyncPlayerState(playerId, steamId));
        return HookResult.Continue;
    }

    private HookResult OnPlayerTeamPost(EventPlayerTeam @event)
    {
        if (_disposed || @event.Disconnect || @event.IsBot)
        {
            return HookResult.Continue;
        }

        var player = @event.UserIdPlayer;
        if (player is null || !player.IsValid || player.IsFakeClient)
        {
            return HookResult.Continue;
        }

        var playerId = player.PlayerID;
        var steamId = player.SteamID;
        var newTeam = (Team)@event.Team;

        _core.Scheduler.NextTick(() =>
        {
            if (_disposed)
            {
                return;
            }

            var target = _core.PlayerManager.GetPlayer(playerId);
            if (target is null || !target.IsValid || target.IsFakeClient || target.SteamID != steamId)
            {
                StopPlayerSession(playerId);
                return;
            }

            if (newTeam == Team.Spectator || ShouldShowBanner(target))
            {
                EnsureSession(playerId, steamId);
            }
            else
            {
                StopPlayerSession(playerId);
            }
        });

        return HookResult.Continue;
    }

    private void OnClientDisconnected(IOnClientDisconnectedEvent @event)
    {
        StopPlayerSession(@event.PlayerId);
    }

#pragma warning disable CS0618
    private void OnMenuClosed(object? sender, MenuManagerEventArgs e)
    {
        if (_disposed || e.Player is not { } player || !player.IsValid || player.IsFakeClient)
        {
            return;
        }

        var playerId = player.PlayerID;
        var steamId = player.SteamID;

        _core.Scheduler.NextTick(() =>
        {
            if (_disposed)
            {
                return;
            }

            var config = _configMonitor.CurrentValue;
            if (!config.Enabled || !config.DeathCenterAds.Enabled)
            {
                return;
            }

            var target = _core.PlayerManager.GetPlayer(playerId);
            if (target is null || !ShouldShowBanner(target) || target.SteamID != steamId)
            {
                return;
            }

            if (HasOpenMenu(target))
            {
                return;
            }

            if (IsWaitingForMenuClose(playerId))
            {
                StartSession(playerId, steamId);
            }
        });
    }
#pragma warning restore CS0618

    private void SyncPlayerState(int playerId, ulong steamId)
    {
        if (_disposed)
        {
            return;
        }

        var player = _core.PlayerManager.GetPlayer(playerId);
        if (player is null || !player.IsValid || player.IsFakeClient || player.SteamID != steamId)
        {
            StopPlayerSession(playerId);
            return;
        }

        var config = _configMonitor.CurrentValue;
        if (config.Enabled && config.DeathCenterAds.Enabled && ShouldShowBanner(player))
        {
            EnsureSession(playerId, steamId);
        }
        else
        {
            StopPlayerSession(playerId);
        }
    }

    private void EnsureSession(int playerId, ulong steamId)
    {
        lock (_sessionsLock)
        {
            if (_disposed)
            {
                return;
            }

            if (_sessions.TryGetValue(playerId, out var existing) && !existing.Stopped && existing.SteamId == steamId)
            {
                return;
            }
        }

        StartSession(playerId, steamId);
    }

    private void StartSession(int playerId, ulong steamId)
    {
        StopPlayerSession(playerId);

        var session = new PlayerBannerSession
        {
            SteamId = steamId
        };

        lock (_sessionsLock)
        {
            if (_disposed)
            {
                return;
            }

            _sessions[playerId] = session;
        }

        var cts = _core.Scheduler.AddTimer(_ => OnBannerTimerStep(playerId, session));
        _core.Scheduler.StopOnMapChange(cts);

        lock (_sessionsLock)
        {
            if (_disposed || session.Stopped || !_sessions.TryGetValue(playerId, out var current) || !ReferenceEquals(current, session))
            {
                CancelAndDispose(cts);
                return;
            }

            session.Cts = cts;
        }
    }

    private TimerStep OnBannerTimerStep(int playerId, PlayerBannerSession session)
    {
        if (_disposed || !IsActiveSession(playerId, session))
        {
            return TimerStep.Stop();
        }

        var config = _configMonitor.CurrentValue;
        if (!config.Enabled || !config.DeathCenterAds.Enabled)
        {
            RemoveSessionIfCurrent(playerId, session);
            return TimerStep.Stop();
        }

        var player = _core.PlayerManager.GetPlayer(playerId);
        if (player is null || !ShouldShowBanner(player) || player.SteamID != session.SteamId)
        {
            RemoveSessionIfCurrent(playerId, session);
            return TimerStep.Stop();
        }

        if (HasOpenMenu(player))
        {
            session.WaitingForMenuClose = true;
            return TimerStep.WaitForMilliseconds(MenuCheckRetryMs);
        }

        session.WaitingForMenuClose = false;

        var entries = GetActiveEntries(config);
        if (entries.Count == 0)
        {
            RemoveSessionIfCurrent(playerId, session);
            return TimerStep.Stop();
        }

        for (var attempt = 0; attempt < entries.Count; attempt++)
        {
            if (!session.Selector.TryPickNext(entries, out var entry, out _))
            {
                break;
            }

            var durationMs = ResolveDurationMs(entry);
            if (!SendBannerToPlayer(player, entry, durationMs))
            {
                continue;
            }

            return TimerStep.WaitForMilliseconds(durationMs);
        }

        RemoveSessionIfCurrent(playerId, session);
        return TimerStep.Stop();
    }

    private bool HasOpenMenu(IPlayer player)
    {
        if (_core.Menu.GetSession(player) is { IsOpen: true })
        {
            return true;
        }

#pragma warning disable CS0618
        return _core.MenusAPI.GetCurrentMenu(player) is not null;
#pragma warning restore CS0618
    }

    private static bool ShouldShowBanner(IPlayer player)
    {
        if (!player.IsValid || player.IsFakeClient)
        {
            return false;
        }

        var team = player.Controller is not null ? (Team)player.Controller.TeamNum : Team.None;
        if (team == Team.Spectator)
        {
            return true;
        }

        return team is Team.T or Team.CT && !player.IsAlive;
    }

    private bool SendBannerToPlayer(IPlayer player, DeathBannerEntry entry, int durationMs)
    {
        var html = _localization.BuildDeathBannerHtml(entry, player);
        if (string.IsNullOrWhiteSpace(html))
        {
            return false;
        }

        player.SendCenterHTML(html, durationMs);
        return true;
    }

    private static int ResolveDurationMs(DeathBannerEntry entry)
    {
        var raw = entry.DurationMs > 0 ? entry.DurationMs : FallbackBannerDurationMs;
        return Math.Clamp(raw, 500, 60000);
    }

    private bool IsActiveSession(int playerId, PlayerBannerSession session)
    {
        lock (_sessionsLock)
        {
            return !session.Stopped && _sessions.TryGetValue(playerId, out var current) && ReferenceEquals(current, session);
        }
    }

    private bool IsWaitingForMenuClose(int playerId)
    {
        lock (_sessionsLock)
        {
            return _sessions.TryGetValue(playerId, out var current) && !current.Stopped && current.WaitingForMenuClose;
        }
    }

    private void RemoveSessionIfCurrent(int playerId, PlayerBannerSession session)
    {
        CancellationTokenSource? cts = null;
        lock (_sessionsLock)
        {
            if (_sessions.TryGetValue(playerId, out var current) && ReferenceEquals(current, session))
            {
                _sessions.Remove(playerId);
                session.Stopped = true;
                cts = session.Cts;
                session.Cts = null;
            }
        }

        CancelAndDispose(cts);
    }

    private void StopPlayerSession(int playerId)
    {
        CancellationTokenSource? cts = null;
        lock (_sessionsLock)
        {
            if (_sessions.Remove(playerId, out var session))
            {
                session.Stopped = true;
                cts = session.Cts;
                session.Cts = null;
            }
        }

        CancelAndDispose(cts);
    }

    private void StopAllSessions()
    {
        List<CancellationTokenSource?> tokens;
        lock (_sessionsLock)
        {
            tokens = new List<CancellationTokenSource?>(_sessions.Count);
            foreach (var session in _sessions.Values)
            {
                session.Stopped = true;
                tokens.Add(session.Cts);
                session.Cts = null;
            }

            _sessions.Clear();
        }

        foreach (var cts in tokens)
        {
            CancelAndDispose(cts);
        }
    }

    private static void CancelAndDispose(CancellationTokenSource? cts)
    {
        if (cts is null)
        {
            return;
        }

        try
        {
            cts.Cancel();
            cts.Dispose();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    private static List<DeathBannerEntry> GetActiveEntries(BannerAdsConfig config)
    {
        var list = new List<DeathBannerEntry>();
        foreach (var entry in config.DeathCenterAds.Banners)
        {
            if (!entry.Enabled)
            {
                continue;
            }

            var hasValidPayload = entry.HasImage
                ? !string.IsNullOrWhiteSpace(entry.Image.En) || !string.IsNullOrWhiteSpace(entry.Image.Vn)
                : !string.IsNullOrWhiteSpace(entry.Content.En) || !string.IsNullOrWhiteSpace(entry.Content.Vn);

            if (!hasValidPayload)
            {
                continue;
            }

            list.Add(entry);
        }

        return list;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _configSubscription?.Dispose();
        _core.Event.OnClientDisconnected -= _onClientDisconnected;
#pragma warning disable CS0618
        _core.MenusAPI.MenuClosed -= OnMenuClosed;
#pragma warning restore CS0618
        StopAllSessions();

        if (_deathHookGuid != Guid.Empty)
        {
            _core.GameEvent.Unhook(_deathHookGuid);
            _deathHookGuid = Guid.Empty;
        }

        if (_spawnHookGuid != Guid.Empty)
        {
            _core.GameEvent.Unhook(_spawnHookGuid);
            _spawnHookGuid = Guid.Empty;
        }

        if (_teamHookGuid != Guid.Empty)
        {
            _core.GameEvent.Unhook(_teamHookGuid);
            _teamHookGuid = Guid.Empty;
        }
    }
}
