using RoamingProfiles.Server.Services;
using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;

namespace RoamingProfiles.Server;

[Injectable(TypePriority = OnLoadOrder.PostLoad + 50)]
public sealed class RoamingProfilesMod(
    ISptLogger<RoamingProfilesMod> logger,
    ProfileSyncService syncService
) : IOnLoad
{
    public Task OnLoadAsync(CancellationToken cancellationToken = default)
    {
        syncService.Initialize();

        var authMode = string.IsNullOrEmpty(syncService.Config.SyncSecret) ? "Open (LAN/VPN)" : "Secret-Protected";
        logger.Success("============================================================");
        logger.Success($"[RoamingProfiles] Ready! Endpoints: /launcher/roaming-profiles/* | Auth: {authMode}");
        logger.Success("============================================================");

        return Task.CompletedTask;
    }
}
