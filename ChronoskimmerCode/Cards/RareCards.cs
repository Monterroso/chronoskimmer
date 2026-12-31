using Godot;
using MegaCrit.Sts2.Core.Nodes.Combat;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Combat.History.Entries;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization;
using BaseLib.Utils;
using BaseLib.Extensions;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Entities.Creatures;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-TIME_WALK")]
public sealed class TimeWalk() : ChronoskimmerCard(4, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<ExtraTurnPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-INSTANT_GRATIFICATION")]
public sealed class InstantGratification() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<InstantGratificationPower>(context, Owner.Creature, 1);
        // Playtest 26: Delayed block already queued is no longer granted when this is played; it waits for the next
        // turn like Delayed block gained afterwards. Queued Delayed damage still resolves now.
        await FlushDelayed(context, ownerOnly: true, includeBlock: false);
    }
}

[CustomID("CHRONOSKIMMER-CHAOS_FORM")]
public sealed class ChaosForm() : ChronoskimmerCard(3, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([
        HoverTipFactory.FromPower<StrengthPower>(), HoverTipFactory.FromPower<DexterityPower>(),
        HoverTipFactory.Static(StaticHoverTip.SummonStatic)
    ]);

    protected override void AddExtraArgsToDescription(LocString description)
    {
        base.AddExtraArgsToDescription(description);
        description.Add("Stars", 1);
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        // Card list 31: 1 Strength and 1 Dexterity (was 2).
        await Apply<StrengthPower>(context, Owner.Creature, 1);
        await Apply<DexterityPower>(context, Owner.Creature, 1);
        var power = await PowerCmd.Apply<ChaosFormPower>(context, Owner.Creature, 1, Owner.Creature, this);
        if (IsUpgraded) power?.AddDiscoveryStack();
    }
}

[CustomID("CHRONOSKIMMER-FUTURE_MES_PROBLEM")]
public sealed class FutureMesProblem() : ChronoskimmerCard(3, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.DelayedDamage];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        var power = await PowerCmd.Apply<ChronoskimmerBorrowedTimePower>(context, Owner.Creature, 1, Owner.Creature, this);
        ChronoskimmerBorrowedTimePower.Trace($"Future Me's Problem played slot={Owner.Creature.CombatId} power_applied={power is not null}");
    }
}

[CustomID("CHRONOSKIMMER-ONE_WITH_EVERYTHING")]
public sealed class OneWithEverything() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int BlockDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 1), (1, 1)];
    protected override int DamageDisplayValue => 1;

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];
    protected override CardKeyword[] AddOnUpgrade => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.DelayedDamage];

    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Attack(context, play, 1);
        await Block(play, 1);
        if (IsUpgraded)
        {
            await Delay(context, play, play.Target, 1);
            await DelayBlock(context, play, 1);
        }
        await PlayerCmd.GainEnergy(1, Owner);
        await PlayerCmd.GainGold(1, Owner);
        await CreatureCmd.Heal(Owner.Creature, 1);
        await Scry(context, 1);
        await Draw(context, 1);
    }
}

[CustomID("CHRONOSKIMMER-TIME_LOOP")]
public sealed class TimeLoop() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(25, 50)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<TimeLoopPower>(context, Owner.Creature, Scale(25, 50));
    }
}

[CustomID("CHRONOSKIMMER-REWRITE_FUTURE")]
public sealed class RewriteFuture() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        foreach (var card in await Select(context, PileType.Draw))
            if (card.IsTransformable) await DiscoverySelection.Replace(context, card);
    }
}

[CustomID("CHRONOSKIMMER-OMNISCIENCE")]
public sealed class Omniscience() : ChronoskimmerCard(4, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        // Playtest 29: a page turns when it is played.
        UI.ModSounds.Play(UI.ModSounds.BookPageTurn);
        // Playtest 26: the buff appears before the selection screen opens, not after the card is chosen.
        var replay = await CardReplayPower.Begin(context, this);
        var chosen = await Select(context, PileType.Draw);
        foreach (var card in chosen)
        {
            // Playtest 25: Powers are not exhausted, so they come into play (twice) as usual.
            // Other cards use the game's one-shot exhaust flag instead of gaining the Exhaust keyword.
            if (card.Type != CardType.Power) card.ExhaustOnNextPlay = true;
            await CardReplayPower.PlayTwice(context, replay, card);
        }
        if (chosen.Count == 0 && replay is not null) await replay.Cancel();
    }
}

[CustomID("CHRONOSKIMMER-MASTER_REALITY")]
public sealed class MasterReality() : ChronoskimmerCard(1, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<MasterRealityPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-DELAYED_GRATIFICATION")]
public sealed class DelayedGratification() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Retain, CardKeyword.Exhaust];
    // Playtest 26 card list (#88): draws 0 cards until Retained.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(0, 1), (0, 0)];
    public override Task AfterFlush(PlayerChoiceContext context, Player player, IReadOnlyCollection<CardModel> flushedCards, IReadOnlyCollection<CardModel> retainedCards)
    {
        if (retainedCards.Contains(this))
        {
            DynamicVars["Value1"].BaseValue++;
            DynamicVars["Value2"].BaseValue++;
            NCard.FindOnTable(this, PileType.Hand)?.UpdateVisuals(PileType.Hand, CardPreviewMode.None);
        }
        return Task.CompletedTask;
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int energy = DynamicVars["Value1"].IntValue;
        if (energy > 0) await PlayerCmd.GainEnergy(energy, Owner);
        int cards = DynamicVars["Value2"].IntValue;
        if (cards > 0) await Draw(context, cards);
    }
}

[CustomID("CHRONOSKIMMER-EPIPHANY_SKILL")]
public sealed class Epiphany() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        foreach (var type in new[] { CardType.Attack, CardType.Skill, CardType.Power })
            await Discover(context, card => card.Type == type, 1);
    }
}

[CustomID("CHRONOSKIMMER-POWERING_MY_PHASER")]
public sealed class PoweringMyPhaser() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 15)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override bool HasEnergyCostX => true;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard(ModelDb.Card<NowToken>())];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int amount = ResolveEnergyXValue() + (IsUpgraded ? 1 : 0);
        await Attack(context, play, Scale(9, 15));
        if (CombatState is not { } combat || !CombatManager.Instance.IsInProgress) return;
        var expunger = combat.CreateCard<NowToken>(Owner);
        expunger.Hits = amount;
        CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(expunger,
            PileType.Draw, creator: Owner, position: CardPilePosition.Random));
    }
}

[CustomID("CHRONOSKIMMER-TIME_INVESTMENT")]
public sealed class TimeInvestment() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<InvestmentPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-PARALLEL_TIMELINE")]
public sealed class ParallelTimeline() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Apply<TimelineCrossoverPower>(context, Owner.Creature, 1);
}

[CustomID("CHRONOSKIMMER-KEEPSAKE")]
public sealed class Keepsake() : ChronoskimmerCard(-1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Unplayable, CardKeyword.Retain];
    protected override CardKeyword[] RemoveOnUpgrade => [ChronoskimmerKeywords.Buried];

    public override Task AfterPlayerTurnStart(PlayerChoiceContext context, Player player)
        => player == Owner && Pile?.Type == PileType.Hand ? PlayerCmd.GainEnergy(1, Owner) : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-REWIND")]
public sealed class Rewind() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(8, 8)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Value(1));
        if (play.Target is { IsAlive: true, Monster: { } monster } && CombatManager.Instance.History.Entries
            .OfType<MonsterPerformedMoveEntry>().LastOrDefault(entry => entry.Monster == monster) is { } previous)
            monster.SetMoveImmediate(previous.Move, forceTransition: true);
        if (!CombatManager.Instance.IsInProgress) return;
        await UI.OrderedHandSelection.MoveToTop(context, this, required: true);
    }
}

[CustomID("CHRONOSKIMMER-WANDERLUST")]
public sealed class Wanderlust() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    // Playtest 27 card list: the upgrade lowers the cost to 1 instead of discounting the Discovered card.
    protected override int CostUpgrade => -1;

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => PowerCmd.Apply<WanderlustPower>(context, Owner.Creature, 1, Owner.Creature, this);
}

[CustomID("CHRONOSKIMMER-STUCK_ON_REPLAY")]
public sealed class StuckOnReplay() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.DelayedDamage, ChronoskimmerKeywords.DelayedBlock];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await FlushDelayed(context, consume: false);
    }
}

[CustomID("CHRONOSKIMMER-DOUBLE_TIME")]
public sealed class DoubleTime() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 1)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<DuplicationPower>(context, Owner.Creature, 1);
        await Apply<LoseEnergyNextTurnPower>(context, Owner.Creature, Scale(2, 1));
    }
}

[Pool(typeof(MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool))]
[CustomID("CHRONOSKIMMER-DEJA_VU_STRIKE")]
public sealed class DejaVuStrike() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 1)];
    protected override int DamageDisplayValue => 1;

    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.DelayedDamage];
    protected override CardKeyword[] RemoveOnUpgrade => [ChronoskimmerKeywords.Buried];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        await Attack(context, play, 1);
        if (target.IsHittable) await Apply<DejaVuStrikePower>(context, target, 1);
    }
}

[CustomID("CHRONOSKIMMER-ON_A_TIMER")]
public sealed class OnATimer() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(12, 12)];
    protected override int CostUpgrade => -1;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Retain];

    public override Task BeforeCombatStart() => PilePassives.RefreshTimer(Owner);

    public override Task AfterCardDrawn(PlayerChoiceContext context, CardModel card, bool fromHandDraw)
        // Playtest 23: blockable damage, so Delayed block granted at the start of the turn can block it.
        => card == this ? CreatureCmd.Damage(context, Owner.Creature, Value(1),
            ValueProp.Unpowered, dealer: null, cardSource: this, cardPlay: null) : Task.CompletedTask;

    [HarmonyPatch]
    private static class GroupKeywords
    {
        private static readonly Func<CardKeyword, string> CardText =
            AccessTools.MethodDelegate<Func<CardKeyword, string>>(
                AccessTools.Method("MegaCrit.Sts2.Core.Entities.Cards.CardKeywordExtensions:GetCardText"));

        private static System.Reflection.MethodBase TargetMethod()
            => AccessTools.GetDeclaredMethods(typeof(CardModel)).Single(method =>
                method.Name == nameof(CardModel.GetDescriptionForPile) && method.GetParameters().Length == 3);

        private static void Postfix(CardModel __instance, ref string __result)
        {
            CardKeyword otherKeyword = __instance switch
            {
                OnATimer => CardKeyword.Retain,
                LessonsOfThePast => CardKeyword.Unplayable,
                _ => CardKeyword.None
            };
            if (otherKeyword == CardKeyword.None) return;
            string buried = CardText(ChronoskimmerKeywords.Buried);
            string retain = CardText(otherKeyword);
            var lines = __result.Split('\n').ToList();
            int a = lines.IndexOf(buried), b = lines.IndexOf(retain);
            if (a < 0 || b < 0) return;
            lines[Math.Min(a, b)] = $"{buried} {retain}";
            lines.RemoveAt(Math.Max(a, b));
            __result = string.Join('\n', lines);
        }
    }

    [HarmonyPatch(typeof(CardCmd), nameof(CardCmd.DiscardAndDraw))]
    private static class KeepFromDiscard
    {
        private static void Prefix(ref IEnumerable<CardModel> cardsToDiscard)
            => cardsToDiscard = cardsToDiscard.Where(card => card is not OnATimer);
    }

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play) => Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-PROPHECY_FULFILLED")]
public sealed class ProphecyFulfilled() : ChronoskimmerCard(6, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
{
    private int _scriesOnLastPlay;

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (card != this) return false;
        modifiedCost = Math.Max(0, originalCost - (CombatCardHistory.ScryCount(CombatState, Owner.Creature) - _scriesOnLastPlay));
        return modifiedCost != originalCost;
    }
    protected override (int Basic, int Upgraded)[] DisplayValues => [(50, 60)];
    protected override int DamageDisplayValue => 1;

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        _scriesOnLastPlay = CombatCardHistory.ScryCount(CombatState, Owner.Creature);
        return Attack(context, play, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-LESSONS_OF_THE_PAST")]
public sealed class LessonsOfThePast() : ChronoskimmerCard(-1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 2)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Unplayable];
    protected override CardKeyword[] RemoveOnUpgrade => [ChronoskimmerKeywords.Buried];
    internal int PassiveBonus => Value(1);
}
