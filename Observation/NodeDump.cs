using System.Text;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MixArmoireIntoDresser.Observation;

/// <summary>Dumps the node tree inside each dresser item slot.</summary>
internal static unsafe class NodeDump {
    public static void PrismBoxSlots() {
        var sb = new StringBuilder();
        var addon = (AddonMiragePrismPrismBox*)GameRefs.Addon("MiragePrismPrismBox");
        if (addon == null) {
            sb.AppendLine("MiragePrismPrismBox: absent");
            ObsLog.Dump("nodes", sb);
            return;
        }

        for (var i = 0; i < 50; i++) {
            var slot = addon->ItemSlots[i];
            var button = slot.Button;
            if (button == null) {
                sb.AppendLine($"slot {i}: no button");
                continue;
            }

            var owner = (AtkResNode*)button->OwnerNode;
            sb.AppendLine($"slot {i}: owner id={owner->NodeId} pos=({owner->X},{owner->Y}) size={owner->Width}x{owner->Height} scale={owner->ScaleX} " +
                          $"fields: icon={Id(slot.SlotIcon)} dye1={Id(slot.Dye1Res)} dye2={Id(slot.Dye2Res)} slotRes={Id(slot.SlotRes)} " +
                          $"outfit={Id(slot.OutfitGlamour)} outfitAmount={Id(slot.OutfitItemAmountRes)}");

            var uld = &button->UldManager;
            for (var n = 0; n < uld->NodeListCount; n++) {
                var node = uld->NodeList[n];
                if (node == null) continue;
                if (i != 0 && !node->IsVisible()) continue;
                sb.Append($"    [{n}] id={node->NodeId} type={node->Type} pos=({node->X},{node->Y}) size={node->Width}x{node->Height} " +
                          $"visible={node->IsVisible()} parent={(node->ParentNode == null ? 0 : node->ParentNode->NodeId)}");
                if (node->Type == NodeType.Image)
                    sb.Append(' ').Append(DescribeImage((AtkImageNode*)node));
                sb.AppendLine();
            }
        }

        ObsLog.Dump("nodes", sb);
    }

    private static uint Id(void* node) => node == null ? 0 : ((AtkResNode*)node)->NodeId;

    private static string DescribeImage(AtkImageNode* image) {
        if (image->PartsList == null || image->PartId >= image->PartsList->PartCount) return $"part={image->PartId} (no parts list)";
        var part = &image->PartsList->Parts[image->PartId];
        var texture = part->UldAsset == null ? null : &part->UldAsset->AtkTexture;
        var path = "?";
        uint iconId = 0;
        if (texture != null && texture->TextureType == TextureType.Resource && texture->Resource != null) {
            iconId = texture->Resource->IconId;
            var handle = texture->Resource->TexFileResourceHandle;
            if (handle != null) path = handle->ResourceHandle.FileName.ToString();
        }
        return $"partsList={image->PartsList->Id} part={image->PartId}/{image->PartsList->PartCount} uv=({part->U},{part->V}) {part->Width}x{part->Height} icon={iconId} tex={path}";
    }
}
