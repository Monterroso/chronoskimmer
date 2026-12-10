using BaseLib.Extensions;
using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[HarmonyPatch(typeof(PlayCardAction), "ExecuteAction")]
internal static class DeckEdgeAction
{
    // Keep the native ordered network action and combat card reference. A mismatched registered token
    // ID carries the deck-edge intent so an action cannot turn into a paid hand play if the pile changes.
    private static ModelId Marker(CardModel card)
        => card is Patience ? ModelDb.Card<Expunger>().Id : ModelDb.Card<Patience>().Id;

    internal static void Request(CardModel card, Creature? target)
        => RunManager.Instance.ActionQueueSynchronizer.RequestEnqueue(
            new PlayCardAction(card.Owner, NetCombatCard.FromModel(card), Marker(card), target?.CombatId));

    private static bool Prefix(PlayCardAction __instance, ref Task __result)
    {
        var id = __instance.CardModelId;
        if (id != ModelDb.Card<Patience>().Id && id != ModelDb.Card<Expunger>().Id) return true;
        var card = __instance.NetCombatCard.ToCardModelOrNull();
        if (card is not null && card.Id == id) return true;
        __result = card is not null && Marker(card) == id
            ? Execute(__instance, card) : Task.CompletedTask;
        return false;
    }

    private static Task Execute(PlayCardAction action, CardModel card)
    {
        var player = action.Player;
        if (card.Owner != player || card.Pile?.Type != PileType.Draw
            || player.Creature.CombatState is not { } combat || combat.CurrentSide != CombatSide.Player
            || player.Relics.OfType<DrawPileRelic>().FirstOrDefault() is not { } relic)
            return Task.CompletedTask;

        bool bottom = PileType.Draw.GetPile(player).Cards.FirstOrDefault() != card;
        if (!relic.CanPlayEdge(card, bottom)) return Task.CompletedTask;
        return relic.TryPlayEdge(new GameActionPlayerChoiceContext(action), card, bottom, action.Target);
    }
}
