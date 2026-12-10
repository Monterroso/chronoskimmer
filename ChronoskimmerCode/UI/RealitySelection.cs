using Godot;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.Overlays;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class RealitySelection
{
    internal sealed record Target(string Label, int Value, bool CanDecrease, bool CanIncrease, Control? Anchor);

    internal static async Task<int> Choose(PlayerChoiceContext context, Player player, IReadOnlyList<Target> options)
    {
        var choice = await CombatChoice.SelectMany(context, player, async () =>
        {
            if (options.Count == 0 || NOverlayStack.Instance is not { } overlays) return [];
            NPlayerHand.Instance?.CancelAllCardPlay();
            var overlay = new RealityOverlay { Targets = options };
            overlays.Push(overlay);
            return await overlay.Selection;
        });
        return choice.Count == 1 && choice[0] >= 0 && choice[0] / 2 < options.Count ? choice[0] : -1;
    }
}
