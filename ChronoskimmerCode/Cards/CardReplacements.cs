using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.UI;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Nodes.CommonUi;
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

    // Playtest 26: the generic CreateCard<T>() casts its result to T, so it must get the card it asked for. Byrdine
    // calls CreateCard<GodByrd>() and crashed with an InvalidCastException when Temporal Byrd came back. While
    // Byrdine's own code runs, God Byrd is left alone here and swapped where it is transformed into (see
    // ReplaceTransformTarget) or, failing that, once Byrdine is obtained (see ReplaceByrdineCard).
    // Playtest 26-1: this used to be done by patching CreateCard<GodByrd>. Reference-type instantiations of a generic
    // method share one compiled body, and Harmony compiles its replacement with T = GodByrd, so every CreateCard<T>()
    // in the game returned a God Byrd (a new run started with one in the deck). Only Byrdine's methods are patched now.
    [ThreadStatic] private static int _keepOriginalDepth;

    // Every card the game gives a player, whether from a reward, a shop, an event, Discovery or other random
    // generation, is created from its canonical model by one of these two methods.
    [HarmonyPatch(typeof(RunState), nameof(RunState.CreateCard), [typeof(CardModel), typeof(Player)])]
    private static class ReplaceRunCard
    {
        private static void Prefix(ref CardModel canonicalCard, Player owner)
        {
            if (_keepOriginalDepth == 0 && IsChronoskimmer(owner)) canonicalCard = Replace(canonicalCard);
        }
    }

    [HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCard), [typeof(CardModel), typeof(Player)])]
    private static class ReplaceCombatCard
    {
        private static void Prefix(ref CardModel canonicalCard, Player owner)
        {
            if (_keepOriginalDepth == 0 && IsChronoskimmer(owner)) canonicalCard = Replace(canonicalCard);
        }
    }

    // Byrdine's async methods run their steps in compiler-generated MoveNext methods, so each step is wrapped.
    // Inside them only God Byrd is kept (the only card with a replacement), so other cards are unaffected.
    // It is applied by hand from MainFile, after PatchAll, so a failure here only logs a warning.
    internal static class KeepTypedCreateCard
    {
        internal static void Apply(Harmony harmony)
        {
            var prefix = new HarmonyMethod(AccessTools.Method(typeof(KeepTypedCreateCard), nameof(Prefix)));
            var finalizer = new HarmonyMethod(AccessTools.Method(typeof(KeepTypedCreateCard), nameof(Finalizer)));
            foreach (var name in new[] { nameof(Byrdine.AfterObtained), nameof(Byrdine.BeforeCombatStart), nameof(Byrdine.SummonPet) })
            {
                try
                {
                    var step = AccessTools.AsyncMoveNext(AccessTools.Method(typeof(Byrdine), name))
                        ?? throw new MissingMethodException(nameof(Byrdine), name);
                    harmony.Patch(step, prefix: prefix, finalizer: finalizer);
                }
                catch (Exception error)
                {
                    MainFile.Logger.Warn($"Could not patch Byrdine.{name}: {error.Message}");
                }
            }
        }

        private static void Prefix() => _keepOriginalDepth++;
        private static Exception? Finalizer(Exception? __exception)
        {
            _keepOriginalDepth--;
            return __exception;
        }
    }

    // Byrdine transforms Byrd Swoop into the God Byrd it created. For the Chronoskimmer the transform now makes the
    // replacement card instead, keeping its upgrade.
    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.Transform), [typeof(CardModel), typeof(CardModel), typeof(CardPreviewStyle)])]
    private static class ReplaceTransformTarget
    {
        private static void Prefix(CardModel original, ref CardModel replacement)
        {
            if (!IsChronoskimmer(replacement.Owner) || !Replacements.ContainsKey(replacement.GetType())) return;
            var owner = replacement.Owner;
            ICardScope? scope = original.Pile?.Type != PileType.Deck && owner.Creature.CombatState is CombatState combat
                ? combat : owner.RunState;
            if (scope is null) return;
            bool upgraded = replacement.IsUpgraded;
            var swapped = scope.CreateCard(Replace(replacement), owner);
            if (upgraded && swapped.IsUpgradable) CardCmd.Upgrade(swapped, CardPreviewStyle.None);
            replacement = swapped;
        }
    }

    // Fallback: if Byrdine put a God Byrd in the deck some other way, turn it into the replacement afterwards.
    [HarmonyPatch(typeof(Byrdine), nameof(Byrdine.AfterObtained))]
    private static class ReplaceByrdineCard
    {
        private static void Postfix(Byrdine __instance, ref Task __result)
        {
            if (IsChronoskimmer(__instance.Owner)) __result = ReplaceInDeck(__result, __instance.Owner);
        }

        private static async Task ReplaceInDeck(Task original, Player owner)
        {
            await original;
            foreach (var card in owner.Deck.Cards.Where(card => Replacements.ContainsKey(card.GetType())).ToArray())
                await CardCmd.Transform(card, card, CardPreviewStyle.None);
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
