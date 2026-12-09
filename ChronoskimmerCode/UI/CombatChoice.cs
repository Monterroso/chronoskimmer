using BaseLib.Utils;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatChoice
{
    public static async Task<int> Select(PlayerChoiceContext context, Player player, string title, IReadOnlyList<string> options)
    {
        if (options.Count == 0) return -1;
        var synchronizer = RunManager.Instance.PlayerChoiceSynchronizer;
        uint id = synchronizer.ReserveChoiceId(player);
        await context.SignalPlayerChoiceBegunCompatibility(player, PlayerChoiceOptions.None);
        try
        {
            if (LocalContext.IsMe(player) && RunManager.Instance.NetService.Type != NetGameType.Replay)
            {
                var result = await Show(title, options);
                synchronizer.SyncLocalChoice(player, id, PlayerChoiceResult.FromIndex(result));
                return result;
            }

            var received = (await synchronizer.WaitForRemoteChoice(player, id)).AsIndex();
            return received >= 0 && received < options.Count ? received : -1;
        }
        finally
        {
            await context.SignalPlayerChoiceEnded();
        }
    }

    private static async Task<int> Show(string title, IReadOnlyList<string> options)
    {
        if (NCombatRoom.Instance is not { } room) return -1;
        var result = new TaskCompletionSource<int>();
        var dialog = new AcceptDialog { Title = title, OkButtonText = "Cancel", MinSize = new Vector2I(440, 480) };
        var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(420, 400) };
        var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        dialog.AddChild(scroll);
        scroll.AddChild(rows);
        for (int i = 0; i < options.Count; i++)
        {
            int choice = i;
            var button = new Button { Text = options[i], Alignment = HorizontalAlignment.Left };
            button.Pressed += () => result.TrySetResult(choice);
            rows.AddChild(button);
        }
        dialog.Confirmed += () => result.TrySetResult(-1);
        dialog.Canceled += () => result.TrySetResult(-1);
        dialog.CloseRequested += () => result.TrySetResult(-1);
        dialog.TreeExiting += () => result.TrySetResult(-1);
        room.AddChild(dialog);
        dialog.PopupCentered();
        try { return await result.Task; }
        finally { if (GodotObject.IsInstanceValid(dialog)) dialog.QueueFree(); }
    }
}
