using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;

namespace MixArmoireIntoDresser.Observation;

internal sealed unsafe class Watcher {
    private readonly Dictionary<string, string> last = [];

    public bool Enabled { get; private set; }

    public void SetEnabled(bool enabled) {
        Enabled = enabled;
        last.Clear();
        ObsLog.Line($"watch {(enabled ? "on" : "off")}");
    }

    public void Tick() {
        if (!Enabled) return;

        var mirage = MirageManager.Instance();
        Observe("MirageManager.PrismBoxRequested", mirage == null ? "null" : mirage->PrismBoxRequested.ToString());
        Observe("MirageManager.PrismBoxLoaded", mirage == null ? "null" : mirage->PrismBoxLoaded.ToString());

        Observe("Cabinet.State", UIState.Instance()->Cabinet.State.ToString());

        var finder = ItemFinderModule.Instance();
        Observe("ItemFinderModule.CabinetState", finder == null ? "null" : finder->CabinetState.ToString());
        Observe("ItemFinderModule.IsGlamourDresserCached", finder == null ? "null" : finder->IsGlamourDresserCached.ToString());

        foreach (var name in GameRefs.AddonNames)
            Observe($"addon {name}", GameRefs.AddonState(name));

        foreach (var id in GameRefs.AgentIds)
            Observe($"agent {id}.active", GameRefs.AgentActive(id).ToString());

        var cabinetAgent = AgentCabinet.Instance();
        Observe("AgentCabinet.OpenMode", cabinetAgent == null ? "null" : cabinetAgent->OpenMode.ToString());

        var prismBox = AgentMiragePrismPrismBox.Instance();
        var data = prismBox == null ? null : prismBox->Data;
        Observe("PrismBox.Data.ItemCount", data == null ? "null" : data->ItemCount.ToString());
        Observe("PrismBox.Data.Items", data == null ? "null" : GameRefs.ItemsFingerprint(data));
        Observe("PrismBox.Data.Page", data == null ? "null" : GameRefs.PageFingerprint(data));
        Observe("PrismBox.Data.IsAsyncLoadComplete", data == null ? "null" : data->IsAsyncLoadComplete.ToString());
        Observe("PrismBox.Data.IsPopulating", data == null ? "null" : $"{data->IsPopulatingList}/{data->IsPopulatingComplete}");

        var plate = AgentMiragePrismMiragePlate.Instance();
        Observe("MiragePlate.Data.OpenMode", plate == null || plate->Data == null ? "null" : plate->Data->OpenMode.ToString());
    }

    private void Observe(string key, string value) {
        if (last.TryGetValue(key, out var previous) && previous == value) return;
        ObsLog.Line($"watch {key}: {previous ?? "(start)"} -> {value}");
        last[key] = value;
    }
}
