using System.Text;
using SwiftlyS2.Shared;
using SwiftlyS2.Shared.Commands;
using SwiftlyS2.Shared.Players;
using SwiftlyS2.Shared.Translation;
using zBannerAds7MC.Config;

namespace zBannerAds7MC.Services;

public sealed class LocalizationService
{
    private const int DefaultImageWidth = 400;
    private const int DefaultImageHeight = 88;

    private readonly ISwiftlyCore _core;

    public LocalizationService(ISwiftlyCore core)
    {
        _core = core;
    }

    public ILocalizer GetPlayerLocalizer(IPlayer? player)
    {
        return player is not null && player.IsValid && !player.IsFakeClient
            ? _core.Translation.GetPlayerLocalizer(player)
            : _core.Localizer;
    }

    public ILocalizer GetContextLocalizer(ICommandContext context)
    {
        return context.IsSentByPlayer && context.Sender is not null && context.Sender.IsValid
            ? _core.Translation.GetPlayerLocalizer(context.Sender)
            : _core.Localizer;
    }

    public string FormatReply(ICommandContext context, string key, params object[] args)
    {
        var localizer = GetContextLocalizer(context);
        var message = args.Length > 0 ? localizer[key, args] : localizer[key];
        return CombineWithPrefix(ResolvePrefix(localizer), message);
    }

    public string FormatChatForPlayer(IPlayer player, string message, bool includePrefix)
    {
        if (!includePrefix)
        {
            return message;
        }

        var localizer = GetPlayerLocalizer(player);
        return CombineWithPrefix(ResolvePrefix(localizer), message);
    }

    public string GetTranslation(ILocalizer localizer, string key, params object[] args)
    {
        return args.Length > 0 ? localizer[key, args] : localizer[key];
    }

    public string ResolveLocalizedText(LocalizedText? localized, IPlayer? player)
    {
        if (localized is null)
        {
            return string.Empty;
        }

        if (IsVietnamese(player) && !string.IsNullOrWhiteSpace(localized.Vn))
        {
            return localized.Vn;
        }

        return !string.IsNullOrWhiteSpace(localized.En) ? localized.En : localized.Vn;
    }

    public string RenderPlaceholders(string template, IPlayer? player)
    {
        if (string.IsNullOrEmpty(template) || !template.Contains('{'))
        {
            return template;
        }

        var hostname = _core.ConVar.FindAsString("hostname")?.ValueAsString ?? "CS2 Server";
        var mapName = _core.Engine.GlobalVars.MapName.Value ?? string.Empty;
        var serverIp = _core.Engine.ServerIP ?? string.Empty;

        var realPlayers = 0;
        var bots = 0;
        var alive = 0;
        var dead = 0;
        var spectators = 0;
        var ctPlayers = 0;
        var tPlayers = 0;

        foreach (var p in _core.PlayerManager.GetAllValidPlayers())
        {
            if (!p.IsValid)
            {
                continue;
            }

            if (p.IsFakeClient)
            {
                bots++;
                continue;
            }

            realPlayers++;
            var team = p.Controller is not null ? (Team)p.Controller.TeamNum : Team.None;
            switch (team)
            {
                case Team.CT:
                    ctPlayers++;
                    if (p.IsAlive) alive++; else dead++;
                    break;
                case Team.T:
                    tPlayers++;
                    if (p.IsAlive) alive++; else dead++;
                    break;
                case Team.Spectator:
                    spectators++;
                    break;
                default:
                    if (p.IsAlive) alive++; else dead++;
                    break;
            }
        }

        var maxPlayers = _core.PlayerManager.MaxPlayers;
        var now = DateTime.Now;

        var playerName = string.Empty;
        var steamId = string.Empty;
        var teamLabel = "NONE";
        var ping = "0";
        var score = "0";
        var mvps = "0";

        if (player is not null && player.IsValid)
        {
            playerName = player.Name;
            steamId = player.SteamID.ToString();
            if (player.Controller is { } ctrl)
            {
                teamLabel = (Team)ctrl.TeamNum switch
                {
                    Team.CT => "CT",
                    Team.T => "T",
                    Team.Spectator => "SPEC",
                    _ => "NONE"
                };
                ping = ctrl.Ping.ToString();
                score = ctrl.Score.ToString();
                mvps = ctrl.MVPs.ToString();
            }
        }

        var sb = new StringBuilder(template);
        sb.Replace("{HOSTNAME}", hostname);
        sb.Replace("{MAP}", mapName);
        sb.Replace("{SERVER_IP}", serverIp);
        sb.Replace("{PLAYERS}", realPlayers.ToString());
        sb.Replace("{MAXPLAYERS}", maxPlayers.ToString());
        sb.Replace("{BOTS}", bots.ToString());
        sb.Replace("{ALIVE}", alive.ToString());
        sb.Replace("{DEAD}", dead.ToString());
        sb.Replace("{SPECTATORS}", spectators.ToString());
        sb.Replace("{CT_PLAYERS}", ctPlayers.ToString());
        sb.Replace("{T_PLAYERS}", tPlayers.ToString());
        sb.Replace("{PLAYER_NAME}", playerName);
        sb.Replace("{STEAMID}", steamId);
        sb.Replace("{TEAM}", teamLabel);
        sb.Replace("{PING}", ping);
        sb.Replace("{SCORE}", score);
        sb.Replace("{MVPS}", mvps);
        sb.Replace("{TIME}", now.ToString("HH:mm"));
        sb.Replace("{DATE}", now.ToString("dd/MM/yyyy"));
        sb.Replace("{DATETIME}", now.ToString("dd/MM/yyyy HH:mm"));
        return sb.ToString();
    }

    public string BuildDeathBannerHtml(DeathBannerEntry entry, IPlayer player)
    {
        if (entry.HasImage)
        {
            var imageUrl = ResolveLocalizedText(entry.Image, player).Trim();
            if (string.IsNullOrWhiteSpace(imageUrl))
            {
                return string.Empty;
            }

            imageUrl = RenderPlaceholders(imageUrl, player);
            var escapedUrl = imageUrl.Replace("\"", "&quot;", StringComparison.Ordinal);
            var width = entry.ImageWidth > 0 ? entry.ImageWidth : DefaultImageWidth;
            var height = entry.ImageHeight > 0 ? entry.ImageHeight : DefaultImageHeight;

            return $"<div><img src=\"{escapedUrl}\" width=\"{width}\" height=\"{height}\"></img></div>";
        }

        var rawHtml = ResolveLocalizedText(entry.Content, player);
        return string.IsNullOrWhiteSpace(rawHtml) ? string.Empty : RenderPlaceholders(rawHtml, player);
    }

    public string ResolvePrefix(ILocalizer localizer)
    {
        var prefix = localizer["prefix"];
        if (!string.IsNullOrEmpty(prefix) && !string.Equals(prefix, "prefix", StringComparison.Ordinal))
        {
            return prefix;
        }

        var serverPrefix = _core.Localizer["prefix"];
        if (!string.IsNullOrEmpty(serverPrefix) && !string.Equals(serverPrefix, "prefix", StringComparison.Ordinal))
        {
            return serverPrefix;
        }

        return string.Empty;
    }

    public static string CombineWithPrefix(string prefix, string message)
    {
        if (string.IsNullOrEmpty(prefix))
        {
            return message;
        }

        if (string.IsNullOrEmpty(message))
        {
            return prefix;
        }

        if (message.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            return message;
        }

        return HasTrailingSpace(prefix) || char.IsWhiteSpace(message[0])
            ? $"{prefix}{message}"
            : $"{prefix} {message}";
    }

    private static bool HasTrailingSpace(string prefix)
    {
        if (char.IsWhiteSpace(prefix[^1]))
        {
            return true;
        }

        if (prefix.EndsWith(']'))
        {
            var openIndex = prefix.LastIndexOf('[');
            if (openIndex > 0 && char.IsWhiteSpace(prefix[openIndex - 1]))
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsVietnamese(IPlayer? player)
    {
        if (player is null || !player.IsValid || player.IsFakeClient)
        {
            return false;
        }

        var lang = player.PlayerLanguage;
        return lang.Equals(Language.Vietnamese) ||
               string.Equals(lang.Value, "vn", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(lang.Value, "vi", StringComparison.OrdinalIgnoreCase);
    }
}
