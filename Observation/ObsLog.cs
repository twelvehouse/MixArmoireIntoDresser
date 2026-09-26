using System.Text;
using Dalamud.Plugin.Services;

namespace MixArmoireIntoDresser.Observation;

/// <summary>Writes observation output to the plugin log and to files under the plugin config directory.</summary>
internal static class ObsLog {
    private static StreamWriter? sessionWriter;

    public static long Frame { get; set; }

    private static string DumpDirectory {
        get {
            var dir = Path.Combine(Plugin.PluginInterface.GetPluginConfigDirectory(), "dumps");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string Stamp => DateTime.Now.ToString("yyyyMMdd-HHmmss");

    public static void Line(string text) {
        var line = $"[f{Frame}] {text}";
        IPluginLog.Get().Info(line);
        sessionWriter?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {line}");
    }

    public static void Dump(string name, StringBuilder body) {
        var path = Path.Combine(DumpDirectory, $"{Stamp}-{name}.txt");
        var text = $"# {name} frame={Frame} time={DateTime.Now:O}\n{body}";
        File.WriteAllText(path, text);

        foreach (var line in text.Split('\n'))
            IPluginLog.Get().Info(line);

        Line($"dump {name} -> {path}");
        IChatGui.Get().Print($"[MixArmoireIntoDresser] dump {name} written: {Path.GetFileName(path)}");
    }

    public static void UpdateSession(bool active) {
        if (active && sessionWriter == null) {
            var path = Path.Combine(DumpDirectory, $"{Stamp}-session.txt");
            sessionWriter = new StreamWriter(path, append: true, Encoding.UTF8) { AutoFlush = true };
            IChatGui.Get().Print($"[MixArmoireIntoDresser] session log: {Path.GetFileName(path)}");
        } else if (!active && sessionWriter != null) {
            sessionWriter.Dispose();
            sessionWriter = null;
        }
    }
}
