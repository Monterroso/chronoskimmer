using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.CardSelection;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class DiscoverySelection
{
    internal static int ExtraOptions(Player player) => player.Creature.GetPowerAmount<CuriosityPower>();

    internal static int Picks(Player player, int count)
        => count > 0 && player.Relics.OfType<DecrepitMap>().FirstOrDefault()?.Use() == true
            ? count : 1 + player.Creature.GetPowerAmount<TimelineCrossoverPower>();

    private static CardModel[] GetPool(Player player, Func<CardModel, bool> filter, bool anyColor = false)
        => (anyColor ? ModelDb.AllCardPools : new[] { player.Character.CardPool })
            .SelectMany(p => p.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
            .Where(c => (c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare) && c.CanBeGeneratedInCombat && filter(c))
            .Distinct().ToArray();

    private static readonly HashSet<string> NextTurnCards = new(StringComparer.Ordinal)
    {
        "DODGE_AND_ROLL", "OUTMANEUVER",
        "CHRONOSKIMMER-NOT_NOW", "CHRONOSKIMMER-REPEAT_DEFEND",
        "CHRONOSKIMMER-EXPECT_PAIN", "CHRONOSKIMMER-ADAPTIVE_RIPOSTE",
        "CHRONOSKIMMER-STOLEN_FUTURE",
        "CHRONOSKIMMER-DOUBLE_TIME"
    };

    internal static void MakeFreeUntilPlayed(CardModel card)
    {
        if (!card.EnergyCost.CostsX) card.EnergyCost.SetUntilPlayed(0);
        if (!card.HasStarCostX && card.GetStarCostWithModifiers() > 0)
            card.SetStarCostUntilPlayed(0);
    }

    public static bool IsPremonitionCandidate(CardModel card)
        => card.Keywords.Contains(CardKeyword.Retain) || NextTurnCards.Contains(card.Id.Entry);

    public static async Task Replace(PlayerChoiceContext context, CardModel original)
    {
        var player = original.Owner;
        var options = Roll(player, GetPool(player, c => c.Id != original.Id),
            3 + ExtraOptions(player));
        if (options.Count == 0) return;
        var chosen = await ChooseOne(context, options, player, canSkip: true);
        if (chosen is null || original.Pile?.Type != PileType.Draw) return;
        MakeFreeUntilPlayed(chosen);
        await CardCmd.Transform(original, chosen);
    }

    private static List<CardModel> Roll(Player player, CardModel[] pool, int count)
        => pool.Length == 0 || count <= 0 ? [] : CardFactory.GetDistinctForCombat(player, pool,
            Math.Min(count, pool.Length), player.RunState.Rng.CombatCardGeneration).ToList();

    public static async Task Run(PlayerChoiceContext context, Player player, Func<CardModel, bool> filter, int discount,
        bool randomOnly = false, int count = 1, bool anyColor = false, bool exhaust = false, CardModel? source = null)
    {
        if (player.Creature.CombatState is null) return;
        var pool = GetPool(player, c => c.Id != source?.Id && filter(c), anyColor);
        var cards = Roll(player, pool, randomOnly ? count : 3 + ExtraOptions(player));
        if (randomOnly)
        {
            foreach (var card in cards)
                await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
            return;
        }
        await Choose(context, player, cards, discount, exhaust);
    }

    public static async Task BranchingPaths(PlayerChoiceContext context, CardModel source, bool discounted)
    {
        var player = source.Owner;
        if (player.Creature.CombatState is null) return;
        var cards = new List<CardModel>();
        var types = new[] { CardType.Attack, CardType.Skill, CardType.Power };
        int count = 3 + ExtraOptions(player);
        for (int i = 0; i < count; i++)
        {
            var type = types[i % types.Length];
            cards.AddRange(Roll(player, GetPool(player, c => c.Rarity == CardRarity.Uncommon && c.Type == type
                && cards.All(option => option.Id != c.Id)), 1));
        }
        await Choose(context, player, cards, discounted ? 1 : 0);
    }

    public static async Task Glimpse(PlayerChoiceContext context, CardModel source)
    {
        var player = source.Owner;
        if (player.Creature.CombatState is null) return;
        var top = PileType.Draw.GetPile(player).Cards.FirstOrDefault();
        bool IsOther(CardModel card) => card.Id != source.Id;
        int count = 3 + ExtraOptions(player);
        List<CardModel> options;
        if (top is null)
        {
            // The empty-pile exception can generate types normally excluded from Discover.
            var combat = player.Creature.CombatState;
            options = ModelDb.AllCards.Where(card => IsOther(card)
                && card is not (Cards.Doppleganger or Cards.DejaVuStrike) && card.IsAllowedInRun(player.RunState))
                .TakeRandom(count, player.RunState.Rng.CombatCardGeneration)
                .Select(card => combat.CreateCard(card, player)).ToList();
        }
        else
        {
            var matching = GetPool(player, card => IsOther(card) && card.Type == top.Type);
            options = Roll(player, matching.Length > 0 ? matching : GetPool(player, IsOther, anyColor: true), count);
        }
        await Choose(context, player, options, int.MaxValue);
    }

    internal static async Task<CardModel?> ChooseOne(PlayerChoiceContext context, IReadOnlyList<CardModel> cards,
        Player player, bool canSkip)
    {
        if (cards.Count == 0) return null;
        if (cards.Count <= 3) return await CardSelectCmd.FromChooseACardScreen(context, cards, player, canSkip);

        var prompt = new LocString("static_hover_tips", "CHRONOSKIMMER-DISCOVER.prompt");
        var prefs = new CardSelectorPrefs(prompt, canSkip ? 0 : 1, 1) { RequireManualConfirmation = true };
        return (await CardSelectCmd.FromSimpleGrid(context, cards, player, prefs)).FirstOrDefault();
    }

    private static async Task Choose(PlayerChoiceContext context, Player player, List<CardModel> cards, int discount,
        bool exhaust = false)
    {
        int picks = Picks(player, cards.Count);
        for (int i = 0; i < picks && cards.Count > 0; i++)
        {
            var card = await ChooseOne(context, cards, player, canSkip: true);
            if (card is null) break;
            cards.Remove(card);
            if (discount == int.MaxValue)
                MakeFreeUntilPlayed(card);
            else if (discount > 0 && !card.EnergyCost.CostsX)
                card.EnergyCost.SetUntilPlayed(Math.Max(0, card.EnergyCost.GetResolved() - discount), reduceOnly: true);
            if (exhaust && !card.Keywords.Contains(CardKeyword.Exhaust)) CardCmd.ApplyKeyword(card, CardKeyword.Exhaust);
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
        }
    }
}
