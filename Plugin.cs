using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using SentinelCore.UI;

namespace SentinelDuo;

public sealed class Plugin : IDalamudPlugin
{
    private readonly Feature feature;
    private readonly Dalamud.Plugin.Ipc.ICallGateProvider<bool>? openInvite;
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
        INotificationManager notificationManager, IDutyState duty, IPartyList party)
    {
        var settings = pi.GetPluginConfig() as Settings ?? new Settings();
        void Save() => pi.SavePluginConfig(settings);
        feature = new Feature(settings, Save, pi, framework, clientState, playerState, objectTable, gameInventory, dataManager, unlockState, condition, notificationManager, duty, party);
        try
        {
            host = new SentinelHost(pi, commands, "SentinelDuo", "Sentinel Duo", "/sduo",
                settings, Save, feature.Pages, feature.Draw, feature.ExtraDraw, feature.Command,
                feature.Summary);
            try
            {
                var gate = pi.GetIpcProvider<bool>("Sentinel.SentinelDuo.OpenInvite.v1");
                gate.RegisterFunc(() =>
                {
                    if (!framework.IsInFrameworkUpdateThread) return false;
                    feature.Command("together");
                    host.Reveal();
                    return true;
                });
                openInvite = gate;
            }
            catch { /* Hub is optional. Invitations always need a local click. */ }
        }
        catch { feature.Dispose(); throw; }
    }

    public void Dispose()
    {
        try { openInvite?.UnregisterFunc(); } catch { }
        try { host.Dispose(); }
        finally { feature.Dispose(); }
    }
}
