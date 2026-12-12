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
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<ChronoskimmerExtraTurnPower>(context, Owner.Creature, 1);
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
        await FlushDelayed(context, ownerOnly: true);
    }
}

[CustomID("CHRONOSKIMMER-CHAOS_FORM")]
public sealed class ChaosForm() : ChronoskimmerCard(3, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal, ChronoskimmerKeywords.Discover];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<StrengthPower>(context, Owner.Creature, 2);
        await Apply<DexterityPower>(context, Owner.Creature, 2);
        await Apply<ChaosFormPower>(context, Owner.Creature, 1);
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
        if (power is not null && Owner.Creature.GetPower<BlockNextTurnPower>() is { } delayed)
            await DelayedBlock.Resolve(context, delayed, consume: true);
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
        foreach (var card in await Select(context, PileType.Draw))
        {
            await CardCmd.AutoPlay(context, card, null);
            if (card.Pile?.Type != PileType.Exhaust) await CardCmd.AutoPlay(context, card, null);
            if (card.Pile?.Type != PileType.Exhaust) await CardCmd.Exhaust(context, card);
        }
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
    protected override (int Basic, int Upgraded)[] DisplayValues => [(0, 1), (1, 1)];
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
        await Draw(context, DynamicVars["Value2"].IntValue);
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

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard(ModelDb.Card<Phaser>())];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int amount = ResolveEnergyXValue() + (IsUpgraded ? 1 : 0);
        await Attack(context, play, Scale(9, 15));
        if (CombatState is not { } combat || !CombatManager.Instance.IsInProgress) return;
        var expunger = combat.CreateCard<Phaser>(Owner);
        expunger.Hits = amount;
        await CardPileCmd.AddGeneratedCardToCombat(expunger, PileType.Play, creator: Owner);
        await CardPileCmd.Add(expunger, PileType.Draw, CardPilePosition.Random, this);
    }
}

[CustomID("CHRONOSKIMMER-INVESTMENT")]
public sealed class Investment() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<InvestmentPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-TIMELINE_CROSSOVER")]
public sealed class TimelineCrossover() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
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
        var hand = PileType.Hand.GetPile(Owner);
        foreach (var card in hand.Cards.Reverse().ToArray())
            await CardPileCmd.Add(card, PileType.Draw, CardPilePosition.Top, this);
    }
}

[CustomID("CHRONOSKIMMER-WANDERLUST")]
public sealed class Wanderlust() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];

    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<WanderlustPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-FAST_FORWARD")]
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
        var power = await PowerCmd.Apply<CardReplayPower>(context, Owner.Creature, 1, Owner.Creature, this);
        if (power is not null) power.Source = this;
        await Apply<LoseEnergyNextTurnPower>(context, Owner.Creature, Scale(2, 1));
    }
}

[CustomID("CHRONOSKIMMER-DEJAVU")]
public sealed class DejaVuStrike() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Token, TargetType.AnyEnemy)
{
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

[CustomID("CHRONOSKIMMER-IMPENDING_DOOM")]
public sealed class ImpendingDoom() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(10, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Retain];

    public override decimal ModifyHandDraw(Player player, decimal count)
        => player == Owner && Pile?.Type == PileType.Draw ? count + 1 : count;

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
            if (__instance is not ImpendingDoom) return;
            string buried = CardText(ChronoskimmerKeywords.Buried);
            string retain = CardText(CardKeyword.Retain);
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
            => cardsToDiscard = cardsToDiscard.Where(card => card is not ImpendingDoom);
    }

    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => CreatureCmd.Damage(context, Owner.Creature, Value(1), ValueProp.Unpowered | ValueProp.Unblockable, this, play);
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
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Unplayable];
    private static int Bonus(Creature? creature)
    {
        if (creature?.Player?.PlayerCombatState is not { } state) return 0;
        return state.Hand.Cards.Concat(state.DiscardPile.Cards)
            .OfType<LessonsOfThePast>().Sum(card => card.Value(1));
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles))]
    private static class RefreshAffectedHand
    {
        private static void Postfix(CardModel card, PileType oldPile, ref Task __result)
        {
            if (card is LessonsOfThePast && oldPile != card.Pile?.Type
                && (oldPile is PileType.Hand or PileType.Discard || card.Pile?.Type is PileType.Hand or PileType.Discard))
                __result = Refresh(__result, card);
        }

        private static async Task Refresh(Task original, CardModel card)
        {
            await original;
            if (NPlayerHand.Instance is not { } hand) return;
            foreach (var holder in hand.ActiveHolders)
                if (holder.CardModel?.Owner == card.Owner) holder.UpdateCard();
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyDamage))]
    private static class AddStrength
    {
        private static void Prefix(Creature? dealer, Creature? target, CardModel? cardSource, CardPlay? cardPlay,
            ValueProp props, ModifyDamageHookType modifyDamageHookType, ref decimal damage)
        {
            if (DelayedDamagePower.IsFixed && DelayedDamagePower.MatchingDamage(target, cardSource, cardPlay)) return;
            if (props.IsPoweredAttack() && modifyDamageHookType.HasFlag(ModifyDamageHookType.Additive))
                damage += Bonus(dealer ?? cardSource?.Owner.Creature);
        }
    }

    [HarmonyPatch(typeof(Hook), nameof(Hook.ModifyBlock))]
    private static class AddDexterity
    {
        private static void Prefix(Creature target, ValueProp props, CardModel? cardSource, ref decimal block)
        {
            if (props.IsPoweredCardOrMonsterMoveBlock()) block += Bonus(cardSource?.Owner.Creature ?? target);
        }
    }
}
