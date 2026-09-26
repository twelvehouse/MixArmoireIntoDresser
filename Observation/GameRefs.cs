using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MixArmoireIntoDresser.Observation;

internal static unsafe class GameRefs {
    public static readonly string[] AddonNames = [
        "MiragePrismPrismBox",
        "MiragePrismMiragePlate",
        "Tryon",
        "Cabinet",
        "CabinetWithdraw",
    ];

    public static readonly AgentId[] AgentIds = [
        AgentId.MiragePrismPrismBox,
        AgentId.MiragePrismMiragePlate,
        AgentId.Cabinet,
        AgentId.CabinetWithdraw,
    ];

    // Internal in ClientStructs, so read by offset.
    public static AgentCabinet* DataAgentCabinet(MiragePrismPrismBoxData* data)
        => *(AgentCabinet**)((byte*)data + 0x1238B0);

    public static AgentMiragePrismMiragePlate* DataAgentPlate(MiragePrismPrismBoxData* data)
        => *(AgentMiragePrismMiragePlate**)((byte*)data + 0x1238B8);

    // Cheap enough to compare every frame, unlike a full dump.
    public static string ItemsFingerprint(MiragePrismPrismBoxData* data) {
        var hash = new HashCode();
        var count = Math.Min(data->ItemCount, 8000u);
        for (var i = 0; i < count; i++) {
            var item = (PrismBoxItem*)((byte*)data + 0x8) + i;
            hash.Add(item->Slot);
            hash.Add(item->ItemId);
        }
        return $"{count}:{hash.ToHashCode():X8}";
    }

    public static string PageFingerprint(MiragePrismPrismBoxData* data) {
        var page = data->PageItemIndexes;
        return $"{page[0]},{page[1]},{page[2]}..{page[49]}";
    }

    public static AtkUnitBase* Addon(string name)
        => RaptureAtkUnitManager.Instance()->GetAddonByName(name);

    public static string AddonState(string name) {
        var addon = Addon(name);
        return addon == null ? "absent" : $"id={addon->Id} visible={addon->IsVisible}";
    }

    public static bool AgentActive(AgentId id) {
        var agent = AgentModule.Instance()->GetAgentByInternalId(id);
        return agent != null && agent->IsAgentActive();
    }

    public static string FormatAtkValues(AtkValue* values, uint count) {
        if (values == null) return "(null)";
        var sb = new StringBuilder();
        for (var i = 0; i < count; i++) {
            if (i > 0) sb.Append(", ");
            sb.Append(FormatAtkValue(&values[i]));
        }
        return sb.ToString();
    }

    // Strings may hold user-typed text, so only their length is logged.
    public static string FormatAtkValue(AtkValue* v) => v->Type switch {
        AtkValueType.Int => $"i:{v->Int}",
        AtkValueType.UInt => $"u:{v->UInt}",
        AtkValueType.Bool => $"b:{v->Byte != 0}",
        AtkValueType.Float => $"f:{v->Float}",
        AtkValueType.Pointer => $"p:0x{(nint)v->Pointer:X}",
        AtkValueType.String or AtkValueType.ManagedString or AtkValueType.ConstString => $"s:len={StrLen(v->String.Value)}",
        _ => $"{v->Type}",
    };

    private static int StrLen(byte* s) {
        if (s == null) return -1;
        var n = 0;
        while (s[n] != 0) n++;
        return n;
    }

    public static string Hex(void* ptr, int length) {
        var sb = new StringBuilder();
        var p = (byte*)ptr;
        for (var i = 0; i < length; i += 16) {
            sb.Append($"  +0x{i:X4}:");
            for (var j = i; j < Math.Min(i + 16, length); j++)
                sb.Append($" {p[j]:X2}");
            sb.Append('\n');
        }
        return sb.ToString();
    }
}
