using System.Numerics;
using System.Runtime.CompilerServices;
using System.Text;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using Item = Lumina.Excel.Sheets.Item;
using CabinetSheet = Lumina.Excel.Sheets.Cabinet;

namespace MixArmoireIntoDresser.Observation;

internal static unsafe class Dumps {
    private const int CacheBitBase = 1048;
    private const int CacheBitCount = 125 * 32;

    public static void State() {
        var sb = new StringBuilder();

        var mirage = MirageManager.Instance();
        if (mirage == null) {
            sb.AppendLine("MirageManager: null");
        } else {
            var nonZero = 0;
            foreach (var id in mirage->PrismBoxItemIds)
                if (id != 0) nonZero++;
            sb.AppendLine($"MirageManager: Requested={mirage->PrismBoxRequested} Loaded={mirage->PrismBoxLoaded} nonZeroItemIds={nonZero} " +
                          $"PlatesRequested={mirage->GlamourPlatesRequested} PlatesLoaded={mirage->GlamourPlatesLoaded}");
        }

        var cabinet = &UIState.Instance()->Cabinet;
        var unlocked = cabinet->UnlockedItems.AsSpan();
        sb.AppendLine($"Cabinet: State={cabinet->State} UnlockedItems.Length={unlocked.Length} setBits={PopCount(unlocked)}");

        var finder = ItemFinderModule.Instance();
        if (finder == null) {
            sb.AppendLine("ItemFinderModule: null");
        } else {
            var dresserNonZero = 0;
            foreach (var id in finder->GlamourDresserItemIds)
                if (id != 0) dresserNonZero++;
            var cacheBits = 0;
            foreach (var word in finder->CabinetItemUnlockBits)
                cacheBits += BitOperations.PopCount(word);
            sb.AppendLine($"ItemFinderModule: CabinetState={finder->CabinetState} IsGlamourDresserCached={finder->IsGlamourDresserCached} " +
                          $"GlamourDresserItemIds.nonZero={dresserNonZero} CabinetItemUnlockBits.setBits={cacheBits}");
        }

        if (cabinet->IsCabinetLoaded() && finder != null)
            CompareCabinetCache(sb, cabinet, finder);
        else
            sb.AppendLine("cabinet/cache comparison: skipped (cabinet not loaded)");

        sb.AppendLine("addons:");
        foreach (var name in GameRefs.AddonNames)
            sb.AppendLine($"  {name}: {GameRefs.AddonState(name)}");

        sb.AppendLine("agents:");
        foreach (var id in GameRefs.AgentIds)
            sb.AppendLine($"  {id}: active={GameRefs.AgentActive(id)}");

        ObsLog.Dump("state", sb);
    }

    // Finds the bit offset at which the ItemFinderModule cache agrees with IsItemInCabinet.
    private static void CompareCabinetCache(StringBuilder sb, Cabinet* cabinet, ItemFinderModule* finder) {
        var rows = IDataManager.Get().GetExcelSheet<CabinetSheet>()
            .Where(r => r.Item.RowId != 0)
            .Select(r => r.RowId)
            .ToArray();

        var owned = new bool[rows.Length];
        var ownedCount = 0;
        for (var i = 0; i < rows.Length; i++) {
            owned[i] = cabinet->IsItemInCabinet(rows[i]);
            if (owned[i]) ownedCount++;
        }

        var cache = finder->CabinetItemUnlockBits.ToArray();
        var unlocked = cabinet->UnlockedItems.AsSpan();

        var vectorMismatch = 0;
        for (var i = 0; i < rows.Length; i++) {
            var r = rows[i];
            var bit = r / 8 < unlocked.Length && (unlocked[(int)(r / 8)] & (1 << (int)(r % 8))) != 0;
            if (bit != owned[i]) vectorMismatch++;
        }

        sb.AppendLine($"cabinet sheet rows with Item: {rows.Length} (min={rows.Min()} max={rows.Max()}), owned (IsItemInCabinet): {ownedCount}");
        sb.AppendLine($"UnlockedItems bit[rowId] disagreeing with IsItemInCabinet: {vectorMismatch}");

        var mismatches = new List<string>();
        for (var i = 0; i < rows.Length; i++) {
            var bit = CacheBit(cache, rows[i] - (long)CacheBitBase);
            if (bit != owned[i]) mismatches.Add($"  row={rows[i]} owned={owned[i]} cache={bit}");
        }
        sb.AppendLine($"cache bit[rowId-{CacheBitBase}] mismatches: {mismatches.Count}");
        foreach (var line in mismatches.Take(50))
            sb.AppendLine(line);

        var scores = new List<(int Offset, int Miss)>();
        for (var offset = 0; offset < 4000; offset++) {
            var miss = 0;
            for (var i = 0; i < rows.Length; i++)
                if (CacheBit(cache, rows[i] - (long)offset) != owned[i]) miss++;
            scores.Add((offset, miss));
        }
        sb.AppendLine("best offsets: " + string.Join(", ", scores.OrderBy(x => x.Miss).Take(3).Select(x => $"{x.Offset}(miss={x.Miss})")));
    }

    private static bool CacheBit(uint[] cache, long bit)
        => bit >= 0 && bit < CacheBitCount && (cache[bit / 32] & (1u << (int)(bit % 32))) != 0;

    public static void PrismBox() {
        var sb = new StringBuilder();
        var agent = AgentMiragePrismPrismBox.Instance();
        if (agent == null) {
            sb.AppendLine("AgentMiragePrismPrismBox: null");
            ObsLog.Dump("prismbox", sb);
            return;
        }

        sb.AppendLine($"agent: active={agent->IsAgentActive()} IsDataLoaded={agent->IsDataLoaded} TabIndex={agent->TabIndex} PageIndex={agent->PageIndex}");
        sb.AppendLine("agent raw 0x00-0x98:");
        sb.Append(GameRefs.Hex(agent, 0x98));

        var data = agent->Data;
        if (data == null) {
            sb.AppendLine("Data: null");
            ObsLog.Dump("prismbox", sb);
            return;
        }

        sb.AppendLine($"Data: ItemCount={data->ItemCount} UsedSlots={data->UsedSlots} SortType={data->SortType} " +
                      $"IsAsyncLoadComplete={data->IsAsyncLoadComplete} PendingTabIndex={data->PendingTabIndex} " +
                      $"IsPopulatingList={data->IsPopulatingList} IsPopulatingComplete={data->IsPopulatingComplete} " +
                      $"IsAddonReady={data->IsAddonReady} SelectedPageIndex={data->SelectedPageIndex}");
        sb.AppendLine($"Data: AgentCabinet=0x{(nint)GameRefs.DataAgentCabinet(data):X} AgentMiragePrismMiragePlate=0x{(nint)GameRefs.DataAgentPlate(data):X} " +
                      $"(actual: cabinet=0x{(nint)AgentCabinet.Instance():X} plate=0x{(nint)AgentMiragePrismMiragePlate.Instance():X})");
        sb.AppendLine($"Data: FilterLevel={data->FilterLevel} FilterSex={data->FilterSex} FilterGlamour={data->FilterGlamour} " +
                      $"SearchString.len={data->SearchString.Length} PendingState={data->PendingState} PendingStateStep={data->PendingStateStep} LastProcessedStep={data->LastProcessedStep}");
        sb.AppendLine("Data raw 0x000000-0x000008:");
        sb.Append(GameRefs.Hex(data, 0x8));
        sb.AppendLine("Data raw 0x11AE60-0x11AE90:");
        sb.Append(GameRefs.Hex((byte*)data + 0x11AE60, 0x30));
        sb.AppendLine("Data raw 0x1238A0-0x1238C8:");
        sb.Append(GameRefs.Hex((byte*)data + 0x1238A0, 0x28));

        sb.AppendLine("PageItemIndexes: " + string.Join(" ", data->PageItemIndexes.ToArray()));

        var mirage = MirageManager.Instance();
        sb.AppendLine("PrismBoxItems (idx: Slot ItemId IconId Stains EquipSlotCategory ClassJobCategory LevelEquip ItemLevel EquipRestriction u84 u88 u89 | mirageIdx):");
        var count = Math.Min(data->ItemCount, 8000u);
        for (var i = 0; i < count; i++) {
            var item = (PrismBoxItem*)Unsafe.AsPointer(ref data->PrismBoxItems[i]);
            var raw = (byte*)item;
            sb.AppendLine($"  {i}: {item->Slot} {item->ItemId} {item->IconId} {item->Stains[0]},{item->Stains[1]} " +
                          $"{item->EquipSlotCategory} {item->ClassJobCategory} {item->LevelEquip} {item->ItemLevel} {item->EquipRestriction} " +
                          $"{raw[0x84]} {raw[0x88]} {raw[0x89]} | {MirageIndexes(mirage, item->ItemId)}");
            sb.AppendLine($"      raw68-90: {Convert.ToHexString(new ReadOnlySpan<byte>(raw + 0x68, 0x28))} | {ItemColumns(item->ItemId % 1_000_000)}");
        }

        ObsLog.Dump("prismbox", sb);
    }

    // Candidate Excel columns for the PrismBoxItem fields whose meaning is not known yet.
    private static string ItemColumns(uint itemId) {
        if (IDataManager.Get().GetExcelSheet<Item>().GetRowOrDefault(itemId) is not { } item) return "no row";
        return $"rarity={item.Rarity} equipRace={item.EquipRestriction.RowId} esc={item.EquipSlotCategory.RowId} glam={item.IsGlamorous} " +
               $"dye={item.DyeCount} unique={item.IsUnique} untradable={item.IsUntradable} filter={item.FilterGroup} " +
               $"uiCat={item.ItemUICategory.RowId} sortCat={item.ItemSortCategory.RowId} series={item.ItemSeries.RowId} " +
               $"model={item.ModelMain} sub={item.ModelSub} cjc={item.ClassJobCategory.RowId} cabinet={CabinetItemIds.Value.Contains(itemId)}";
    }

    private static readonly Lazy<HashSet<uint>> CabinetItemIds = new(()
        => IDataManager.Get().GetExcelSheet<CabinetSheet>().Select(r => r.Item.RowId).Where(id => id != 0).ToHashSet());

    // Every MirageManager slot holding the same item id, with or without the HQ offset.
    private static string MirageIndexes(MirageManager* mirage, uint itemId) {
        if (mirage == null) return "-";
        var hits = new List<string>();
        var ids = mirage->PrismBoxItemIds;
        for (var i = 0; i < ids.Length; i++) {
            if (ids[i] == itemId) hits.Add(i.ToString());
            else if (ids[i] % 1_000_000 == itemId % 1_000_000 && ids[i] != 0) hits.Add($"{i}~{ids[i]}");
        }
        return hits.Count == 0 ? "none" : string.Join(",", hits);
    }

    public static void CabinetDump() {
        var sb = new StringBuilder();
        var agent = AgentCabinet.Instance();
        if (agent == null) {
            sb.AppendLine("AgentCabinet: null");
        } else {
            sb.AppendLine($"agent: active={agent->IsAgentActive()} OpenMode={agent->OpenMode} SelectedIndex={agent->SelectedIndex} " +
                          $"SelectedItemId={agent->SelectedItemId} SelectedCategoryIndex={agent->SelectedCategoryIndex} " +
                          $"PendingUpdate={agent->PendingUpdate} ItemCount={agent->ItemCount} Items=0x{(nint)agent->Items:X}");
            sb.AppendLine("agent raw 0x28-0x50:");
            sb.Append(GameRefs.Hex((byte*)agent + 0x28, 0x28));
            if (agent->Items != null) {
                sb.AppendLine("Items[0..20] (Id Row):");
                for (var i = 0; i < Math.Min(agent->ItemCount, 20u); i++)
                    sb.AppendLine($"  {i}: {agent->Items[i].Id} 0x{agent->Items[i].Row:X}");
            }
        }

        var cabinet = &UIState.Instance()->Cabinet;
        sb.AppendLine($"Cabinet.State={cabinet->State}");
        if (cabinet->IsCabinetLoaded()) {
            var owned = IDataManager.Get().GetExcelSheet<CabinetSheet>()
                .Where(r => r.Item.RowId != 0 && cabinet->IsItemInCabinet(r.RowId))
                .Select(r => $"{r.RowId}:{r.Item.RowId}")
                .ToArray();
            sb.AppendLine($"owned (cabinetId:itemId) count={owned.Length}");
            sb.AppendLine("  " + string.Join(" ", owned));
        }

        ObsLog.Dump("cabinet", sb);
    }

    public static void Plate() {
        var sb = new StringBuilder();
        var agent = AgentMiragePrismMiragePlate.Instance();
        if (agent == null) {
            sb.AppendLine("AgentMiragePrismMiragePlate: null");
            ObsLog.Dump("plate", sb);
            return;
        }

        sb.AppendLine($"agent: active={agent->IsAgentActive()} DialogAddonId={agent->DialogAddonId} CharaViewInitialized={agent->CharaViewInitialized}");
        sb.AppendLine("agent raw 0x28-0x88:");
        sb.Append(GameRefs.Hex((byte*)agent + 0x28, 0x60));

        var data = agent->Data;
        if (data == null) {
            sb.AppendLine("Data: null");
            ObsLog.Dump("plate", sb);
            return;
        }

        sb.AppendLine($"Data: OpenMode={data->OpenMode} GearsetId={data->GearsetId} SelectedMiragePlateIndex={data->SelectedMiragePlateIndex} " +
                      $"SelectedItemIndex={data->SelectedItemIndex} ContextMenuItemIndex={data->ContextMenuItemIndex} " +
                      $"HasChanges={data->HasChanges} OpenerAddonId={data->OpenerAddonId}");
        sb.AppendLine("Data raw 0x00-0x24:");
        sb.Append(GameRefs.Hex(data, 0x24));
        sb.AppendLine("CurrentItems (slot: ItemId SourceId Source IconId Flags EquipSlotCategory Stains PendingStains StainState):");
        for (var i = 0; i < 12; i++) {
            var item = (AgentMiragePrismMiragePlateData.MiragePlateItem*)Unsafe.AsPointer(ref data->CurrentItems[i]);
            sb.AppendLine($"  {i}: {item->ItemId} {item->SourceId} {item->Source} {item->IconId} {item->Flags} {item->EquipSlotCategory} " +
                          $"{item->StainIds[0]},{item->StainIds[1]} {item->PendingStainIds[0]},{item->PendingStainIds[1]} {item->StainState}");
            sb.Append(GameRefs.Hex(item, 0x3C));
        }

        ObsLog.Dump("plate", sb);
    }

    private static int PopCount(ReadOnlySpan<byte> bytes) {
        var n = 0;
        foreach (var b in bytes) n += BitOperations.PopCount(b);
        return n;
    }
}
