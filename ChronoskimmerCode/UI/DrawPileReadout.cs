using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;
using MegaCrit.Sts2.Core.Nodes.Screens.Capstones;
using MegaCrit.Sts2.Core.Nodes.Screens.Map;
using MegaCrit.Sts2.Core.Nodes.Screens.ScreenContext;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileReadout
{
    public static void Add(NCombatUi ui, Player player, CombatState combat)
    {
        if (player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic) return;
        var pile = PileType.Draw.GetPile(player);
        var preview = new DeckEdgeShortcuts { MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = -4 };
        ui.Hand.AddChild(preview);
        NHandCardHolder? top = null;
        NHandCardHolder? bottom = null;
        preview.GetTop = () => top;
        preview.GetBottom = () => bottom;
        // Playtest 31: Carpe Diem's blinking icon beside the top card.
        // Playtest 32: and the game's exhaust effect on the top card.
        // Playtest 32-1: both sit beside the preview instead of inside it, at the same draw order as before. They place
        // themselves from the top card's position, so they take no part in the preview's layout.
        var badge = CarpeDiemBadge.Create(player, () => top);
        badge.ZIndex = preview.ZIndex + badge.ZIndex;
        var burn = CarpeDiemBurn.Create(player, () => top);
        burn.ZIndex = preview.ZIndex;
        ui.Hand.AddChild(burn);
        ui.Hand.AddChild(badge);
        preview.TreeExiting += () =>
        {
            if (GodotObject.IsInstanceValid(burn)) burn.QueueFree();
            if (GodotObject.IsInstanceValid(badge)) badge.QueueFree();
        };

        var tracker = CombatManager.Instance.StateTracker;
        tracker.CombatStateChanged += UpdateVisuals;
        pile.ContentsChanged += ScheduleRefresh;
        relic.DisplayAmountChanged += ScheduleRefresh;
        ui.EnergyCounterContainer.ItemRectChanged += Place;
        ActiveScreenContext.Instance.Updated += UpdateVisibility;
        preview.TreeExiting += () =>
        {
            tracker.CombatStateChanged -= UpdateVisuals;
            pile.ContentsChanged -= ScheduleRefresh;
            relic.DisplayAmountChanged -= ScheduleRefresh;
            ui.EnergyCounterContainer.ItemRectChanged -= Place;
            ActiveScreenContext.Instance.Updated -= UpdateVisibility;
        };
        Place();
        UpdateVisibility();
        ScheduleRefresh();

        void Place() => preview.GlobalPosition = ui.EnergyCounterContainer.GlobalPosition + new Vector2(76, -485);

        void UpdateVisibility()
        {
            preview.Visible = NCapstoneContainer.Instance?.CurrentCapstoneScreen is null
                && NMapScreen.Instance?.IsOpen != true;
        }

        void ScheduleRefresh() => Callable.From(Refresh).CallDeferred();

        void Refresh()
        {
            if (!GodotObject.IsInstanceValid(preview) || !preview.IsInsideTree() || NPlayerHand.Instance is not { } hand)
                return;

            bottom = UpdateEdge(bottom, relic.RevealsBottom && pile.Cards.Count > 1 ? pile.Cards[^1] : null, hand, true);
            top = UpdateEdge(top, pile.Cards.FirstOrDefault(), hand, false);
            int count = bottom is null ? 1 : 2;
            DrawPileCardPlay.Arrange(top, count);
            DrawPileCardPlay.Arrange(bottom, count);
            top?.UpdateCard();
            bottom?.UpdateCard();
        }

        void UpdateVisuals(CombatState state)
        {
            if (state == combat) ScheduleRefresh();
        }

        NHandCardHolder? UpdateEdge(NHandCardHolder? holder, CardModel? card, NPlayerHand hand, bool isBottom)
        {
            if (holder is not null && holder.CardModel == card) return holder;
            if (holder is not null)
            {
                if (holder.GetParent() != preview) hand.CancelAllCardPlay();
                holder.QueueFree();
            }
            if (card is null || CombatCardPreview.Create(card) is not { } visual) return null;
            var edge = NHandCardHolder.Create(visual, hand);
            preview.AddChild(edge);
            if (relic is Aeondust) DeckEdgeBadge.Set(visual, isBottom);
            DrawPileCardPlay.Attach(hand, edge, preview, relic, isBottom);
            return edge;
        }
    }
}
