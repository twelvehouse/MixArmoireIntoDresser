using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using MixArmoireIntoDresser.Core;
#if DEBUG
using MixArmoireIntoDresser.Observation;
#endif

namespace MixArmoireIntoDresser;

public sealed class Plugin : IDalamudPlugin {
    internal static IDalamudPluginInterface PluginInterface { get; private set; } = null!;

#if DEBUG
    private static ObservationCommands? observation;
#endif
    private static CabinetSource? cabinetSource;
    private static DresserMixer? dresserMixer;

    private readonly WindowSystem windowSystem = new("MixArmoireIntoDresser");
    private readonly ConfigWindow configWindow;

    public Plugin(IDalamudPluginInterface pluginInterface) {
        PluginInterface = pluginInterface;

        var configuration = Configuration.Load();

        cabinetSource = new CabinetSource();
        dresserMixer = new DresserMixer(cabinetSource, configuration);
        configWindow = new ConfigWindow(configuration, cabinetSource);

        windowSystem.AddWindow(configWindow);

        pluginInterface.UiBuilder.Draw += windowSystem.Draw;
        pluginInterface.UiBuilder.OpenConfigUi += configWindow.Toggle;
        pluginInterface.UiBuilder.OpenMainUi += configWindow.Toggle;

#if DEBUG
        observation = new ObservationCommands();
#endif
    }

    // Runs inline when already on the framework thread and marshals onto it otherwise, so teardown
    // reaches the nodes on the right thread without ever waiting on the thread it is running on.
    public void Dispose() {
        PluginInterface.UiBuilder.Draw -= windowSystem.Draw;
        PluginInterface.UiBuilder.OpenConfigUi -= configWindow.Toggle;
        PluginInterface.UiBuilder.OpenMainUi -= configWindow.Toggle;

        windowSystem.RemoveAllWindows();

        IFramework.Get().RunOnFrameworkThread(DisposeCore).GetAwaiter().GetResult();
    }

    private static void DisposeCore() {
#if DEBUG
        observation?.Dispose();
        observation = null;
#endif
        dresserMixer?.Dispose();
        dresserMixer = null;
        cabinetSource?.Dispose();
        cabinetSource = null;
    }
}
