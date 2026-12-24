using System.Collections.Concurrent;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using RoamingProfiles.Server.Models;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.Models.Common;
using SPTarkov.Server.Core.Servers;
using Path = System.IO.Path;

namespace RoamingProfiles.Server.Services;

[Injectable(InjectionType.Singleton)]
public sealed class ProfileSyncService(
    ISptLogger<ProfileSyncService> logger,
    SaveServer saveServer
)
{
    private static readonly JsonSerializerOptions PrettyOptions = new() { WriteIndented = true };
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _profileLocks = new();

    private string _modDir = string.Empty;
    private string _backupDir = string.Empty;
    private string _profilesDir = string.Empty;
    private string _kordBreachDataDir = string.Empty;

    public RoamingConfig Config { get; private set; } = new();

    public void Initialize()
    {
        _modDir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location) ?? AppContext.BaseDirectory;
        _backupDir = Path.Combine(_modDir, "backups");
        _profilesDir = Path.GetFullPath("user/profiles");
        _kordBreachDataDir = Path.GetFullPath("user/mods/KordBreach/data");

        Directory.CreateDirectory(_backupDir);
        Directory.CreateDirectory(_profilesDir);

        LoadConfig();
    }

    private void LoadConfig()
    {
        var cfgPath = Path.Combine(_modDir, "config.json");
        try
        {
            if (File.Exists(cfgPath))
            {
                Config = JsonSerializer.Deserialize<RoamingConfig>(File.ReadAllText(cfgPath)) ?? new RoamingConfig();
            }
            else
            {
                Config = new RoamingConfig();
                File.WriteAllText(cfgPath, JsonSerializer.Serialize(Config, PrettyOptions));
            }
        }
        catch (Exception ex)
        {
            logger.Warning($"[RoamingProfiles] Failed reading config.json, using defaults: {ex.Message}");
            Config = new RoamingConfig();
        }
    }

    public RoamingPingResponse Ping()
    {
        return new RoamingPingResponse
        {
            Ok = Config.Enabled,
            ModVersion = "1.0.0",
            RequiresSecret = !string.IsNullOrEmpty(Config.SyncSecret),
            HasKordBreach = Directory.Exists(Path.GetFullPath("user/mods/KordBreach")),
        };
    }

    public async Task<RoamingStatusResponse> GetStatusAsync(RoamingStatusRequest req, CancellationToken ct)
    {
        if (!ValidateAuth(req.Secret, out var authErr))
        {
            return new RoamingStatusResponse { Ok = false, Error = authErr };
        }

        if (!TryValidateProfileId(req.ProfileId, out var mongoId, out var idErr))
        {
            return new RoamingStatusResponse { Ok = false, Error = idErr };
        }

        var profilePath = GetProfileFilePath(req.ProfileId!);
        if (saveServer.ProfileExists(mongoId))
        {
            await saveServer.SaveProfileAsync(mongoId, ct);
        }

        if (!File.Exists(profilePath))
        {
            return new RoamingStatusResponse
            {
                Ok = true,
                Exists = false,
                ProfileId = req.ProfileId,
            };
        }

        var raw = await File.ReadAllTextAsync(profilePath, ct);
        var (username, nickname, side, level, xp) = ExtractSummary(raw);
        var lastMod = new DateTimeOffset(File.GetLastWriteTimeUtc(profilePath)).ToUnixTimeSeconds();
        var sha = ComputeSha256(raw);

        return new RoamingStatusResponse
        {
            Ok = true,
            Exists = true,
            ProfileId = req.ProfileId,
            Username = username,
            Nickname = nickname,
            Side = side,
            Level = level,
            Experience = xp,
            LastModifiedUnix = lastMod,
            Sha256 = sha,
            HasKordBreachSeasonal = File.Exists(GetKordBreachSeasonalPath(req.ProfileId!)),
        };
    }

    public async Task<RoamingUploadResponse> UploadProfileAsync(RoamingUploadRequest req, CancellationToken ct)
    {
        if (!ValidateAuth(req.Secret, out var authErr))
        {
            return new RoamingUploadResponse { Ok = false, Error = authErr };
        }

        if (!TryValidateProfileId(req.ProfileId, out var mongoId, out var idErr))
        {
            return new RoamingUploadResponse { Ok = false, Error = idErr };
        }

        if (string.IsNullOrWhiteSpace(req.ProfileJson))
        {
            return new RoamingUploadResponse { Ok = false, Error = "profileJson is empty." };
        }

        // Validate that uploaded JSON is well-formed and matches the requested profileId
        try
        {
            var node = JsonNode.Parse(req.ProfileJson);
            var jsonId = node?["info"]?["id"]?.GetValue<string>();
            if (node is null || (!string.IsNullOrEmpty(jsonId) && !string.Equals(jsonId, req.ProfileId, StringComparison.OrdinalIgnoreCase)))
            {
                return new RoamingUploadResponse { Ok = false, Error = "Profile JSON info.id does not match profileId." };
            }
        }
        catch (Exception ex)
        {
            return new RoamingUploadResponse { Ok = false, Error = $"Invalid profile JSON: {ex.Message}" };
        }

        var profileLock = _profileLocks.GetOrAdd(req.ProfileId!, _ => new SemaphoreSlim(1, 1));
        await profileLock.WaitAsync(ct);
        try
        {
            var profilePath = GetProfileFilePath(req.ProfileId!);
            var existed = File.Exists(profilePath) || saveServer.ProfileExists(mongoId);

            if (!existed && !Config.AllowUploadNewProfiles)
            {
                return new RoamingUploadResponse { Ok = false, Error = "Uploading new profiles is disabled on this server." };
            }

            if (existed && !Config.AllowOverwriteExistingProfiles)
            {
                return new RoamingUploadResponse { Ok = false, Error = "Overwriting existing profiles is disabled on this server." };
            }

            bool backedUp = false;
            if (File.Exists(profilePath))
            {
                BackupProfileFile(req.ProfileId!, profilePath);
                backedUp = true;
            }

            // Atomic write via temp file
            var tmpPath = profilePath + ".roaming.tmp";
            await File.WriteAllTextAsync(tmpPath, req.ProfileJson, Encoding.UTF8, ct);
            File.Move(tmpPath, profilePath, overwrite: true);

            // Optional Kord Breach seasonal data sync
            if (Config.SyncKordBreachSeasonalData)
            {
                await WriteOptionalKordBreachFilesAsync(req, ct);
            }

            // Hot-reload directly into SaveServer RAM so SPT.Launcher sees it immediately without server restart!
            saveServer.DeleteProfileById(mongoId);
            await saveServer.LoadProfileAsync(mongoId, ct);

            var (_, nickname, _, level, _) = ExtractSummary(req.ProfileJson);
            var sha = ComputeSha256(req.ProfileJson);

            if (Config.VerboseLogging)
            {
                logger.Success($"[RoamingProfiles] Uploaded & hot-loaded profile '{nickname}' (Lv.{level}, id={req.ProfileId})");
            }

            return new RoamingUploadResponse
            {
                Ok = true,
                ProfileId = req.ProfileId,
                Nickname = nickname,
                Level = level,
                Sha256 = sha,
                BackedUpPrevious = backedUp,
            };
        }
        finally
        {
            profileLock.Release();
        }
    }

    public async Task<RoamingDownloadResponse> DownloadProfileAsync(RoamingDownloadRequest req, CancellationToken ct)
    {
        if (!ValidateAuth(req.Secret, out var authErr))
        {
            return new RoamingDownloadResponse { Ok = false, Error = authErr };
        }

        if (!TryValidateProfileId(req.ProfileId, out var mongoId, out var idErr))
        {
            return new RoamingDownloadResponse { Ok = false, Error = idErr };
        }

        var profileLock = _profileLocks.GetOrAdd(req.ProfileId!, _ => new SemaphoreSlim(1, 1));
        await profileLock.WaitAsync(ct);
        try
        {
            if (saveServer.ProfileExists(mongoId))
            {
                await saveServer.SaveProfileAsync(mongoId, ct);
            }

            var profilePath = GetProfileFilePath(req.ProfileId!);
            if (!File.Exists(profilePath))
            {
                return new RoamingDownloadResponse { Ok = false, Error = $"Profile '{req.ProfileId}' not found on this server." };
            }

            var raw = await File.ReadAllTextAsync(profilePath, ct);
            var (_, nickname, _, level, _) = ExtractSummary(raw);
            var lastMod = new DateTimeOffset(File.GetLastWriteTimeUtc(profilePath)).ToUnixTimeSeconds();
            var sha = ComputeSha256(raw);

            string? kbSeasonal = null;
            string? kbPve = null;
            string? kbState = null;

            if (req.IncludeKordBreach && Config.SyncKordBreachSeasonalData)
            {
                var sPath = GetKordBreachSeasonalPath(req.ProfileId!);
                if (File.Exists(sPath)) kbSeasonal = await File.ReadAllTextAsync(sPath, ct);

                var pPath = GetKordBreachPvePath(req.ProfileId!);
                if (File.Exists(pPath)) kbPve = await File.ReadAllTextAsync(pPath, ct);

                var stPath = GetKordBreachStatePath(req.ProfileId!);
                if (File.Exists(stPath)) kbState = await File.ReadAllTextAsync(stPath, ct);
            }

            if (Config.VerboseLogging)
            {
                logger.Info($"[RoamingProfiles] Served profile download for '{nickname}' (Lv.{level}, id={req.ProfileId})");
            }

            return new RoamingDownloadResponse
            {
                Ok = true,
                ProfileId = req.ProfileId,
                Nickname = nickname,
                Level = level,
                LastModifiedUnix = lastMod,
                Sha256 = sha,
                ProfileJson = raw,
                KordBreachSeasonalJson = kbSeasonal,
                KordBreachPveJson = kbPve,
                KordBreachStateJson = kbState,
            };
        }
        finally
        {
            profileLock.Release();
        }
    }

    private async Task WriteOptionalKordBreachFilesAsync(RoamingUploadRequest req, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(req.KordBreachSeasonalJson)
            && string.IsNullOrEmpty(req.KordBreachPveJson)
            && string.IsNullOrEmpty(req.KordBreachStateJson))
        {
            return;
        }

        var kbProfilesDir = Path.Combine(_kordBreachDataDir, "profiles");
        var kbStateDir = Path.Combine(_kordBreachDataDir, "state");
        Directory.CreateDirectory(kbProfilesDir);
        Directory.CreateDirectory(kbStateDir);

        if (!string.IsNullOrEmpty(req.KordBreachSeasonalJson))
        {
            await File.WriteAllTextAsync(GetKordBreachSeasonalPath(req.ProfileId!), req.KordBreachSeasonalJson, Encoding.UTF8, ct);
        }

        if (!string.IsNullOrEmpty(req.KordBreachPveJson))
        {
            await File.WriteAllTextAsync(GetKordBreachPvePath(req.ProfileId!), req.KordBreachPveJson, Encoding.UTF8, ct);
        }

        if (!string.IsNullOrEmpty(req.KordBreachStateJson))
        {
            await File.WriteAllTextAsync(GetKordBreachStatePath(req.ProfileId!), req.KordBreachStateJson, Encoding.UTF8, ct);
        }
    }

    private void BackupProfileFile(string profileId, string sourcePath)
    {
        var profileBackupDir = Path.Combine(_backupDir, profileId);
        Directory.CreateDirectory(profileBackupDir);

        var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
        var dest = Path.Combine(profileBackupDir, $"{profileId}_{stamp}.json");
        File.Copy(sourcePath, dest, overwrite: true);

        int maxKeep = Math.Max(1, Config.MaxBackupsPerProfile);
        var files = new DirectoryInfo(profileBackupDir)
            .GetFiles("*.json")
            .OrderByDescending(f => f.LastWriteTimeUtc)
            .ToList();

        for (int i = maxKeep; i < files.Count; i++)
        {
            try { files[i].Delete(); } catch { /* ignore */ }
        }
    }

    private bool ValidateAuth(string? secret, out string? error)
    {
        if (!Config.Enabled)
        {
            error = "RoamingProfiles is disabled on this server.";
            return false;
        }

        if (!string.IsNullOrEmpty(Config.SyncSecret) && !string.Equals(Config.SyncSecret, secret, StringComparison.Ordinal))
        {
            error = "Invalid syncSecret.";
            return false;
        }

        error = null;
        return true;
    }

    private static bool TryValidateProfileId(string? profileId, out MongoId mongoId, out string? error)
    {
        mongoId = default;
        if (string.IsNullOrWhiteSpace(profileId) || !MongoId.IsValidMongoId(profileId))
        {
            error = "Invalid MongoId profileId.";
            return false;
        }

        mongoId = new MongoId(profileId);
        error = null;
        return true;
    }

    private static (string? Username, string? Nickname, string? Side, int Level, long Xp) ExtractSummary(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            string? username = root.TryGetProperty("info", out var info) && info.TryGetProperty("username", out var u) ? u.GetString() : null;
            string? nickname = null;
            string? side = null;
            int level = 0;
            long xp = 0;

            if (root.TryGetProperty("characters", out var chars)
                && chars.TryGetProperty("pmc", out var pmc)
                && pmc.TryGetProperty("Info", out var pmcInfo))
            {
                if (pmcInfo.TryGetProperty("Nickname", out var n)) nickname = n.GetString();
                if (pmcInfo.TryGetProperty("Side", out var s)) side = s.GetString();
                if (pmcInfo.TryGetProperty("Level", out var l) && l.ValueKind == JsonValueKind.Number) level = l.GetInt32();
                if (pmcInfo.TryGetProperty("Experience", out var e) && e.ValueKind == JsonValueKind.Number) xp = e.GetInt64();
            }

            return (username, nickname, side, level, xp);
        }
        catch
        {
            return (null, null, null, 0, 0);
        }
    }

    private static string ComputeSha256(string content)
    {
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexStringLower(hash);
    }

    private string GetProfileFilePath(string profileId) => Path.Combine(_profilesDir, $"{profileId}.json");
    private string GetKordBreachSeasonalPath(string profileId) => Path.Combine(_kordBreachDataDir, "profiles", $"{profileId}.pvp-season.json");
    private string GetKordBreachPvePath(string profileId) => Path.Combine(_kordBreachDataDir, "profiles", $"{profileId}.pve.json");
    private string GetKordBreachStatePath(string profileId) => Path.Combine(_kordBreachDataDir, "state", $"{profileId}.state.json");
}
