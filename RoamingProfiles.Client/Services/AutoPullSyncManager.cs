using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using EFT.Communications;
using Fika.Core.Modding;
using Fika.Core.Modding.Events;
using SPTushonka.Common.Http;
using SPTushonka.Reflection.Il2Cpp;

namespace RoamingProfiles.Client.Services;

public static class AutoPullSyncManager
{
    private static readonly HttpClient Http = new(
        new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(15),
    };

    private static int _syncInProgress;

    public static void Initialize()
    {
        FikaEventDispatcher.SubscribeEvent<FikaGameEndedEvent>(OnFikaGameEnded);
        AppDomain.CurrentDomain.ProcessExit += OnProcessExit;
    }

    public static void Shutdown()
    {
        FikaEventDispatcher.UnsubscribeEvent<FikaGameEndedEvent>(OnFikaGameEnded);
        AppDomain.CurrentDomain.ProcessExit -= OnProcessExit;
    }

    private static void OnFikaGameEnded(FikaGameEndedEvent e)
    {
        if (!ModConfig.Enabled.Value || !ModConfig.AutoPullAfterRaid.Value)
        {
            return;
        }

        if (RequestHandler.IsLocal || string.IsNullOrWhiteSpace(RequestHandler.Host) || string.IsNullOrWhiteSpace(RequestHandler.SessionId))
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            // Give the remote server a brief moment to finish saving post-raid loot/quests
            await Task.Delay(3000);
            await PullFromRemoteAsync("post-raid", notifyInGame: true);
        });
    }

    private static void OnProcessExit(object sender, EventArgs e)
    {
        if (!ModConfig.Enabled.Value || !ModConfig.AutoPullOnExit.Value)
        {
            return;
        }

        if (RequestHandler.IsLocal || string.IsNullOrWhiteSpace(RequestHandler.Host) || string.IsNullOrWhiteSpace(RequestHandler.SessionId))
        {
            return;
        }

        try
        {
            PullFromRemoteAsync("game-exit", notifyInGame: false).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[RoamingProfiles.Client] Exit pull failed: {ex.Message}");
        }
    }

    public static async Task<bool> PullFromRemoteAsync(string reason, bool notifyInGame)
    {
        if (Interlocked.Exchange(ref _syncInProgress, 1) == 1)
        {
            return false;
        }

        try
        {
            var host = RequestHandler.Host?.TrimEnd('/');
            var profileId = RequestHandler.SessionId;
            if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(profileId))
            {
                return false;
            }

            var payload = JsonSerializer.Serialize(
                new DownloadReq
                {
                    ProfileId = profileId,
                    Secret = ModConfig.SyncSecret.Value ?? string.Empty,
                    IncludeKordBreach = ModConfig.SyncKordBreachSeasonal.Value,
                }
            );

            using var req = new HttpRequestMessage(HttpMethod.Post, $"{host}/launcher/roaming-profiles/download");
            req.Headers.Add("requestcompressed", "0");
            req.Headers.Add("responsecompressed", "0");
            req.Content = new StringContent(payload, Encoding.UTF8, "application/json");

            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode)
            {
                Plugin.LogSource?.LogWarning($"[RoamingProfiles.Client] Pull ({reason}) HTTP {(int)resp.StatusCode} from {host}");
                return false;
            }

            var rawResp = await resp.Content.ReadAsStringAsync();
            var data = JsonSerializer.Deserialize<DownloadResp>(rawResp);
            if (data == null || !data.Ok || string.IsNullOrWhiteSpace(data.ProfileJson))
            {
                Plugin.LogSource?.LogWarning($"[RoamingProfiles.Client] Pull ({reason}) failed: {data?.Error ?? "empty response"}");
                return false;
            }

            WriteLocalProfileSafely(profileId, data);

            Plugin.LogSource?.LogInfo(
                $"[RoamingProfiles.Client] Synced '{data.Nickname}' (Lv.{data.Level}) back to local PC ({reason})."
            );

            if (notifyInGame && ModConfig.ShowNotifications.Value)
            {
                MainThread.Post(() =>
                {
                    NotificationManager.DisplayMessageNotification(
                        $"[RoamingProfiles] '{data.Nickname}' (Lv.{data.Level}) synced to your PC!",
                        ENotificationDurationType.Default
                    );
                });
            }

            return true;
        }
        catch (Exception ex)
        {
            Plugin.LogSource?.LogWarning($"[RoamingProfiles.Client] Pull ({reason}) error: {ex.Message}");
            return false;
        }
        finally
        {
            Interlocked.Exchange(ref _syncInProgress, 0);
        }
    }

    private static void WriteLocalProfileSafely(string profileId, DownloadResp data)
    {
        var runtimeDir = ModConfig.LocalSptRuntimePath.Value;
        if (string.IsNullOrWhiteSpace(runtimeDir))
        {
            runtimeDir = @"C:\SPT\SPT_Runtime";
        }

        var profilesDir = Path.Combine(runtimeDir, "user", "profiles");
        var backupDir = Path.Combine(runtimeDir, "user", "mods", "RoamingProfiles", "local-backups", profileId);
        Directory.CreateDirectory(profilesDir);
        Directory.CreateDirectory(backupDir);

        var targetPath = Path.Combine(profilesDir, $"{profileId}.json");
        if (File.Exists(targetPath))
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            File.Copy(targetPath, Path.Combine(backupDir, $"{profileId}_{stamp}.json"), overwrite: true);

            int maxKeep = Math.Max(1, ModConfig.MaxLocalBackups.Value);
            var backups = new DirectoryInfo(backupDir)
                .GetFiles("*.json")
                .OrderByDescending(f => f.LastWriteTimeUtc)
                .ToList();
            for (int i = maxKeep; i < backups.Count; i++)
            {
                try { backups[i].Delete(); } catch { /* ignore */ }
            }
        }

        var tmp = targetPath + ".roaming.tmp";
        File.WriteAllText(tmp, data.ProfileJson, Encoding.UTF8);
        File.Move(tmp, targetPath, overwrite: true);

        if (ModConfig.SyncKordBreachSeasonal.Value)
        {
            var kbDir = Path.Combine(runtimeDir, "user", "mods", "KordBreach", "data");
            if (!string.IsNullOrEmpty(data.KordBreachSeasonalJson))
            {
                Directory.CreateDirectory(Path.Combine(kbDir, "profiles"));
                File.WriteAllText(Path.Combine(kbDir, "profiles", $"{profileId}.pvp-season.json"), data.KordBreachSeasonalJson, Encoding.UTF8);
            }

            if (!string.IsNullOrEmpty(data.KordBreachPveJson))
            {
                Directory.CreateDirectory(Path.Combine(kbDir, "profiles"));
                File.WriteAllText(Path.Combine(kbDir, "profiles", $"{profileId}.pve.json"), data.KordBreachPveJson, Encoding.UTF8);
            }

            if (!string.IsNullOrEmpty(data.KordBreachStateJson))
            {
                Directory.CreateDirectory(Path.Combine(kbDir, "state"));
                File.WriteAllText(Path.Combine(kbDir, "state", $"{profileId}.state.json"), data.KordBreachStateJson, Encoding.UTF8);
            }
        }
    }

    private sealed class DownloadReq
    {
        [JsonPropertyName("profileId")] public string ProfileId { get; set; }
        [JsonPropertyName("secret")] public string Secret { get; set; }
        [JsonPropertyName("includeKordBreach")] public bool IncludeKordBreach { get; set; }
    }

    private sealed class DownloadResp
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string Error { get; set; }
        [JsonPropertyName("nickname")] public string Nickname { get; set; }
        [JsonPropertyName("level")] public int Level { get; set; }
        [JsonPropertyName("profileJson")] public string ProfileJson { get; set; }
        [JsonPropertyName("kordBreachSeasonalJson")] public string KordBreachSeasonalJson { get; set; }
        [JsonPropertyName("kordBreachPveJson")] public string KordBreachPveJson { get; set; }
        [JsonPropertyName("kordBreachStateJson")] public string KordBreachStateJson { get; set; }
    }
}
