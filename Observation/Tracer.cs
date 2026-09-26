using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using static FFXIVClientStructs.FFXIV.Client.UI.Agent.AgentMiragePrismMiragePlateData;

namespace MixArmoireIntoDresser.Observation;

/// <summary>Logs events and calls; every hook passes its arguments and return value through unchanged.</summary>
internal sealed unsafe class Tracer : IDisposable {
    private static readonly AgentEvent[] AgentEvents = [AgentEvent.PreReceiveEvent, AgentEvent.PreShow, AgentEvent.PreHide];

    private readonly Hook<AgentMiragePrismMiragePlate.Delegates.SetSelectedItemData> setSelectedItemDataHook;
    private readonly Hook<AgentMiragePrismPrismBox.Delegates.UpdateItems> updateItemsHook;
    private readonly Hook<AtkTooltipManager.Delegates.ShowTooltip> showTooltipHook;
    private readonly Hook<GameMain.Delegates.ExecuteCommand> executeCommandHook;

    public bool Enabled { get; private set; }

    public Tracer() {
        var interop = IGameInteropProvider.Get();
        setSelectedItemDataHook = interop.HookFromAddress<AgentMiragePrismMiragePlate.Delegates.SetSelectedItemData>(
            AgentMiragePrismMiragePlate.MemberFunctionPointers.SetSelectedItemData, OnSetSelectedItemData);
        updateItemsHook = interop.HookFromAddress<AgentMiragePrismPrismBox.Delegates.UpdateItems>(
            AgentMiragePrismPrismBox.MemberFunctionPointers.UpdateItems, OnUpdateItems);
        showTooltipHook = interop.HookFromAddress<AtkTooltipManager.Delegates.ShowTooltip>(
            AtkTooltipManager.MemberFunctionPointers.ShowTooltip, OnShowTooltip);
        executeCommandHook = interop.HookFromAddress<GameMain.Delegates.ExecuteCommand>(
            GameMain.MemberFunctionPointers.ExecuteCommand, OnExecuteCommand);
    }

    public void SetEnabled(bool enabled) {
        if (Enabled == enabled) return;
        Enabled = enabled;

        if (enabled) {
            foreach (var type in AgentEvents)
                IAgentLifecycle.Get().RegisterListener(type, GameRefs.AgentIds.Select(id => (Dalamud.Game.Agent.AgentId)(uint)id), OnAgentEvent);
            IAddonLifecycle.Get().RegisterListener(AddonEvent.PreReceiveEvent, GameRefs.AddonNames, OnAddonReceiveEvent);
            setSelectedItemDataHook.Enable();
            updateItemsHook.Enable();
            showTooltipHook.Enable();
            executeCommandHook.Enable();
        } else {
            IAgentLifecycle.Get().UnregisterListener(OnAgentEvent);
            IAddonLifecycle.Get().UnregisterListener(OnAddonReceiveEvent);
            setSelectedItemDataHook.Disable();
            updateItemsHook.Disable();
            showTooltipHook.Disable();
            executeCommandHook.Disable();
        }

        ObsLog.Line($"trace {(enabled ? "on" : "off")}");
    }

    private static void OnAgentEvent(AgentEvent type, AgentArgs args) {
        if (args is AgentReceiveEventArgs receive) {
            ObsLog.Line($"agent {args.AgentId} {type} kind={receive.EventKind} values[{receive.ValueCount}]=" +
                        GameRefs.FormatAtkValues((AtkValue*)receive.AtkValues, receive.ValueCount));
        } else {
            ObsLog.Line($"agent {args.AgentId} {type}");
        }
    }

    private static void OnAddonReceiveEvent(AddonEvent type, AddonArgs args) {
        if (args is not AddonReceiveEventArgs receive) return;
        var eventType = (AtkEventType)receive.AtkEventType;
        if (eventType == AtkEventType.MouseMove) return;

        var data = (ulong*)receive.AtkEventData;
        var raw = data == null ? "null" : $"{data[0]:X16} {data[1]:X16} {data[2]:X16}";
        ObsLog.Line($"addon {args.AddonName} ReceiveEvent type={eventType} param={receive.EventParam} data={raw}");
    }

    private void OnSetSelectedItemData(AgentMiragePrismMiragePlate* agent, ItemSource source, uint sourceId, uint itemId, byte stain0Id, byte stain1Id) {
        var data = agent->Data;
        var slot = data == null ? "?" : data->SelectedItemIndex.ToString();
        ObsLog.Line($"call SetSelectedItemData(source={source}, sourceId={sourceId}, itemId={itemId}, stain0={stain0Id}, stain1={stain1Id}) selectedSlot={slot}");
        setSelectedItemDataHook.Original(agent, source, sourceId, itemId, stain0Id, stain1Id);
        ObsLog.Line("call SetSelectedItemData returned");
    }

    private void OnUpdateItems(AgentMiragePrismPrismBox* agent, bool resetTabIndex, bool a2) {
        var data = agent->Data;
        var before = data == null ? "null" : $"items={GameRefs.ItemsFingerprint(data)} page={GameRefs.PageFingerprint(data)}";
        updateItemsHook.Original(agent, resetTabIndex, a2);
        var after = data == null ? "null" : $"items={GameRefs.ItemsFingerprint(data)} page={GameRefs.PageFingerprint(data)}";
        ObsLog.Line($"call UpdateItems(resetTabIndex={resetTabIndex}, a2={a2}) {before} -> {after}");
    }

    private void OnShowTooltip(
        AtkTooltipManager* manager,
        AtkTooltipType type,
        ushort parentId,
        AtkResNode* targetNode,
        AtkTooltipManager.AtkTooltipArgs* tooltipArgs,
        delegate* unmanaged[Stdcall]<float*, float*, AtkResNode*, void> unkDelegate,
        bool unk7,
        bool unk8) {
        var parent = RaptureAtkUnitManager.Instance()->GetAddonById(parentId);
        var parentName = parent == null ? null : parent->NameString;
        if (parentName != null && GameRefs.AddonNames.Contains(parentName)) {
            var raw = (uint*)tooltipArgs;
            var fields = tooltipArgs == null ? "null" : $"{raw[2]} {raw[3]} {raw[4]} {raw[5]:X8}";
            var kind = tooltipArgs == null ? "?" : tooltipArgs->ItemArgs.Kind.ToString();
            ObsLog.Line($"call ShowTooltip(type={type}, parent={parentName}, node=0x{(nint)targetNode:X}, kind={kind}, args@8..0x18={fields})");
        }
        showTooltipHook.Original(manager, type, parentId, targetNode, tooltipArgs, unkDelegate, unk7, unk8);
    }

    private bool OnExecuteCommand(int command, int param1, int param2, int param3, int param4) {
        var result = executeCommandHook.Original(command, param1, param2, param3, param4);
        ObsLog.Line($"call ExecuteCommand({command}, {param1}, {param2}, {param3}, {param4}) -> {result} Cabinet.State={UIState.Instance()->Cabinet.State}");
        return result;
    }

    public void Dispose() {
        SetEnabled(false);
        setSelectedItemDataHook.Dispose();
        updateItemsHook.Dispose();
        showTooltipHook.Dispose();
        executeCommandHook.Dispose();
    }
}
