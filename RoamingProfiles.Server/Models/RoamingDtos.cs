using System.Text.Json.Serialization;
using SPTarkov.Server.Core.Models.Utils;

namespace RoamingProfiles.Server.Models;

public sealed record RoamingPingResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; } = true;

    [JsonPropertyName("modVersion")]
    public string ModVersion { get; set; } = "1.0.0";

    [JsonPropertyName("requiresSecret")]
    public bool RequiresSecret { get; set; }

    [JsonPropertyName("hasKordBreach")]
    public bool HasKordBreach { get; set; }
}

public sealed record RoamingStatusRequest : IRequestData
{
    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("secret")]
    public string? Secret { get; set; }
}

public sealed record RoamingStatusResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("exists")]
    public bool Exists { get; set; }

    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("username")]
    public string? Username { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("side")]
    public string? Side { get; set; }

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("experience")]
    public long Experience { get; set; }

    [JsonPropertyName("lastModifiedUnix")]
    public long LastModifiedUnix { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("hasKordBreachSeasonal")]
    public bool HasKordBreachSeasonal { get; set; }
}

public sealed record RoamingUploadRequest : IRequestData
{
    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("secret")]
    public string? Secret { get; set; }

    [JsonPropertyName("profileJson")]
    public string? ProfileJson { get; set; }

    [JsonPropertyName("kordBreachSeasonalJson")]
    public string? KordBreachSeasonalJson { get; set; }

    [JsonPropertyName("kordBreachPveJson")]
    public string? KordBreachPveJson { get; set; }

    [JsonPropertyName("kordBreachStateJson")]
    public string? KordBreachStateJson { get; set; }
}

public sealed record RoamingUploadResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("backedUpPrevious")]
    public bool BackedUpPrevious { get; set; }
}

public sealed record RoamingDownloadRequest : IRequestData
{
    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("secret")]
    public string? Secret { get; set; }

    [JsonPropertyName("includeKordBreach")]
    public bool IncludeKordBreach { get; set; } = true;
}

public sealed record RoamingDownloadResponse
{
    [JsonPropertyName("ok")]
    public bool Ok { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("profileId")]
    public string? ProfileId { get; set; }

    [JsonPropertyName("nickname")]
    public string? Nickname { get; set; }

    [JsonPropertyName("level")]
    public int Level { get; set; }

    [JsonPropertyName("lastModifiedUnix")]
    public long LastModifiedUnix { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonPropertyName("profileJson")]
    public string? ProfileJson { get; set; }

    [JsonPropertyName("kordBreachSeasonalJson")]
    public string? KordBreachSeasonalJson { get; set; }

    [JsonPropertyName("kordBreachPveJson")]
    public string? KordBreachPveJson { get; set; }

    [JsonPropertyName("kordBreachStateJson")]
    public string? KordBreachStateJson { get; set; }
}
