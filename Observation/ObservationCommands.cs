using Dalamud.Game.Command;
using Dalamud.Plugin.Services;

namespace MixArmoireIntoDresser.Observation;

internal sealed class ObservationCommands : IDisposable {
    private const string Command = "/mixarmoire";
    private const string Usage = "Usage: /mixarmoire dump <state|prismbox|cabinet|plate|nodes> | watch <on|off> | trace <on|off>";

    private readonly Watcher watcher = new();
    private readonly Tracer tracer = new();

    public ObservationCommands() {
        ICommandManager.Get().AddHandler(Command, new CommandInfo(OnCommand) { HelpMessage = Usage });
        IFramework.Get().Update += OnFrameworkUpdate;
    }

    private void OnFrameworkUpdate(IFramework framework) {
        ObsLog.Frame++;
        watcher.Tick();
    }

    private void OnCommand(string command, string arguments) {
        var args = arguments.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        try {
            switch (args) {
                case ["dump", "state"]: Dumps.State(); break;
                case ["dump", "prismbox"]: Dumps.PrismBox(); break;
                case ["dump", "cabinet"]: Dumps.CabinetDump(); break;
                case ["dump", "plate"]: Dumps.Plate(); break;
                case ["dump", "nodes"]: NodeDump.PrismBoxSlots(); break;
                case ["watch", "on" or "off"]: SetSession(() => watcher.SetEnabled(args[1] == "on")); break;
                case ["trace", "on" or "off"]: SetSession(() => tracer.SetEnabled(args[1] == "on")); break;
                default: IChatGui.Get().Print(Usage); break;
            }
        } catch (Exception e) {
            IPluginLog.Get().Error(e, $"{Command} {arguments} failed");
            IChatGui.Get().PrintError($"[MixArmoireIntoDresser] {Command} {arguments} failed: {e.Message}");
        }
    }

    private void SetSession(Action toggle) {
        ObsLog.UpdateSession(true);
        toggle();
        ObsLog.UpdateSession(watcher.Enabled || tracer.Enabled);
    }

    public void Dispose() {
        ICommandManager.Get().RemoveHandler(Command);
        IFramework.Get().Update -= OnFrameworkUpdate;
        tracer.Dispose();
        ObsLog.UpdateSession(false);
    }
}
