using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelDuo;

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly SentinelHost host;

    public Plugin(IDalamudPluginInterface pi, ICommandManager commands,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        IObjectTable objectTable,
        IGameInventory gameInventory,
        IDataManager dataManager,
        IUnlockState unlockState,
        ICondition condition,
        INotificationManager notificationManager)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new Settings();
        void Save() => pi.SavePluginConfig(settings);
        feature = new Feature(settings, Save, pi, framework, clientState, playerState, objectTable, gameInventory, dataManager, unlockState, condition, notificationManager);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelDuo", "Sentinel Duo", "/sduo",
                settings, Save, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command,
                feature.Summary);
        }
        catch { feature.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { host.Dispose(); }
        finally { feature.Dispose(); }
    }
}
