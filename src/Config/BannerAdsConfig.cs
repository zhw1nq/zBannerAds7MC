namespace zBannerAds7MC.Config;

public sealed class BannerAdsConfig
{
    public bool Enabled { get; set; } = true;
    public ChatAdsConfig ChatAds { get; set; } = new();
    public DeathCenterAdsConfig DeathCenterAds { get; set; } = new();
    public PermissionsConfig Permissions { get; set; } = new();
}

public sealed class ChatAdsConfig
{
    public bool Enabled { get; set; } = true;
    public float IntervalSeconds { get; set; } = 30.0f;
    public int MinPlayers { get; set; } = 1;
    public bool ShowPrefix { get; set; } = true;
    public List<ChatAdEntry> Messages { get; set; } = new();
}

public sealed class DeathCenterAdsConfig
{
    public bool Enabled { get; set; } = true;
    public List<DeathBannerEntry> Banners { get; set; } = new();
}

public sealed class ChatAdEntry
{
    public bool Enabled { get; set; } = true;
    public LocalizedText Content { get; set; } = new();
}

public sealed class DeathBannerEntry
{
    public bool Enabled { get; set; } = true;
    public bool HasImage { get; set; }
    public int DurationMs { get; set; } = 5000;
    public int ImageWidth { get; set; }
    public int ImageHeight { get; set; }
    public LocalizedText Image { get; set; } = new();
    public LocalizedText Content { get; set; } = new();
}

public sealed class LocalizedText
{
    public string En { get; set; } = string.Empty;
    public string Vn { get; set; } = string.Empty;
}

public sealed class PermissionsConfig
{
    public string Test { get; set; } = "admin.ads.test";
    public string Status { get; set; } = "admin.ads.status";
}
