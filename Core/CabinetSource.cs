using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using CabinetSheet = Lumina.Excel.Sheets.Cabinet;

namespace MixArmoireIntoDresser.Core;

/// <summary>Fetches the armoire contents for plate editing without opening the armoire UI.</summary>
internal sealed unsafe class CabinetSource : IDisposable {
    private const int RequestCabinet = 423;
    private const int FinishCabinetRequest = 427;

    public readonly record struct Entry(uint CabinetId, uint ItemId);

    private readonly (uint CabinetId, uint ItemId)[] rows;

    public CabinetSource() {
        rows = IDataManager.Get().GetExcelSheet<CabinetSheet>()
            .Where(r => r.Item.RowId != 0)
            .Select(r => (r.RowId, r.Item.RowId))
            .ToArray();

        IAgentLifecycle.Get().RegisterListener(AgentEvent.PostShow, AgentId.MiragePrismMiragePlate, OnPlateShow);
    }

    public static Cabinet.CabinetState State => UIState.Instance()->Cabinet.State;

    public static bool IsLoaded => UIState.Instance()->Cabinet.IsCabinetLoaded();

    public List<Entry> GetOwned() {
        var owned = new List<Entry>();
        if (!IsLoaded) return owned;

        var cabinet = &UIState.Instance()->Cabinet;
        foreach (var (cabinetId, itemId) in rows) {
            if (cabinet->IsItemInCabinet(cabinetId))
                owned.Add(new Entry(cabinetId, itemId));
        }
        return owned;
    }

    private static void OnPlateShow(AgentEvent type, AgentArgs args) {
        if (State != Cabinet.CabinetState.Invalid) return;

        // Vanilla sets Requested itself before sending these two; the server response then sets Loaded.
        UIState.Instance()->Cabinet.State = Cabinet.CabinetState.Requested;
        GameMain.ExecuteCommand(RequestCabinet);
        GameMain.ExecuteCommand(FinishCabinetRequest);
        IPluginLog.Get().Info($"Requested armoire contents; Cabinet.State is now {State}");
    }

    public void Dispose() {
        IAgentLifecycle.Get().UnregisterListener(OnPlateShow);
    }
}
