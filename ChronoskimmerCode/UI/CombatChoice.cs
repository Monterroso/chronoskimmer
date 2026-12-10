using BaseLib.Utils;
using Godot;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Nodes.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class CombatChoice
{
    public static async Task<List<int>> SelectMany(PlayerChoiceContext context, Player player, Func<Task<List<int>>> show)
    {
        var synchronizer = RunManager.Instance.PlayerChoiceSynchronizer;
        uint id = synchronizer.ReserveChoiceId(player);
        await context.SignalPlayerChoiceBegunCompatibility(player, PlayerChoiceOptions.None);
        try
        {
            if (LocalContext.IsMe(player) && RunManager.Instance.NetService.Type != NetGameType.Replay)
            {
                var result = await show();
                synchronizer.SyncLocalChoice(player, id, PlayerChoiceResult.FromIndexes(result));
                return result;
            }
            return (await synchronizer.WaitForRemoteChoice(player, id)).AsIndexes();
        }
        finally { await context.SignalPlayerChoiceEnded(); }
    }

    public static async Task<int> Select(PlayerChoiceContext context, Player player, string title, IReadOnlyList<string> options)
    {
        var result = await SelectMany(context, player, () =>
        {
            var completion = new TaskCompletionSource<List<int>>();
            return ShowOverlay(completion, root =>
            {
                var column = new VBoxContainer();
                root.AddChild(column);
                column.AddChild(new Label { Text = title });
                var scroll = new ScrollContainer { CustomMinimumSize = new Vector2(440, 430) };
                column.AddChild(scroll);
                var rows = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
                scroll.AddChild(rows);
                for (int i = 0; i < options.Count; i++)
                {
                    int choice = i;
                    var button = new Button { Text = options[i], Alignment = HorizontalAlignment.Left };
                    button.Pressed += () => completion.TrySetResult([choice]);
                    rows.AddChild(button);
                }
                var cancel = new Button { Text = "Cancel" };
                cancel.Pressed += () => completion.TrySetResult([]);
                column.AddChild(cancel);
            });
        });
        return result.Count == 1 && result[0] >= 0 && result[0] < options.Count ? result[0] : -1;
    }

    internal static async Task<List<int>> ShowOverlay(TaskCompletionSource<List<int>> completion, Action<Control> build, bool inPlace = false)
    {
        if (NCombatRoom.Instance?.Ui is not { } ui) return [];
        var backdrop = new ColorRect { Color = new Color(0.03f, 0.02f, 0.045f, 0.83f),
            MouseFilter = Control.MouseFilterEnum.Stop, ZIndex = 150 };
        var center = new CenterContainer { MouseFilter = Control.MouseFilterEnum.Ignore };
        var panel = new PanelContainer();
        backdrop.AddChild(center);
        center.AddChild(panel);
        ui.AddChild(backdrop);
        backdrop.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        center.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        if (inPlace) center.Hide();
        build(inPlace ? backdrop : panel);
        backdrop.TreeExiting += () => completion.TrySetResult([]);
        try { return await completion.Task; }
        finally { if (GodotObject.IsInstanceValid(backdrop)) backdrop.QueueFree(); }
    }
}
