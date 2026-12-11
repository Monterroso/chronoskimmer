using System.Reflection;
using System.Reflection.Emit;
using Chronoskimmer.ChronoskimmerCode.UI;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.GameActions;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Combat;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

internal static class DeckEdgeAction
{
    // The native action packet has no origin field. Only requests whose registered
    // model ID differs from the actual combat card are interpreted as deck plays.
    private static readonly string[] MarkerEntries =
        ["CHRONOSKIMMER-PATIENCE", "CHRONOSKIMMER-EXPUNGER", "STRIKE_IRONCLAD"];

    private static IEnumerable<ModelId> Markers(CardModel card) => MarkerEntries
        .Where(entry => entry != card.Id.Entry).Select(entry => new ModelId(card.Id.Category, entry));

    internal static PlayCardAction Create(CardModel card, Creature? target)
        => DrawPileCardPlay.TryGetActiveEdge(card, out bool bottom)
            ? new PlayCardAction(card.Owner, NetCombatCard.FromModel(card), Markers(card).ElementAt(bottom ? 1 : 0), target?.CombatId)
            : new PlayCardAction(card, target);

    private static bool IsMarked(PlayCardAction action, CardModel? card)
        => MarkerEntries.Contains(action.CardModelId.Entry) && card?.Id != action.CardModelId;

    private static DrawPileRelic? Validate(PlayCardAction action, CardModel card)
    {
        if (card.Owner != action.Player || card.Pile?.Type != PileType.Draw || card.Owner.Creature.IsDead)
            return null;
        var relic = card.Owner.Relics.OfType<DrawPileRelic>().FirstOrDefault();
        int edge = Array.IndexOf(Markers(card).Take(2).ToArray(), action.CardModelId);
        return edge >= 0 && relic?.CanPlayEdge(card, bottom: edge == 1) == true ? relic : null;
    }

    private static PileType ResolveActionPile(CardPile pile, PlayCardAction action)
    {
        var card = action.NetCombatCard.ToCardModelOrNull();
        if (!IsMarked(action, card)) return pile.Type;
        return card is not null && Validate(action, card) is not null ? PileType.Hand : PileType.None;
    }

    private static Task<(int, int)> SpendResources(CardModel card, PlayCardAction action)
    {
        if (IsMarked(action, card)) Validate(action, card)!.SpendEdgePlay();
        return card.SpendResources();
    }

    [HarmonyPatch(typeof(CardModel), "EnqueueManualPlay")]
    private static class NativeManualPlay
    {
        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
        {
            var play = AccessTools.Constructor(typeof(PlayCardAction), [typeof(CardModel), typeof(Creature)]);
            return instructions.Select(instruction =>
            {
                if (instruction.opcode != OpCodes.Newobj || !Equals(instruction.operand, play)) return instruction;
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(typeof(DeckEdgeAction), nameof(Create));
                return instruction;
            });
        }
    }

    [HarmonyPatch]
    private static class NativeExecution
    {
        private static MethodBase TargetMethod()
            => AccessTools.AsyncMoveNext(AccessTools.DeclaredMethod(typeof(PlayCardAction), "ExecuteAction"));

        private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
        {
            var action = AccessTools.Field(__originalMethod.DeclaringType, "<>4__this");
            var pileType = AccessTools.PropertyGetter(typeof(CardPile), nameof(CardPile.Type));
            var spend = AccessTools.DeclaredMethod(typeof(CardModel), nameof(CardModel.SpendResources));
            foreach (var instruction in instructions)
            {
                var helper = instruction.Calls(pileType) ? nameof(ResolveActionPile)
                    : instruction.Calls(spend) ? nameof(SpendResources) : null;
                if (helper is null)
                {
                    yield return instruction;
                    continue;
                }

                var loadAction = new CodeInstruction(OpCodes.Ldarg_0);
                loadAction.labels.AddRange(instruction.labels);
                loadAction.blocks.AddRange(instruction.blocks);
                instruction.labels.Clear();
                instruction.blocks.Clear();
                yield return loadAction;
                yield return new CodeInstruction(OpCodes.Ldfld, action);
                instruction.opcode = OpCodes.Call;
                instruction.operand = AccessTools.DeclaredMethod(typeof(DeckEdgeAction), helper);
                yield return instruction;
            }
        }
    }

    [HarmonyPatch(typeof(NCardPlayQueue), "OnActionEnqueued")]
    private static class SkipHandQueueForEdge
    {
        private static bool Prefix(GameAction action)
            => action is not PlayCardAction play || !IsMarked(play, play.NetCombatCard.ToCardModelOrNull());
    }
}
