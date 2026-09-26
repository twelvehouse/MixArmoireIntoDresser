using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;
using MixArmoireIntoDresser.Core;

namespace MixArmoireIntoDresser;

public sealed class ConfigWindow : Window {
    private readonly Configuration configuration;
    private readonly CabinetSource cabinet;

    internal ConfigWindow(Configuration configuration, CabinetSource cabinet) : base("Mix Armoire Into Dresser") {
        this.configuration = configuration;
        this.cabinet = cabinet;

        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(420.0f, 0.0f),
            MaximumSize = new Vector2(float.MaxValue, float.MaxValue),
        };

        SizeCondition = ImGuiCond.FirstUseEver;
        Size = new Vector2(420.0f, 480.0f);
    }

    public override void Draw() {
        var replaceSlotIcons = configuration.ReplaceSlotIcons;
        if (ImGui.Checkbox("Mark armoire items in the dresser", ref replaceSlotIcons)) {
            configuration.ReplaceSlotIcons = replaceSlotIcons;
            configuration.Save();
        }
        using (ImRaii.PushColor(ImGuiCol.Text, ImGui.GetColorU32(ImGuiCol.TextDisabled)))
            ImGui.TextWrapped("While editing a glamour plate, hides the dresser's own slot icons and shows the armoire icon on items that come from the armoire.");
        ImGui.Separator();

        ImGui.TextUnformatted($"Armoire state: {CabinetSource.State}");

        var owned = cabinet.GetOwned();
        ImGui.TextUnformatted($"Owned armoire items: {owned.Count}");

        using var table = ImRaii.Table("owned", 3, ImGuiTableFlags.RowBg | ImGuiTableFlags.ScrollY | ImGuiTableFlags.BordersInnerV);
        if (!table) return;

        ImGui.TableSetupColumn("Cabinet ID", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Item ID", ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn("Name");
        ImGui.TableSetupScrollFreeze(0, 1);
        ImGui.TableHeadersRow();

        var items = IDataManager.Get().GetExcelSheet<Item>();
        foreach (var entry in owned) {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.CabinetId.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(entry.ItemId.ToString());
            ImGui.TableNextColumn();
            ImGui.TextUnformatted(items.GetRowOrDefault(entry.ItemId)?.Name.ExtractText() ?? "?");
        }
    }
}
