using RoamingProfiles.Server.Models;
using RoamingProfiles.Server.Services;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common;
using SPTarkov.Server.Core.Utils;

namespace RoamingProfiles.Server.Routers;

/// <summary>
/// Mounted under /launcher/roaming-profiles/* so SPT 5.0's SptHttpListener accepts plain JSON
/// without EFT's request-body shuffling (see SptHttpListener.ShouldShuffleRequest).
/// </summary>
[Injectable(TypePriority = OnLoadOrder.Routers + 50)]
public sealed class RoamingProfilesRouter(
    JsonUtil jsonUtil,
    HttpResponseUtil httpResponseUtil,
    ProfileSyncService syncService
)
    : StaticRouter(
        jsonUtil,
        [
            new RouteAction<EmptyRequestData>(
                "/launcher/roaming-profiles/ping",
                (url, info, sessionID, output, cancellationToken) =>
                    new ValueTask<string>(httpResponseUtil.NoBody(syncService.Ping()))
            ),
            new RouteAction<RoamingStatusRequest>(
                "/launcher/roaming-profiles/status",
                async (url, info, sessionID, output, cancellationToken) =>
                    httpResponseUtil.NoBody(await syncService.GetStatusAsync(info, cancellationToken))
            ),
            new RouteAction<RoamingUploadRequest>(
                "/launcher/roaming-profiles/upload",
                async (url, info, sessionID, output, cancellationToken) =>
                    httpResponseUtil.NoBody(await syncService.UploadProfileAsync(info, cancellationToken))
            ),
            new RouteAction<RoamingDownloadRequest>(
                "/launcher/roaming-profiles/download",
                async (url, info, sessionID, output, cancellationToken) =>
                    httpResponseUtil.NoBody(await syncService.DownloadProfileAsync(info, cancellationToken))
            ),
        ]
    )
{ }
