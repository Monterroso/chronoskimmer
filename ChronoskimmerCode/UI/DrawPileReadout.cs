using Chronoskimmer.ChronoskimmerCode.Relics;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards.Holders;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.UI;

internal static class DrawPileReadout
{
    private static readonly Func<NPlayerHand, bool> CanPlayCards =
        AccessTools.MethodDelegate<Func<NPlayerHand, bool>>(AccessTools.Method(typeof(NPlayerHand), "CanPlayCards"));
    private static readonly Vector2 PreviewScale = Vector2.One * 0.32f;

    public static void Add(NCombatUi ui, Player player, CombatState combat)
    {
        if (player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic) return;
        var pile = PileType.Draw.GetPile(player);
        var preview = new Control { MouseFilter = Control.MouseFilterEnum.Ignore, ZIndex = 2 };
        ui.AddChild(preview);
        var timer = new Godot.Timer { WaitTime = 0.10 };
        preview.AddChild(timer);
        NHandCardHolder? top = null;
        NHandCardHolder? bottom = null;

        var tracker = CombatManager.Instance.StateTracker;
        tracker.CombatStateChanged += UpdateVisuals;
        preview.TreeExiting += () => tracker.CombatStateChanged -= UpdateVisuals;
        timer.Timeout += Refresh;
        timer.Start();
        Refresh();

        void Refresh()
        {
            if (NPlayerHand.Instance is not { } hand || hand.InCardPlay) return;
            preview.GlobalPosition = ui.EnergyCounterContainer.GlobalPosition + new Vector2(68, -230);
            var previousTop = top;
            var previousBottom = bottom;
            bottom = UpdateEdge(bottom, relic.RevealsBottom && pile.Cards.Count > 1 ? pile.Cards[^1] : null, hand, true);
            top = UpdateEdge(top, pile.Cards.FirstOrDefault(), hand, false);
            if ((top != previousTop || bottom != previousBottom) && top is not null) preview.MoveChild(top, -1);
        }

        void UpdateVisuals(CombatState state)
        {
            if (state != combat || NPlayerHand.Instance?.InCardPlay == true) return;
            Refresh();
            top?.UpdateCard();
            bottom?.UpdateCard();
            if (relic.SpentThisCombat)
            {
                top?.CardNode?.CardHighlight.AnimHide();
                bottom?.CardNode?.CardHighlight.AnimHide();
            }
        }

        NHandCardHolder? UpdateEdge(NHandCardHolder? holder, CardModel? card, NPlayerHand hand, bool isBottom)
        {
            if (holder is not null && holder.CardModel == card) return holder;
            if (holder is not null)
            {
                preview.RemoveChild(holder);
                holder.QueueFree();
            }
            if (card is null || CombatCardPreview.Create(card) is not { } visual) return null;

            var edge = NHandCardHolder.Create(visual, hand);
            preview.AddChild(edge);
            edge.Position = isBottom ? new Vector2(-72, -48) : Vector2.Zero;
            edge.SetIndexLabel(0);
            edge.SetScaleInstantly(PreviewScale);
            edge.Hitbox.SetEnabled(true);
            edge.Hitbox.MousePressed += input =>
            {
                if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true }
                    || !CombatManager.Instance.IsInProgress || combat.CurrentSide != player.Creature.Side
                    || hand.IsInCardSelection || !CanPlayCards(hand) || !relic.CanPlayEdge(card, isBottom))
                    return;
                edge.Hitbox.AcceptEvent();
                DrawPileCardPlay.Start(hand, edge, relic, isBottom);
            };
            return edge;
        }
    }
}
