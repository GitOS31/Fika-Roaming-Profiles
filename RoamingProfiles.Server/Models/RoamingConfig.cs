using System.Text.Json.Serialization;

namespace RoamingProfiles.Server.Models;

public sealed class RoamingConfig
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// Optional shared password. Leave empty for trusted friend groups on VPN/LAN (Radmin/ZeroTier/Tailscale).
    /// </summary>
    [JsonPropertyName("syncSecret")]
    public string SyncSecret { get; set; } = string.Empty;

    [JsonPropertyName("allowUploadNewProfiles")]
    public bool AllowUploadNewProfiles { get; set; } = true;

    [JsonPropertyName("allowOverwriteExistingProfiles")]
    public bool AllowOverwriteExistingProfiles { get; set; } = true;

    [JsonPropertyName("syncKordBreachSeasonalData")]
    public bool SyncKordBreachSeasonalData { get; set; } = true;

    [JsonPropertyName("maxBackupsPerProfile")]
    public int MaxBackupsPerProfile { get; set; } = 10;

    [JsonPropertyName("verboseLogging")]
    public bool VerboseLogging { get; set; } = true;
}
