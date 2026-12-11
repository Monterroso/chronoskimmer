using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using HarmonyLib;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Random;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

[HarmonyPatch]
internal static class VanillaDiscover
{
    private sealed record AdditionalPicks(IReadOnlyList<CardModel> Cards, bool FreeThisTurn = false);
    private static readonly ConditionalWeakTable<CardModel, AdditionalPicks> ExtraPicks = new();

    private static readonly Type[] GeneratedSources =
        [typeof(Quasar), typeof(Discovery), typeof(Splash), typeof(Abundance),
         typeof(AttackPotion), typeof(ColorlessPotion), typeof(PowerPotion), typeof(SkillPotion)];

    private static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (var source in GeneratedSources.Append(typeof(SeekerStrike)))
        {
            string method = typeof(PotionModel).IsAssignableFrom(source) ? "OnUse" : "OnPlay";
            yield return AccessTools.AsyncMoveNext(AccessTools.DeclaredMethod(source, method));
        }
    }

    private static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, MethodBase __originalMethod)
    {
        bool existingPile = __originalMethod.DeclaringType?.DeclaringType == typeof(SeekerStrike);
        var generate = AccessTools.DeclaredMethod(typeof(CardFactory), nameof(CardFactory.GetDistinctForCombat));
        var choose = AccessTools.DeclaredMethod(typeof(CardSelectCmd), nameof(CardSelectCmd.FromChooseACardScreen));
        var choosePile = AccessTools.DeclaredMethod(typeof(CardSelectCmd), nameof(CardSelectCmd.FromCombatPile),
            [typeof(PlayerChoiceContext), typeof(CardPile), typeof(Player), typeof(CardSelectorPrefs), typeof(Func<CardModel, bool>)]);
        var addGenerated = AccessTools.DeclaredMethod(typeof(CardPileCmd), nameof(CardPileCmd.AddGeneratedCardToCombat));
        var add = AccessTools.DeclaredMethod(typeof(CardPileCmd), nameof(CardPileCmd.Add),
            [typeof(CardModel), typeof(PileType), typeof(CardPilePosition), typeof(AbstractModel), typeof(bool)]);
        foreach (var instruction in instructions)
        {
            if (!existingPile && instruction.Calls(generate))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(Generate));
            else if (!existingPile && instruction.Calls(choose))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(ChooseGenerated));
            else if (!existingPile && instruction.Calls(addGenerated))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(AddGenerated));
            else if (existingPile && instruction.Calls(add))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(AddFromPile));
            else if (existingPile && instruction.Calls(choosePile))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(ChooseFromPile));
            else if (existingPile && instruction.opcode == OpCodes.Call && instruction.operand is MethodInfo
                { DeclaringType: { } declaring, Name: nameof(Enumerable.Take) } take
                && declaring == typeof(Enumerable) && take.GetGenericArguments().SequenceEqual([typeof(CardModel)]))
                instruction.operand = AccessTools.DeclaredMethod(typeof(VanillaDiscover), nameof(TakeFromPile));
            yield return instruction;
        }
    }

    private static IEnumerable<CardModel> Generate(Player player, IEnumerable<CardModel> candidates, int count, Rng rng)
        => CardFactory.GetDistinctForCombat(player, candidates, count + DiscoverySelection.ExtraOptions(player), rng);

    private static async Task<CardModel?> ChooseGenerated(PlayerChoiceContext context,
        IReadOnlyList<CardModel> cards, Player player, bool canSkip)
    {
        var first = await CardSelectCmd.FromChooseACardScreen(context, cards, player, canSkip);
        if (first is null) return null;
        int picks = DiscoverySelection.Picks(player, cards.Count);
        if (picks <= 1) return first;

        var remaining = cards.Where(card => card != first).ToList();
        var origin = context.LastInvolvedModel;
        var extraPicks = new List<CardModel>();
        for (int i = 1; i < picks && remaining.Count > 0; i++)
        {
            var extra = await CardSelectCmd.FromChooseACardScreen(context, remaining, player, canSkip: true);
            if (extra is null) break;
            remaining.Remove(extra);
            extraPicks.Add(extra);
        }
        if (extraPicks.Count > 0) ExtraPicks.AddOrUpdate(first, new(extraPicks, FreeThisTurn: origin is not Quasar));
        return first;
    }

    private static async Task<CardPileAddResult> AddGenerated(CardModel first, PileType pile, Player? creator,
        CardPilePosition position)
    {
        var result = await CardPileCmd.AddGeneratedCardToCombat(first, pile, creator, position);
        if (!ExtraPicks.TryGetValue(first, out var picks)) return result;
        ExtraPicks.Remove(first);
        foreach (var extra in picks.Cards)
        {
            if (picks.FreeThisTurn) extra.SetToFreeThisTurn();
            await CardPileCmd.AddGeneratedCardToCombat(extra, pile, creator, position);
        }
        return result;
    }

    private static IEnumerable<CardModel> TakeFromPile(IEnumerable<CardModel> cards, int count)
    {
        var shuffled = cards as IReadOnlyList<CardModel> ?? cards.ToArray();
        var first = shuffled.FirstOrDefault();
        return shuffled.Take(count + (first is null ? 0 : DiscoverySelection.ExtraOptions(first.Owner)));
    }

    private static async Task<IEnumerable<CardModel>> ChooseFromPile(PlayerChoiceContext context, CardPile pile,
        Player player, CardSelectorPrefs prefs, Func<CardModel, bool>? filter)
    {
        if (player.Creature.GetPowerAmount<CrossingTimelinesPower>() == 0 && !player.Relics.OfType<DecrepitMap>().Any())
            return await CardSelectCmd.FromCombatPile(context, pile, player, prefs, filter);

        var candidates = pile.Cards.Where(card => filter?.Invoke(card) != false).ToArray();
        int picks = Math.Min(candidates.Length, DiscoverySelection.Picks(player, candidates.Length));
        if (picks <= 1) return await CardSelectCmd.FromCombatPile(context, pile, player, prefs, filter);
        var selection = (await CardSelectCmd.FromCombatPile(context, pile, player,
            new CardSelectorPrefs(prefs.Prompt, 1, picks), candidates.Contains)).ToArray();
        if (selection.Length > 1) ExtraPicks.AddOrUpdate(selection[0], new(selection[1..]));
        return selection;
    }

    private static async Task<CardPileAddResult> AddFromPile(CardModel first, PileType pile, CardPilePosition position,
        AbstractModel? clonedBy, bool skipVisuals)
    {
        var result = await CardPileCmd.Add(first, pile, position, clonedBy, skipVisuals);
        if (!ExtraPicks.TryGetValue(first, out var picks)) return result;
        ExtraPicks.Remove(first);
        foreach (var extra in picks.Cards)
            await CardPileCmd.Add(extra, pile, position, clonedBy, skipVisuals);
        return result;
    }
}
