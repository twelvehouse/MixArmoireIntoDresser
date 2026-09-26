using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace MixArmoireIntoDresser.Core;

/// <summary>Hides the dresser's slot icons and marks armoire entries, restoring whatever the game last wrote.</summary>
internal sealed unsafe class SlotIconOverride : IDisposable {
    private const string AddonName = "MiragePrismPrismBox";
    private const int SlotCount = 50;

    // Part 27 of MiragePrismBoxIcon_hr1.tex.
    private const ushort ArmoireIconPart = 27;

    private readonly Func<int, bool> isArmoireEntryAt;
    private readonly Func<bool> isActive;
    private readonly NodeState?[] saved = new NodeState?[SlotCount];
    private readonly NodeState?[] written = new NodeState?[SlotCount];

    private readonly record struct NodeState(bool ResVisible, bool ImageVisible, ushort PartId);

    public SlotIconOverride(Func<int, bool> isArmoireEntryAt, Func<bool> isActive) {
        this.isArmoireEntryAt = isArmoireEntryAt;
        this.isActive = isActive;
        IAddonLifecycle.Get().RegisterListener(AddonEvent.PreDraw, AddonName, OnPreDraw);
        IAddonLifecycle.Get().RegisterListener(AddonEvent.PreFinalize, AddonName, OnFinalize);
    }

    private void OnPreDraw(AddonEvent type, AddonArgs args) {
        var addon = (AddonMiragePrismPrismBox*)args.Addon.Address;
        if (isActive()) Apply(addon);
        else Restore(addon);
    }

    private void OnFinalize(AddonEvent type, AddonArgs args) {
        Array.Clear(saved);
        Array.Clear(written);
    }

    private void Apply(AddonMiragePrismPrismBox* addon) {
        for (var i = 0; i < SlotCount; i++) {
            if (!TryGetNodes(addon, i, out var res, out var image)) continue;

            var current = Read(res, image);
            if (written[i] != current) saved[i] = current;

            var armoire = isArmoireEntryAt(i);
            var desired = new NodeState(armoire, armoire, armoire ? ArmoireIconPart : current.PartId);
            Write(res, image, desired);
            written[i] = desired;
        }
    }

    public void Restore() {
        var addon = (AddonMiragePrismPrismBox*)RaptureAtkUnitManager.Instance()->GetAddonByName(AddonName);
        if (addon != null) Restore(addon);
    }

    private void Restore(AddonMiragePrismPrismBox* addon) {
        for (var i = 0; i < SlotCount; i++) {
            if (saved[i] is not { } original) continue;
            if (TryGetNodes(addon, i, out var res, out var image) && written[i] == Read(res, image))
                Write(res, image, original);
            saved[i] = null;
            written[i] = null;
        }
    }

    // ItemSlot.OutfitGlamour is the res node (id 2) that holds the icon image (id 3).
    private static bool TryGetNodes(AddonMiragePrismPrismBox* addon, int slot, out AtkResNode* res, out AtkImageNode* image) {
        res = addon->ItemSlots[slot].OutfitGlamour;
        image = res == null ? null : (AtkImageNode*)res->ChildNode;
        return res != null && image != null && image->AtkResNode.Type == NodeType.Image;
    }

    private static NodeState Read(AtkResNode* res, AtkImageNode* image)
        => new(res->IsVisible(), image->AtkResNode.IsVisible(), image->PartId);

    private static void Write(AtkResNode* res, AtkImageNode* image, NodeState state) {
        res->ToggleVisibility(state.ResVisible);
        image->AtkResNode.ToggleVisibility(state.ImageVisible);
        image->PartId = state.PartId;
    }

    public void Dispose() {
        IAddonLifecycle.Get().UnregisterListener(OnPreDraw, OnFinalize);
        Restore();
    }
}
