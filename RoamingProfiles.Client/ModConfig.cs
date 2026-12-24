using BepInEx.Configuration;

namespace RoamingProfiles.Client;

public static class ModConfig
{
    public static ConfigEntry<bool> Enabled { get; private set; }
    public static ConfigEntry<bool> AutoPullAfterRaid { get; private set; }
    public static ConfigEntry<bool> AutoPullOnExit { get; private set; }
    public static ConfigEntry<string> LocalSptRuntimePath { get; private set; }
    public static ConfigEntry<string> SyncSecret { get; private set; }
    public static ConfigEntry<bool> SyncKordBreachSeasonal { get; private set; }
    public static ConfigEntry<int> MaxLocalBackups { get; private set; }
    public static ConfigEntry<bool> ShowNotifications { get; private set; }

    public static void Init(ConfigFile config)
    {
        const string section = "Roaming Profiles Auto-Sync";

        Enabled = config.Bind(
            section,
            "Enabled",
            true,
            "Automatically pull your updated profile back to your local PC when playing on a remote friend's SPT/Fika server."
        );

        AutoPullAfterRaid = config.Bind(
            section,
            "Auto Pull After Raid",
            true,
            "Pull your updated profile from the remote server back to your local PC shortly after each raid ends."
        );

        AutoPullOnExit = config.Bind(
            section,
            "Auto Pull On Game Exit",
            true,
            "Pull your latest profile (including hideout/stash/trader changes) when closing the game."
        );

        LocalSptRuntimePath = config.Bind(
            section,
            "Local SPT_Runtime Path",
            @"C:\SPT\SPT_Runtime",
            "Path to your own PC's SPT_Runtime folder where your local user/profiles/<id>.json lives."
        );

        SyncSecret = config.Bind(
            section,
            "Sync Secret",
            string.Empty,
            "Optional shared password if your friend's server configured syncSecret in RoamingProfiles config.json."
        );

        SyncKordBreachSeasonal = config.Bind(
            section,
            "Sync Kord Breach Seasonal Profile",
            true,
            "Also pull Kord Breach seasonal profile files if present on the remote server."
        );

        MaxLocalBackups = config.Bind(
            section,
            "Max Local Backups",
            10,
            new ConfigDescription("Number of rolling local profile backups to keep before overwriting.", new AcceptableValueRange<int>(1, 50))
        );

        ShowNotifications = config.Bind(
            section,
            "Show In-Game Notifications",
            true,
            "Display an in-game notification when your profile syncs back to your local PC."
        );
    }
}
