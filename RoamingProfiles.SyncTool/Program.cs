using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace RoamingProfiles.SyncTool;

internal static class Program
{
    private static readonly JsonSerializerOptions PrettyJson = new() { WriteIndented = true };

    private static readonly HttpClient Http = new(
        new HttpClientHandler
        {
            ServerCertificateCustomValidationCallback = (_, _, _, _) => true,
        }
    )
    {
        Timeout = TimeSpan.FromSeconds(20),
    };

    private static string _sptRuntimeDir = @"C:\SPT\SPT_Runtime";
    private static string _settingsPath = Path.Combine(AppContext.BaseDirectory, "roaming-sync-settings.json");

    public static async Task<int> Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        var settings = LoadSettings();
        _sptRuntimeDir = DetectSptRuntimeDir(settings.LocalSptRuntimePath);

        // Non-interactive CLI mode: RoamingProfileSync.exe <push|pull|status> <serverUrl> [profileId] [secret]
        if (args.Length >= 2)
        {
            var cmd = args[0].ToLowerInvariant();
            var url = NormalizeServerUrl(args[1]);
            var profileId = args.Length >= 3 ? args[2] : DetectDefaultProfileId();
            var secret = args.Length >= 4 ? args[3] : settings.DefaultSecret;

            if (string.IsNullOrEmpty(profileId))
            {
                Console.Error.WriteLine("No local profile found in " + Path.Combine(_sptRuntimeDir, "user", "profiles"));
                return 1;
            }

            return cmd switch
            {
                "status" => await RunStatusAsync(url, profileId, secret) ? 0 : 1,
                "push" => await RunPushAsync(url, profileId, secret) ? 0 : 1,
                "pull" => await RunPullAsync(url, profileId, secret) ? 0 : 1,
                _ => PrintUsage(),
            };
        }

        await RunInteractiveAsync(settings);
        return 0;
    }

    private static async Task RunInteractiveAsync(ToolSettings settings)
    {
        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine("============================================================");
        Console.WriteLine("   FIKA ROAMING PROFILES — Ortak Profil Senkron Araci v1.0  ");
        Console.WriteLine("============================================================");
        Console.ResetColor();
        Console.WriteLine($"Yerel SPT_Runtime: {_sptRuntimeDir}");

        var profiles = DiscoverLocalProfiles();
        if (profiles.Count == 0)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"HATA: {Path.Combine(_sptRuntimeDir, "user", "profiles")} icinde profil bulunamadi!");
            Console.ResetColor();
            Console.WriteLine("Devam etmek icin bir tusa basin...");
            Console.ReadKey();
            return;
        }

        // 1. Pick local profile
        LocalProfileSummary selectedProfile;
        if (profiles.Count == 1)
        {
            selectedProfile = profiles[0];
            Console.WriteLine($"\nSecili Profil: {selectedProfile.Nickname} (Lv.{selectedProfile.Level}, {selectedProfile.Side}, id={selectedProfile.ProfileId})");
        }
        else
        {
            Console.WriteLine("\nYerel Profiller:");
            for (int i = 0; i < profiles.Count; i++)
            {
                var p = profiles[i];
                Console.WriteLine($"  [{i + 1}] {p.Nickname} (Lv.{p.Level}, {p.Side}) — {p.ProfileId}");
            }

            Console.Write("Profil secin [1]: ");
            var pick = Console.ReadLine()?.Trim();
            int idx = int.TryParse(pick, out var n) && n >= 1 && n <= profiles.Count ? n - 1 : 0;
            selectedProfile = profiles[idx];
        }

        // 2. Pick or enter friend's server
        Console.WriteLine("\nKayitli Sunucular:");
        for (int i = 0; i < settings.SavedServers.Count; i++)
        {
            var s = settings.SavedServers[i];
            Console.WriteLine($"  [{i + 1}] {s.Name} — {s.Url}");
        }
        Console.WriteLine($"  [N] Yeni sunucu adresi gir (orn. https://25.10.42.8:6969)");
        Console.Write("\nSeciminiz: ");
        var choice = Console.ReadLine()?.Trim();

        SavedServer targetServer;
        if (int.TryParse(choice, out var srvIdx) && srvIdx >= 1 && srvIdx <= settings.SavedServers.Count)
        {
            targetServer = settings.SavedServers[srvIdx - 1];
        }
        else
        {
            Console.Write("Sunucu URL (orn. https://arkadas-ip:6969): ");
            var rawUrl = Console.ReadLine()?.Trim() ?? string.Empty;
            if (string.IsNullOrWhiteSpace(rawUrl)) return;
            var url = NormalizeServerUrl(rawUrl);

            Console.Write("Sunucu adi (orn. Ahmet): ");
            var name = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(name)) name = url;

            Console.Write("Sync Secret (yoksa bos birakin): ");
            var secret = Console.ReadLine()?.Trim() ?? string.Empty;

            targetServer = new SavedServer { Name = name, Url = url, Secret = secret };
            settings.SavedServers.Add(targetServer);
            SaveSettings(settings);
        }

        Console.WriteLine($"\nBaglaniliyor: {targetServer.Name} ({targetServer.Url}) ...");
        var remoteStatus = await FetchRemoteStatusAsync(targetServer.Url, selectedProfile.ProfileId, targetServer.Secret);
        if (remoteStatus == null || !remoteStatus.Ok)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"Sunucuya baglanilamadi veya RoamingProfiles kurulu degil: {remoteStatus?.Error ?? "Connection failed"}");
            Console.ResetColor();
            Console.WriteLine("Kapatmak icin bir tusa basin...");
            Console.ReadKey();
            return;
        }

        // 3. Compare Local vs Remote
        Console.WriteLine("\n--- Durum Karsilastirmasi ---");
        var localTime = DateTimeOffset.FromUnixTimeSeconds(selectedProfile.LastModifiedUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
        Console.WriteLine($"  YEREL PC      : {selectedProfile.Nickname} | Lv.{selectedProfile.Level} | XP: {selectedProfile.Experience:N0} | Guncelleme: {localTime}");

        if (remoteStatus.Exists)
        {
            var remoteTime = DateTimeOffset.FromUnixTimeSeconds(remoteStatus.LastModifiedUnix).ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
            Console.WriteLine($"  UZAK SUNUCU   : {remoteStatus.Nickname} | Lv.{remoteStatus.Level} | XP: {remoteStatus.Experience:N0} | Guncelleme: {remoteTime}");

            if (string.Equals(selectedProfile.Sha256, remoteStatus.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("  -> Iki profil birebir ayni (zaten senkron)!");
                Console.ResetColor();
            }
            else if (remoteStatus.LastModifiedUnix > selectedProfile.LastModifiedUnix)
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("  -> DIKKAT: Uzak sunucudaki profil DAHA YENI! (Once Pull yapmaniz onerilir)");
                Console.ResetColor();
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("  -> Yerel PC'nizdeki profil DAHA YENI. (Push onerilir)");
                Console.ResetColor();
            }
        }
        else
        {
            Console.WriteLine("  UZAK SUNUCU   : (Henuz bu profil yok — Push ile aninda yuklenecek)");
        }

        Console.WriteLine("\nNe yapmak istersiniz?");
        Console.WriteLine("  [1] PUSH + LAUNCH : Yerel profilimi sunucuya yukle ve SPT.Launcher.exe'yi ac");
        Console.WriteLine("  [2] Sadece PUSH   : Yerel profilimi sunucuya yukle");
        Console.WriteLine("  [3] Sadece PULL   : Sunucudaki profili yerel PC'me indir (yedek alinarak)");
        Console.WriteLine("  [Q] Cikis");
        Console.Write("\nSecim [1]: ");
        var action = Console.ReadLine()?.Trim();
        if (string.IsNullOrEmpty(action)) action = "1";

        if (action.Equals("q", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (action == "1" || action == "2")
        {
            var ok = await RunPushAsync(targetServer.Url, selectedProfile.ProfileId, targetServer.Secret);
            if (ok && action == "1")
            {
                LaunchSptLauncher();
            }
        }
        else if (action == "3")
        {
            await RunPullAsync(targetServer.Url, selectedProfile.ProfileId, targetServer.Secret);
        }

        Console.WriteLine("\nBitti! Kapatmak icin bir tusa basin...");
        Console.ReadKey();
    }

    private static async Task<bool> RunStatusAsync(string url, string profileId, string secret)
    {
        var st = await FetchRemoteStatusAsync(url, profileId, secret);
        if (st == null || !st.Ok)
        {
            Console.Error.WriteLine($"Status failed: {st?.Error ?? "unreachable"}");
            return false;
        }

        Console.WriteLine(JsonSerializer.Serialize(st, PrettyJson));
        return true;
    }

    private static async Task<bool> RunPushAsync(string url, string profileId, string secret)
    {
        var profilePath = Path.Combine(_sptRuntimeDir, "user", "profiles", $"{profileId}.json");
        if (!File.Exists(profilePath))
        {
            Console.Error.WriteLine($"Local profile not found: {profilePath}");
            return false;
        }

        var profileJson = await File.ReadAllTextAsync(profilePath, Encoding.UTF8);
        var kbDir = Path.Combine(_sptRuntimeDir, "user", "mods", "KordBreach", "data");
        var kbSeasonalPath = Path.Combine(kbDir, "profiles", $"{profileId}.pvp-season.json");
        var kbPvePath = Path.Combine(kbDir, "profiles", $"{profileId}.pve.json");
        var kbStatePath = Path.Combine(kbDir, "state", $"{profileId}.state.json");

        var reqBody = new UploadReq
        {
            ProfileId = profileId,
            Secret = secret,
            ProfileJson = profileJson,
            KordBreachSeasonalJson = File.Exists(kbSeasonalPath) ? await File.ReadAllTextAsync(kbSeasonalPath, Encoding.UTF8) : null,
            KordBreachPveJson = File.Exists(kbPvePath) ? await File.ReadAllTextAsync(kbPvePath, Encoding.UTF8) : null,
            KordBreachStateJson = File.Exists(kbStatePath) ? await File.ReadAllTextAsync(kbStatePath, Encoding.UTF8) : null,
        };

        var resp = await PostJsonAsync<UploadReq, UploadResp>($"{url}/launcher/roaming-profiles/upload", reqBody);
        if (resp == null || !resp.Ok)
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"PUSH BASARISIZ: {resp?.Error ?? "baglanti hatasi"}");
            Console.ResetColor();
            return false;
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"PUSH BASARILI! '{resp.Nickname}' (Lv.{resp.Level}) uzak sunucuya canli yuklendi.");
        Console.ResetColor();
        return true;
    }

    private static async Task<bool> RunPullAsync(string url, string profileId, string secret)
    {
        var reqBody = new DownloadReq { ProfileId = profileId, Secret = secret, IncludeKordBreach = true };
        var resp = await PostJsonAsync<DownloadReq, DownloadResp>($"{url}/launcher/roaming-profiles/download", reqBody);
        if (resp == null || !resp.Ok || string.IsNullOrWhiteSpace(resp.ProfileJson))
        {
            Console.ForegroundColor = ConsoleColor.Red;
            Console.WriteLine($"PULL BASARISIZ: {resp?.Error ?? "baglanti hatasi"}");
            Console.ResetColor();
            return false;
        }

        var profilesDir = Path.Combine(_sptRuntimeDir, "user", "profiles");
        var backupDir = Path.Combine(_sptRuntimeDir, "user", "mods", "RoamingProfiles", "local-backups", profileId);
        Directory.CreateDirectory(profilesDir);
        Directory.CreateDirectory(backupDir);

        var targetPath = Path.Combine(profilesDir, $"{profileId}.json");
        if (File.Exists(targetPath))
        {
            var stamp = DateTime.UtcNow.ToString("yyyyMMdd_HHmmss");
            File.Copy(targetPath, Path.Combine(backupDir, $"{profileId}_{stamp}.json"), overwrite: true);
        }

        var tmp = targetPath + ".roaming.tmp";
        await File.WriteAllTextAsync(tmp, resp.ProfileJson, Encoding.UTF8);
        File.Move(tmp, targetPath, overwrite: true);

        var kbDir = Path.Combine(_sptRuntimeDir, "user", "mods", "KordBreach", "data");
        if (!string.IsNullOrEmpty(resp.KordBreachSeasonalJson))
        {
            Directory.CreateDirectory(Path.Combine(kbDir, "profiles"));
            await File.WriteAllTextAsync(Path.Combine(kbDir, "profiles", $"{profileId}.pvp-season.json"), resp.KordBreachSeasonalJson, Encoding.UTF8);
        }
        if (!string.IsNullOrEmpty(resp.KordBreachPveJson))
        {
            Directory.CreateDirectory(Path.Combine(kbDir, "profiles"));
            await File.WriteAllTextAsync(Path.Combine(kbDir, "profiles", $"{profileId}.pve.json"), resp.KordBreachPveJson, Encoding.UTF8);
        }
        if (!string.IsNullOrEmpty(resp.KordBreachStateJson))
        {
            Directory.CreateDirectory(Path.Combine(kbDir, "state"));
            await File.WriteAllTextAsync(Path.Combine(kbDir, "state", $"{profileId}.state.json"), resp.KordBreachStateJson, Encoding.UTF8);
        }

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"PULL BASARILI! '{resp.Nickname}' (Lv.{resp.Level}) yerel PC'nize kaydedildi.");
        Console.ResetColor();
        return true;
    }

    private static void LaunchSptLauncher()
    {
        var launcherExe = Path.Combine(_sptRuntimeDir, "SPT.Launcher.exe");
        if (File.Exists(launcherExe))
        {
            Console.WriteLine($"Baslatiliyor: {launcherExe}");
            Process.Start(new ProcessStartInfo { FileName = launcherExe, WorkingDirectory = _sptRuntimeDir, UseShellExecute = true });
        }
    }

    private static async Task<StatusResp?> FetchRemoteStatusAsync(string url, string profileId, string secret)
    {
        return await PostJsonAsync<StatusReq, StatusResp>(
            $"{url}/launcher/roaming-profiles/status",
            new StatusReq { ProfileId = profileId, Secret = secret }
        );
    }

    private static async Task<TResp?> PostJsonAsync<TReq, TResp>(string url, TReq payload)
    {
        try
        {
            var json = JsonSerializer.Serialize(payload);
            using var req = new HttpRequestMessage(HttpMethod.Post, url);
            req.Headers.Add("requestcompressed", "0");
            req.Headers.Add("responsecompressed", "0");
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var resp = await Http.SendAsync(req);
            var body = await resp.Content.ReadAsStringAsync();
            return JsonSerializer.Deserialize<TResp>(body);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"HTTP error ({url}): {ex.Message}");
            return default;
        }
    }

    private static List<LocalProfileSummary> DiscoverLocalProfiles()
    {
        var list = new List<LocalProfileSummary>();
        var dir = Path.Combine(_sptRuntimeDir, "user", "profiles");
        if (!Directory.Exists(dir)) return list;

        foreach (var file in Directory.GetFiles(dir, "*.json"))
        {
            var id = Path.GetFileNameWithoutExtension(file);
            if (id.Length != 24) continue;
            try
            {
                var raw = File.ReadAllText(file, Encoding.UTF8);
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                string nick = id;
                string side = "?";
                int level = 0;
                long xp = 0;

                if (root.TryGetProperty("characters", out var chars)
                    && chars.TryGetProperty("pmc", out var pmc)
                    && pmc.TryGetProperty("Info", out var info))
                {
                    if (info.TryGetProperty("Nickname", out var n)) nick = n.GetString() ?? id;
                    if (info.TryGetProperty("Side", out var s)) side = s.GetString() ?? "?";
                    if (info.TryGetProperty("Level", out var l) && l.ValueKind == JsonValueKind.Number) level = l.GetInt32();
                    if (info.TryGetProperty("Experience", out var e) && e.ValueKind == JsonValueKind.Number) xp = e.GetInt64();
                }

                list.Add(new LocalProfileSummary
                {
                    ProfileId = id,
                    Nickname = nick,
                    Side = side,
                    Level = level,
                    Experience = xp,
                    LastModifiedUnix = new DateTimeOffset(File.GetLastWriteTimeUtc(file)).ToUnixTimeSeconds(),
                    Sha256 = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(raw))),
                });
            }
            catch { /* skip non-profile json */ }
        }

        return list.OrderByDescending(p => p.LastModifiedUnix).ToList();
    }

    private static string? DetectDefaultProfileId() => DiscoverLocalProfiles().FirstOrDefault()?.ProfileId;

    private static string DetectSptRuntimeDir(string? configured)
    {
        if (!string.IsNullOrWhiteSpace(configured) && Directory.Exists(configured))
        {
            return configured;
        }

        var localCandidate = Path.Combine(AppContext.BaseDirectory, "SPT_Runtime");
        if (Directory.Exists(localCandidate))
        {
            return localCandidate;
        }

        return @"C:\SPT\SPT_Runtime";
    }

    private static string NormalizeServerUrl(string raw)
    {
        var url = raw.Trim().TrimEnd('/');
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }

        return url;
    }

    private static ToolSettings LoadSettings()
    {
        try
        {
            if (File.Exists(_settingsPath))
            {
                return JsonSerializer.Deserialize<ToolSettings>(File.ReadAllText(_settingsPath)) ?? new ToolSettings();
            }
        }
        catch { /* ignore */ }

        return new ToolSettings();
    }

    private static void SaveSettings(ToolSettings settings)
    {
        File.WriteAllText(_settingsPath, JsonSerializer.Serialize(settings, PrettyJson));
    }

    private static int PrintUsage()
    {
        Console.WriteLine("Usage: RoamingProfileSync.exe <status|push|pull> <serverUrl> [profileId] [secret]");
        return 1;
    }

    private sealed class ToolSettings
    {
        [JsonPropertyName("localSptRuntimePath")] public string LocalSptRuntimePath { get; set; } = @"C:\SPT\SPT_Runtime";
        [JsonPropertyName("defaultSecret")] public string DefaultSecret { get; set; } = string.Empty;
        [JsonPropertyName("savedServers")] public List<SavedServer> SavedServers { get; set; } = [];
    }

    private sealed class SavedServer
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("url")] public string Url { get; set; } = string.Empty;
        [JsonPropertyName("secret")] public string Secret { get; set; } = string.Empty;
    }

    private sealed class LocalProfileSummary
    {
        public string ProfileId { get; set; } = string.Empty;
        public string Nickname { get; set; } = string.Empty;
        public string Side { get; set; } = string.Empty;
        public int Level { get; set; }
        public long Experience { get; set; }
        public long LastModifiedUnix { get; set; }
        public string Sha256 { get; set; } = string.Empty;
    }

    private sealed class StatusReq
    {
        [JsonPropertyName("profileId")] public string ProfileId { get; set; } = string.Empty;
        [JsonPropertyName("secret")] public string Secret { get; set; } = string.Empty;
    }

    private sealed class StatusResp
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("exists")] public bool Exists { get; set; }
        [JsonPropertyName("nickname")] public string? Nickname { get; set; }
        [JsonPropertyName("level")] public int Level { get; set; }
        [JsonPropertyName("experience")] public long Experience { get; set; }
        [JsonPropertyName("lastModifiedUnix")] public long LastModifiedUnix { get; set; }
        [JsonPropertyName("sha256")] public string? Sha256 { get; set; }
    }

    private sealed class UploadReq
    {
        [JsonPropertyName("profileId")] public string ProfileId { get; set; } = string.Empty;
        [JsonPropertyName("secret")] public string Secret { get; set; } = string.Empty;
        [JsonPropertyName("profileJson")] public string ProfileJson { get; set; } = string.Empty;
        [JsonPropertyName("kordBreachSeasonalJson")] public string? KordBreachSeasonalJson { get; set; }
        [JsonPropertyName("kordBreachPveJson")] public string? KordBreachPveJson { get; set; }
        [JsonPropertyName("kordBreachStateJson")] public string? KordBreachStateJson { get; set; }
    }

    private sealed class UploadResp
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("nickname")] public string? Nickname { get; set; }
        [JsonPropertyName("level")] public int Level { get; set; }
    }

    private sealed class DownloadReq
    {
        [JsonPropertyName("profileId")] public string ProfileId { get; set; } = string.Empty;
        [JsonPropertyName("secret")] public string Secret { get; set; } = string.Empty;
        [JsonPropertyName("includeKordBreach")] public bool IncludeKordBreach { get; set; } = true;
    }

    private sealed class DownloadResp
    {
        [JsonPropertyName("ok")] public bool Ok { get; set; }
        [JsonPropertyName("error")] public string? Error { get; set; }
        [JsonPropertyName("nickname")] public string? Nickname { get; set; }
        [JsonPropertyName("level")] public int Level { get; set; }
        [JsonPropertyName("profileJson")] public string? ProfileJson { get; set; }
        [JsonPropertyName("kordBreachSeasonalJson")] public string? KordBreachSeasonalJson { get; set; }
        [JsonPropertyName("kordBreachPveJson")] public string? KordBreachPveJson { get; set; }
        [JsonPropertyName("kordBreachStateJson")] public string? KordBreachStateJson { get; set; }
    }
}
