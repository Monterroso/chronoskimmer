using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class DiscoverySelection
{
    private static CardModel[] GetPool(Player player, Func<CardModel, bool> filter, bool anyColor = false)
        => (anyColor ? ModelDb.AllCardPools : new[] { player.Character.CardPool })
            .SelectMany(p => p.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
            .Where(c => (c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare) && c.CanBeGeneratedInCombat && filter(c))
            .Distinct().ToArray();

    private static readonly HashSet<string> NextTurnCards = new(StringComparer.Ordinal)
    {
        "DODGE_AND_ROLL", "OUTMANEUVER",
        "CHRONOSKIMMER-NOT_NOW", "CHRONOSKIMMER-FORESEE_LIFE",
        "CHRONOSKIMMER-EXPECT_PAIN", "CHRONOSKIMMER-ADAPTIVE_RIPOSTE",
        "CHRONOSKIMMER-STOLEN_FUTURE", "CHRONOSKIMMER-DOPPLEGANGER",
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
            3 + player.Creature.GetPowerAmount<MultipleTimelinesPower>());
        if (options.Count == 0) return;
        var chosen = await CardSelectCmd.FromChooseACardScreen(context, options, player, canSkip: true);
        if (chosen is null || original.Pile?.Type != PileType.Draw) return;
        MakeFreeUntilPlayed(chosen);
        await CardCmd.Transform(original, chosen);
    }

    private static List<CardModel> Roll(Player player, CardModel[] pool, int count)
        => pool.Length == 0 || count <= 0 ? [] : CardFactory.GetDistinctForCombat(player, pool,
            Math.Min(count, pool.Length), player.RunState.Rng.CombatCardGeneration).ToList();

    public static async Task Run(PlayerChoiceContext context, Player player, Func<CardModel, bool> filter, int discount,
        bool randomOnly = false, int count = 1, bool anyColor = false)
    {
        if (player.Creature.CombatState is null) return;
        var pool = GetPool(player, filter, anyColor);
        var cards = Roll(player, pool, randomOnly ? count : 3 + player.Creature.GetPowerAmount<MultipleTimelinesPower>());
        if (randomOnly)
        {
            foreach (var card in cards)
                await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
            return;
        }
        await Choose(context, player, cards, discount);
    }

    public static async Task BranchingPaths(PlayerChoiceContext context, Player player, CardRarity rarity)
    {
        if (player.Creature.CombatState is null) return;
        var bonus = player.Creature.GetPowerAmount<MultipleTimelinesPower>();
        var cards = Roll(player, GetPool(player, c => c.Rarity == rarity && c.Type == CardType.Attack), 1);
        cards.AddRange(Roll(player, GetPool(player, c => c.Rarity == rarity && c.Type == CardType.Skill), 2 + bonus));
        await Choose(context, player, cards, 1);
    }

    private static async Task Choose(PlayerChoiceContext context, Player player, List<CardModel> cards, int discount)
    {
        var picks = 1 + player.Creature.GetPowerAmount<CuriosityPower>();
        if (cards.Count > 0 && player.Relics.OfType<DecrepitMap>().FirstOrDefault()?.Use() == true)
            picks = cards.Count;

        for (int i = 0; i < picks && cards.Count > 0; i++)
        {
            var card = await CardSelectCmd.FromChooseACardScreen(context, cards, player, canSkip: true);
            if (card is null) break;
            cards.Remove(card);
            if (discount == int.MaxValue)
                MakeFreeUntilPlayed(card);
            else if (discount > 0 && !card.EnergyCost.CostsX)
                card.EnergyCost.SetUntilPlayed(Math.Max(0, card.EnergyCost.GetResolved() - discount), reduceOnly: true);
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Hand, creator: player);
        }
    }
}
