using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.UI;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

// Playtest 24: Chronoskimmer versions of other cards. Until they get their own artwork, they use the original's
// artwork flipped horizontally with its colours inverted. Cost and rarity follow the original card.
internal interface IReplacementCard
{
    CardModel Original { get; }
}

// God Byrd for the Chronoskimmer: "Deal 30 (40) Delayed damage to ALL enemies."
// It is a token card, so it is never offered on its own: it only appears in God Byrd's place.
[Pool(typeof(TokenCardPool))]
[CustomID("CHRONOSKIMMER-TEMPORAL_BYRD")]
public sealed class TemporalByrd() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Token, TargetType.AllEnemies),
    IReplacementCard
{
    public CardModel Original => ModelDb.Card<GodByrd>();
    public override CardRarity Rarity => Original.Rarity;
    protected override int CanonicalEnergyCost => Original.EnergyCost.Canonical;
    public override string PortraitPath => Original.PortraitPath;
    public override string BetaPortraitPath => Original.BetaPortraitPath;
    // The native portrait loads God Byrd's artwork, and CardReplacements turns it into the inverted version.
    public override string CustomPortraitPath => null!;
    public override IEnumerable<CardKeyword> CanonicalKeywords
        => Original.CanonicalKeywords.Append(ChronoskimmerKeywords.DelayedDamage).Distinct();
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(30, 40)];

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play) => DelayAll(context, play, Value(1));
}

internal static class CardReplacements
{
    private static readonly Dictionary<Type, Func<CardModel>> Replacements = new()
    {
        [typeof(GodByrd)] = () => ModelDb.Card<TemporalByrd>(),
    };

    private static bool IsChronoskimmer(Player? player) => player?.Character is ChronoskimmerCharacter;

    internal static CardModel Replace(CardModel card)
        => Replacements.TryGetValue(card.GetType(), out var replacement) ? replacement() : card;

    // Every card the game gives a player, whether from a reward, a shop, an event, Discovery or other random
    // generation, is created from its canonical model by one of these two methods.
    [HarmonyPatch(typeof(RunState), nameof(RunState.CreateCard), [typeof(CardModel), typeof(Player)])]
    private static class ReplaceRunCard
    {
        private static void Prefix(ref CardModel canonicalCard, Player owner)
        {
            if (IsChronoskimmer(owner)) canonicalCard = Replace(canonicalCard);
        }
    }

    [HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCard), [typeof(CardModel), typeof(Player)])]
    private static class ReplaceCombatCard
    {
        private static void Prefix(ref CardModel canonicalCard, Player owner)
        {
            if (IsChronoskimmer(owner)) canonicalCard = Replace(canonicalCard);
        }
    }

    // Combat generation picks canonical cards before creating them, so the replacement also takes the
    // original's place in those picks.
    [HarmonyPatch(typeof(CardFactory), nameof(CardFactory.GetDistinctForCombat))]
    private static class ReplaceDistinctOptions
    {
        private static void Postfix(Player player, ref IEnumerable<CardModel> __result)
        {
            if (IsChronoskimmer(player)) __result = __result.Select(ReplaceCanonical).ToArray();
        }
    }

    [HarmonyPatch(typeof(CardFactory), nameof(CardFactory.GetForCombat))]
    private static class ReplaceOptions
    {
        private static void Postfix(Player player, ref IEnumerable<CardModel> __result)
        {
            if (IsChronoskimmer(player)) __result = __result.Select(ReplaceCanonical).ToArray();
        }
    }

    private static CardModel ReplaceCanonical(CardModel card) => card.IsCanonical ? Replace(card) : card;

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.Portrait), MethodType.Getter)]
    private static class InvertPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is IReplacementCard) __result = InvertedTextures.Invert(__result, true)!;
        }
    }

    [HarmonyPatch(typeof(CardModel), nameof(CardModel.BigPortrait), MethodType.Getter)]
    private static class InvertBigPortrait
    {
        private static void Postfix(CardModel __instance, ref Texture2D __result)
        {
            if (__instance is IReplacementCard) __result = InvertedTextures.Invert(__result, true)!;
        }
    }
}
