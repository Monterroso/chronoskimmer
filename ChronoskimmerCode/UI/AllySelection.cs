using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class AllySelection
{
    internal static async Task<Player?> Choose(PlayerChoiceContext context, Player owner, Player[] allies)
    {
        var selected = await CombatChoice.SelectMany(context, owner, () => Show(allies));
        return selected.Count == 1 && (uint)selected[0] < allies.Length ? allies[selected[0]] : null;
    }

    private static async Task<List<int>> Show(Player[] allies)
    {
        if (NCombatRoom.Instance is not { } room) return [];
        var selection = new TaskCompletionSource<int>();
        var dialog = new PopupPanel { Exclusive = true, Transient = true };
        var choices = new VBoxContainer();
        dialog.AddChild(choices);
        choices.AddChild(new Label
        {
            Text = new LocString("static_hover_tips", "CHRONOSKIMMER-REVERSE_TIME.prompt").GetFormattedText()
        });
        Button? first = null;
        for (int i = 0; i < allies.Length; i++)
        {
            int index = i;
            var ally = allies[i];
            var name = PlatformUtil.GetPlayerNameRaw(RunManager.Instance.NetService.Platform, ally.NetId);
            var button = new Button { Text = $"{name}  ·  {ally.Creature.CurrentHp}/{ally.Creature.MaxHp} HP" };
            button.Pressed += () => selection.TrySetResult(index);
            choices.AddChild(button);
            first ??= button;
        }
        dialog.PopupHide += () => selection.TrySetResult(-1);
        dialog.TreeExiting += () => selection.TrySetResult(-1);
        room.AddChild(dialog);
        dialog.PopupCentered(new Vector2I(390, (allies.Length + 1) * 48));
        first?.GrabFocus();
        try
        {
            int index = await selection.Task;
            return index < 0 ? [] : [index];
        }
        finally
        {
            if (GodotObject.IsInstanceValid(dialog) && !dialog.IsQueuedForDeletion()) dialog.QueueFree();
        }
    }
}
