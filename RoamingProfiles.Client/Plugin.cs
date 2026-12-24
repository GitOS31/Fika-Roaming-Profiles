using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using RoamingProfiles.Client.Services;
using SPTushonka.Common.Http;

namespace RoamingProfiles.Client;

[BepInDependency("com.fika.core", BepInDependency.DependencyFlags.SoftDependency)]
[BepInPlugin("com.gitos31.roamingprofiles.client", "Fika Roaming Profiles Client", "1.0.0")]
public sealed class Plugin : BasePlugin
{
    internal static ManualLogSource LogSource { get; private set; }

    public override void Load()
    {
        LogSource = Log;
        ModConfig.Init(Config);
        AutoPullSyncManager.Initialize();

        var mode = RequestHandler.IsLocal ? "Local server (auto-pull idle)" : $"Remote server ({RequestHandler.Host}) — auto-pull ACTIVE";
        LogSource.LogInfo($"[RoamingProfiles.Client] Loaded! {mode}");
    }

    public override bool Unload()
    {
        AutoPullSyncManager.Shutdown();
        return true;
    }
}
