using System.Runtime.CompilerServices;
using Dalamud.Game.Agent;
using Dalamud.Game.Agent.AgentArgTypes;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.System.String;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.Exd;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Lumina.Excel.Sheets;
using AgentId = Dalamud.Game.Agent.AgentId;

namespace MixArmoireIntoDresser.Core;

/// <summary>Mixes the owned armoire items into the dresser list while a glamour plate is being edited.</summary>
internal sealed unsafe class DresserMixer : IDisposable {
    private const int MaxItems = 8000;
    private const int ResortTimeoutFrames = 120;
    private const int RowWaitFrames = 120;

    private readonly CabinetSource cabinet;
    private readonly Configuration configuration;
    private readonly SlotIconOverride slotIcons;
    private readonly Hook<AtkTooltipManager.Delegates.ShowTooltip> showTooltipHook;

    private bool mixed;
    private uint originalCount;
    private uint markerSlot;
    private int resortFramesLeft;
    private readonly Dictionary<uint, uint> cabinetIdByItemId = [];
    private (uint Slot, uint CabinetId, uint ItemId, int FramesLeft)? pendingRegister;

    public DresserMixer(CabinetSource cabinet, Configuration configuration) {
        this.cabinet = cabinet;
        this.configuration = configuration;
        slotIcons = new SlotIconOverride(IsArmoireEntryAt, () => mixed && this.configuration.ReplaceSlotIcons);

        showTooltipHook = IGameInteropProvider.Get().HookFromAddress<AtkTooltipManager.Delegates.ShowTooltip>(
            AtkTooltipManager.MemberFunctionPointers.ShowTooltip, OnShowTooltip);
        showTooltipHook.Enable();

        IFramework.Get().Update += OnUpdate;
        IAgentLifecycle.Get().RegisterListener(AgentEvent.PreHide, AgentId.MiragePrismMiragePlate, OnPlateHide);
        IAgentLifecycle.Get().RegisterListener(AgentEvent.PreReceiveEvent, AgentId.MiragePrismPrismBox, OnPrismBoxEvent);
    }

    private static MiragePrismPrismBoxData* Data {
        get {
            var agent = AgentMiragePrismPrismBox.Instance();
            return agent == null ? null : agent->Data;
        }
    }

    private static PrismBoxItem* Entry(MiragePrismPrismBoxData* data, int index)
        => (PrismBoxItem*)Unsafe.AsPointer(ref data->PrismBoxItems[index]);

    private static bool IsPlateEditing {
        get {
            var plate = AgentMiragePrismMiragePlate.Instance();
            return plate != null && plate->IsAgentActive();
        }
    }

    private void OnUpdate(IFramework framework) {
        var data = Data;

        if (mixed && data == null) {
            // The game freed the list, our entries included.
            mixed = false;
            IPluginLog.Get().Info("Dresser closed while mixed; list was freed by the game");
            return;
        }

        if (mixed && !IsPlateEditing) {
            Unmix(data);
            return;
        }

        if (mixed) RegisterWhenRowLoaded();

        if (mixed && resortFramesLeft > 0) {
            if (data->IsAsyncLoadComplete) {
                resortFramesLeft = 0;
                IPluginLog.Get().Info($"Game re-sorted the list after mixing: {DescribePositions(data)}");
            } else if (--resortFramesLeft == 0) {
                data->IsAsyncLoadComplete = true;
                AgentMiragePrismPrismBox.Instance()->UpdateItems(false, false);
                IPluginLog.Get().Warning($"Game did not re-sort within {ResortTimeoutFrames} frames; restored the flag. {DescribePositions(data)}");
            }
            return;
        }

        if (!mixed && data != null && IsPlateEditing && data->IsAsyncLoadComplete && CabinetSource.IsLoaded)
            Mix(data);
    }

    private void Mix(MiragePrismPrismBoxData* data) {
        if (!TryFindMarkerSlot(out markerSlot)) {
            IPluginLog.Get().Warning("Dresser has no empty slot to use as the marker; not mixing");
            mixed = true;
            resortFramesLeft = 0;
            originalCount = data->ItemCount;
            return;
        }

        if (!IsUnusedEntryConstructed(data, (int)data->ItemCount)) {
            IPluginLog.Get().Error("Entries past ItemCount do not look like constructed strings; not mixing");
            return;
        }

        LogBuildCheck(data);

        originalCount = data->ItemCount;
        var items = IDataManager.Get().GetExcelSheet<Item>();
        var count = (int)originalCount;
        cabinetIdByItemId.Clear();
        foreach (var owned in cabinet.GetOwned()) {
            if (count >= MaxItems) break;
            if (items.GetRowOrDefault(owned.ItemId) is not { } item) continue;
            Fill(Entry(data, count), item, owned.ItemId, markerSlot);
            cabinetIdByItemId[owned.ItemId] = owned.CabinetId;
            count++;
        }

        data->ItemCount = (uint)count;
        mixed = true;
        PrefetchItemRows();

        // Makes the agent sort and rebuild its pages again, now with our entries.
        data->IsAsyncLoadComplete = false;
        resortFramesLeft = ResortTimeoutFrames;
        IPluginLog.Get().Info($"Mixed {count - originalCount} armoire items (marker slot {markerSlot}); ItemCount {originalCount} -> {count}");
    }

    // SetSelectedItemData ignores an item whose row is not loaded; vanilla lists load their rows before showing them.
    private void PrefetchItemRows() {
        var missing = cabinetIdByItemId.Keys.Count(id => ExdModule.GetItemRowById(id) == null);
        IPluginLog.Get().Info($"Requested {missing}/{cabinetIdByItemId.Count} armoire item rows that were not loaded");
    }

    private static void Fill(PrismBoxItem* entry, Item item, uint itemId, uint slot) {
        entry->Name.SetString(item.Name.Data.Span);
        entry->Slot = slot;
        entry->ItemId = itemId;
        entry->IconId = item.Icon;
        entry->EquipRestriction = EntryFlags(item);
        entry->ItemLevel = (ushort)item.LevelItem.RowId;
        entry->LevelEquip = item.LevelEquip;
        entry->Stains[0] = 0;
        entry->Stains[1] = 0;
        entry->EquipSlotCategory = PlateSlot(item);
        entry->ClassJobCategory = (byte)item.ClassJobCategory.RowId;

        var raw = (byte*)entry;
        *(uint*)(raw + 0x74) = 0;
        *(ushort*)(raw + 0x78) = 0;
        raw[0x7B] = IsOutfitPiece(item.RowId) ? (byte)2 : (byte)0;
        raw[0x86] = EquipSlot(item);
        raw[0x8A] = 1;
        raw[0x8B] = 0;
        var uiCategory = item.ItemUICategory.ValueNullable;
        raw[0x7C] = uiCategory?.OrderMinor ?? 0;
        raw[0x7D] = uiCategory?.OrderMajor ?? 0;
        raw[0x84] = 1;
        raw[0x88] = 255;
        entry->NumOutfitPiecesAdded = 0;
    }

    // +0x7A is a flag byte, not the EquipRaceCategory row that ClientStructs names it after.
    private static byte EntryFlags(Item item) {
        byte flags = 0x20;
        if (item.EquipRestriction.RowId == 1) flags |= 0x10;
        if (item.DyeCount >= 1) flags |= 0x04;
        if (item.DyeCount >= 2) flags |= 0x40;
        return flags;
    }

    private static bool IsOutfitPiece(uint itemId)
        => IDataManager.Get().GetExcelSheet<MirageStoreSetItemLookup>().GetRowOrDefault(itemId) is { } lookup
           && lookup.Item.Any(set => set.RowId != 0);

    // +0x86 counts the waist slot, unlike the plate slot at +0x85.
    private static byte EquipSlot(Item item) {
        if (item.EquipSlotCategory.ValueNullable is not { } esc) return 0;
        if (esc.MainHand == 1) return 0;
        if (esc.OffHand == 1) return 1;
        if (esc.Head == 1) return 2;
        if (esc.Body == 1) return 3;
        if (esc.Gloves == 1) return 4;
        if (esc.Waist == 1) return 5;
        if (esc.Legs == 1) return 6;
        if (esc.Feet == 1) return 7;
        if (esc.Ears == 1) return 8;
        if (esc.Neck == 1) return 9;
        if (esc.Wrists == 1) return 10;
        if (esc.FingerR == 1 || esc.FingerL == 1) return 11;
        return 0;
    }

    // +0x85 holds the plate slot, not the EquipSlotCategory row.
    private static byte PlateSlot(Item item) {
        if (item.EquipSlotCategory.ValueNullable is not { } esc) return 0;
        if (esc.MainHand == 1) return 0;
        if (esc.OffHand == 1) return 1;
        if (esc.Head == 1) return 2;
        if (esc.Body == 1) return 3;
        if (esc.Gloves == 1) return 4;
        if (esc.Legs == 1) return 5;
        if (esc.Feet == 1) return 6;
        if (esc.Ears == 1) return 7;
        if (esc.Neck == 1) return 8;
        if (esc.Wrists == 1) return 9;
        if (esc.FingerR == 1 || esc.FingerL == 1) return 10;
        return 0;
    }

    private void Unmix(MiragePrismPrismBoxData* data) {
        mixed = false;
        slotIcons.Restore();
        pendingRegister = null;
        resortFramesLeft = 0;
        if (data == null) return;

        var write = 0;
        var removed = 0;
        var count = (int)data->ItemCount;
        for (var read = 0; read < count; read++) {
            var entry = Entry(data, read);
            if (IsOurs(entry)) {
                removed++;
                continue;
            }
            if (write != read) CopyEntry(Entry(data, write), entry);
            write++;
        }

        for (var i = write; i < count; i++)
            Entry(data, i)->Name.Clear();

        data->ItemCount = (uint)write;
        data->IsAsyncLoadComplete = true;
        AgentMiragePrismPrismBox.Instance()->UpdateItems(false, false);
        IPluginLog.Get().Info($"Unmixed {removed} armoire items; ItemCount {count} -> {write} (was {originalCount} before mixing)");
    }

    private bool IsArmoireEntryAt(int pagePosition) {
        var data = Data;
        if (!mixed || data == null) return false;
        var index = data->PageItemIndexes[pagePosition];
        return index >= 0 && index < data->ItemCount && IsOurs(Entry(data, index));
    }

    private bool IsOurs(PrismBoxItem* entry)
        => entry->Slot == markerSlot && ((byte*)entry)[0x88] == 255;

    private static void CopyEntry(PrismBoxItem* dst, PrismBoxItem* src) {
        dst->Name.Copy(&src->Name);
        var size = sizeof(PrismBoxItem) - sizeof(Utf8String);
        Buffer.MemoryCopy((byte*)src + sizeof(Utf8String), (byte*)dst + sizeof(Utf8String), size, size);
    }

    private static bool TryFindMarkerSlot(out uint slot) {
        var ids = MirageManager.Instance()->PrismBoxItemIds;
        for (var i = ids.Length - 1; i >= 0; i--) {
            if (ids[i] != 0) continue;
            slot = (uint)i;
            return true;
        }
        slot = 0;
        return false;
    }

    private static bool IsUnusedEntryConstructed(MiragePrismPrismBoxData* data, int index) {
        if (index >= MaxItems) return false;
        var name = &Entry(data, index)->Name;
        var inline = (byte*)name + 0x22;
        return name->StringPtr.Value == inline && name->BufSize == 0x40 && name->IsUsingInlineBuffer;
    }

    // Self-check: rebuilds the real entries with Fill and logs the fields that differ.
    private static void LogBuildCheck(MiragePrismPrismBoxData* data) {
        var items = IDataManager.Get().GetExcelSheet<Item>();
        var scratch = stackalloc byte[sizeof(PrismBoxItem)];
        var built = (PrismBoxItem*)scratch;
        built->Name.Ctor();

        var mismatches = new Dictionary<string, (int Count, List<string> Samples)>();
        void Compare(string field, long game, long ours) {
            if (game == ours) return;
            if (!mismatches.TryGetValue(field, out var m)) m = (0, []);
            if (m.Samples.Count < 5) m.Samples.Add($"{game}/{ours}");
            mismatches[field] = (m.Count + 1, m.Samples);
        }

        var checkedCount = 0;
        for (var i = 0; i < data->ItemCount; i++) {
            var real = Entry(data, i);
            // Outfit sets and pieces are laid out differently and never come from the armoire.
            if (((byte*)real)[0x88] != 255 || (real->EquipRestriction & 0x01) != 0) continue;
            if (items.GetRowOrDefault(real->ItemId % 1_000_000) is not { } item) continue;

            Fill(built, item, real->ItemId, real->Slot);
            checkedCount++;
            Compare("icon", real->IconId % 1_000_000, built->IconId);
            Compare("restriction", real->EquipRestriction, built->EquipRestriction);
            Compare("itemLevel", real->ItemLevel, built->ItemLevel);
            Compare("levelEquip", real->LevelEquip, built->LevelEquip);
            Compare("plateSlot", real->EquipSlotCategory, built->EquipSlotCategory);
            Compare("classJob", real->ClassJobCategory, built->ClassJobCategory);
            Compare("orderMinor", ((byte*)real)[0x7C], ((byte*)built)[0x7C]);
            Compare("orderMajor", ((byte*)real)[0x7D], ((byte*)built)[0x7D]);
            Compare("u32@74", *(uint*)((byte*)real + 0x74), *(uint*)((byte*)built + 0x74));
            Compare("u16@78", *(ushort*)((byte*)real + 0x78), *(ushort*)((byte*)built + 0x78));
            Compare("outfitPiece@7B", ((byte*)real)[0x7B], ((byte*)built)[0x7B]);
            Compare("equipSlot@86", ((byte*)real)[0x86], ((byte*)built)[0x86]);
            Compare("u8@8A", ((byte*)real)[0x8A], ((byte*)built)[0x8A]);
            Compare("u8@8B", ((byte*)real)[0x8B], ((byte*)built)[0x8B]);
            Compare("name", real->Name.AsSpan().SequenceEqual(built->Name.AsSpan()) ? 0 : 1, 0);
        }

        built->Name.Dtor();
        var detail = mismatches.Count == 0
            ? "none"
            : string.Join("; ", mismatches.Select(kv => $"{kv.Key}={kv.Value.Count} (game/ours: {string.Join(" ", kv.Value.Samples)})"));
        IPluginLog.Get().Info($"Build check over {checkedCount} dresser entries, mismatches: {detail}");
    }

    private string DescribePositions(MiragePrismPrismBoxData* data) {
        var positions = new List<int>();
        for (var i = 0; i < data->ItemCount; i++) {
            if (IsOurs(Entry(data, i))) positions.Add(i);
        }
        var tail = positions.Count(p => p >= originalCount);
        return $"{positions.Count} ours, {tail} still in the appended tail, first positions: {string.Join(",", positions.Take(10))}";
    }

    // An item click arrives as [u:2, u:page position].
    private void OnPrismBoxEvent(AgentEvent type, AgentArgs args) {
        if (!mixed || args is not AgentReceiveEventArgs receive) return;

        var values = (AtkValue*)receive.AtkValues;
        if (receive.ValueCount < 2 || values[0].Type != AtkValueType.UInt || values[0].UInt != 2 || values[1].Type != AtkValueType.UInt) {
            IPluginLog.Get().Debug($"PrismBox event kind={receive.EventKind} with {receive.ValueCount} values: not an item click");
            return;
        }

        var data = Data;
        var position = values[1].UInt;
        if (data == null || position >= 50) {
            IPluginLog.Get().Debug($"PrismBox item click at position {position}: out of range");
            return;
        }

        var index = data->PageItemIndexes[(int)position];
        if (index < 0 || index >= data->ItemCount) {
            IPluginLog.Get().Debug($"PrismBox item click at position {position}: page slot maps to {index}");
            return;
        }

        var entry = Entry(data, index);
        if (!IsOurs(entry)) {
            IPluginLog.Get().Debug($"PrismBox item click at position {position}: dresser item {entry->ItemId}, left to the game");
            return;
        }

        receive.PreventOriginal();

        if (!cabinetIdByItemId.TryGetValue(entry->ItemId, out var cabinetId) || !CabinetSource.IsLoaded) {
            IPluginLog.Get().Warning($"Click on armoire item {entry->ItemId} at page position {position} ignored: no cabinet id or armoire not loaded");
            return;
        }

        var slot = AgentMiragePrismMiragePlate.Instance()->Data->SelectedItemIndex;
        pendingRegister = null;
        if (ExdModule.GetItemRowById(entry->ItemId) != null) {
            Register(slot, cabinetId, entry->ItemId);
        } else {
            pendingRegister = (slot, cabinetId, entry->ItemId, RowWaitFrames);
            IPluginLog.Get().Info($"Item row for {entry->ItemId} is still loading; registering once it is ready");
        }
    }

    private static void Register(uint slot, uint cabinetId, uint itemId) {
        var plate = AgentMiragePrismMiragePlate.Instance();
        plate->SetSelectedItemData(AgentMiragePrismMiragePlateData.ItemSource.Cabinet, cabinetId, itemId, 0, 0);
        var current = plate->Data->CurrentItems[(int)slot];
        if (current.ItemId == itemId && current.Source == AgentMiragePrismMiragePlateData.ItemSource.Cabinet && current.SourceId == cabinetId)
            IPluginLog.Get().Info($"Registered armoire item {itemId} (cabinet {cabinetId}) to plate slot {slot}");
        else
            IPluginLog.Get().Warning($"Plate did not take armoire item {itemId} (cabinet {cabinetId}) at slot {slot}; slot holds {current.ItemId} ({current.Source} {current.SourceId})");
    }

    // Finishes a click that came before its item row loaded, if the same plate slot is still selected.
    private void RegisterWhenRowLoaded() {
        if (pendingRegister is not { } pending) return;

        var plate = AgentMiragePrismMiragePlate.Instance();
        if (!IsPlateEditing || plate->Data->SelectedItemIndex != pending.Slot || !CabinetSource.IsLoaded) {
            pendingRegister = null;
            IPluginLog.Get().Info($"Dropped pending registration of {pending.ItemId}: plate slot selection changed or plate closed");
            return;
        }

        if (ExdModule.GetItemRowById(pending.ItemId) != null) {
            pendingRegister = null;
            Register(pending.Slot, pending.CabinetId, pending.ItemId);
        } else if (pending.FramesLeft <= 1) {
            pendingRegister = null;
            IPluginLog.Get().Warning($"Item row for {pending.ItemId} did not load within {RowWaitFrames} frames; not registered");
        } else {
            pendingRegister = pending with { FramesLeft = pending.FramesLeft - 1 };
        }
    }

    private void OnPlateHide(AgentEvent type, AgentArgs args) {
        if (mixed) Unmix(Data);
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
        // The dresser tooltip looks up a dresser slot, which our entries lack; use the armoire's item tooltip instead.
        if (mixed && tooltipArgs != null
                  && tooltipArgs->MiragePrismPrismItemArgs.Kind == DetailKind.MiragePrismBoxItem
                  && tooltipArgs->MiragePrismPrismItemArgs.Index == markerSlot) {
            var itemId = (uint)tooltipArgs->MiragePrismPrismItemArgs.Id;
            if (!cabinetIdByItemId.ContainsKey(itemId)) {
                IPluginLog.Get().Warning($"Tooltip for an armoire entry carried unknown item id {itemId}; not shown");
                return;
            }

            var itemArgs = *tooltipArgs;
            itemArgs.ItemArgs.ItemId = (int)itemId;
            itemArgs.ItemArgs.Flag1 = 0;
            itemArgs.ItemArgs.BuyQuantity = -1;
            itemArgs.ItemArgs.Slot = 0;
            itemArgs.ItemArgs.Kind = DetailKind.Item;
            showTooltipHook.Original(manager, AtkTooltipType.Item, parentId, targetNode, &itemArgs, unkDelegate, unk7, unk8);
            return;
        }

        showTooltipHook.Original(manager, type, parentId, targetNode, tooltipArgs, unkDelegate, unk7, unk8);
    }

    public void Dispose() {
        IFramework.Get().Update -= OnUpdate;
        IAgentLifecycle.Get().UnregisterListener(OnPlateHide);
        IAgentLifecycle.Get().UnregisterListener(OnPrismBoxEvent);
        if (mixed) Unmix(Data);
        slotIcons.Dispose();
        showTooltipHook.Dispose();
    }
}
