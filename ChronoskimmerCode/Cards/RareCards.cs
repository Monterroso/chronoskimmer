using MegaCrit.Sts2.Core.HoverTips;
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
        await FlushDelayed(context);
    }
}

[CustomID("CHRONOSKIMMER-CHAOS_FORM")]
public sealed class ChaosForm() : ChronoskimmerCard(3, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Ethereal, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Ethereal];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<StrengthPower>(context, Owner.Creature, 3);
        await Apply<DexterityPower>(context, Owner.Creature, 3);
        await Apply<ChaosFormPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-BORROWED_TIME")]
public sealed class BorrowedTime() : ChronoskimmerCard(3, CardType.Power, CardRarity.Rare, TargetType.Self)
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
    protected override (int Basic, int Upgraded)[] DisplayValues => [(20, 40)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<TimeLoopPower>(context, Owner.Creature, Scale(20, 40));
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

[CustomID("CHRONOSKIMMER-CONJURE_BLADE")]
public sealed class ConjureBlade() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 15)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override bool HasEnergyCostX => true;

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard(ModelDb.Card<Expunger>())];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int amount = ResolveEnergyXValue() + (IsUpgraded ? 1 : 0);
        await Attack(context, play, Scale(9, 15));
        if (CombatState is not { } combat) return;
        var expunger = combat.CreateCard<Expunger>(Owner);
        expunger.Hits = amount;
        await CardPileCmd.AddGeneratedCardToCombat(expunger, PileType.Draw, creator: Owner, position: CardPilePosition.Random);
    }
}

[CustomID("CHRONOSKIMMER-ESTABLISHMENT")]
public sealed class Establishment() : ChronoskimmerCard(2, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<EstablishmentPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-CROSSING_TIMELINES")]
public sealed class CrossingTimelines() : ChronoskimmerCard(1, CardType.Power, CardRarity.Rare, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Apply<CrossingTimelinesPower>(context, Owner.Creature, 1);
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
public sealed class Rewind() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override void AddExtraArgsToDescription(LocString description)
    {
        base.AddExtraArgsToDescription(description);
        var old = CombatState is { } combat ? CombatCardHistory.PreviousEnd(combat, Owner.Creature) : null;
        description.Add("PreviousHp", old?.Hp.ToString() ?? "—");
        description.Add("PreviousBlock", old?.Block.ToString() ?? "—");
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (CombatCardHistory.PreviousEnd(CombatState, Owner.Creature) is not { } old) return;
        await CreatureCmd.SetCurrentHp(Owner.Creature, old.Hp);
        await CreatureCmd.LoseBlock(context, Owner.Creature, Owner.Creature.Block, Owner.Creature);
        if (old.Block > 0) await CreatureCmd.GainBlock(Owner.Creature, old.Block, ValueProp.Unpowered, null);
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
public sealed class DejaVuStrike() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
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
public sealed class ImpendingDoom() : ChronoskimmerCard(13, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(66, 77), (2, 3)];
    protected override int DamageDisplayValue => 1;

    public override bool TryModifyEnergyCostInCombat(CardModel card, decimal originalCost, out decimal modifiedCost)
    {
        modifiedCost = originalCost;
        if (card != this || Pile?.IsCombatPile != true) return false;
        modifiedCost = Math.Max(0, originalCost - Scale(2, 3) * CombatCardHistory.ScryCount(CombatState, Owner.Creature));
        return modifiedCost != originalCost;
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(66, 77));
    }
}

[CustomID("CHRONOSKIMMER-LESSONS_OF_THE_PAST")]
public sealed class LessonsOfThePast() : ChronoskimmerCard(-1, CardType.Skill, CardRarity.Rare, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, CardKeyword.Unplayable];
    public override decimal ModifyDamageAdditive(Creature? target, decimal amount, ValueProp props, Creature? dealer, CardModel? cardSource, CardPlay? cardPlay)
        => (Pile?.Type is PileType.Hand or PileType.Discard) && dealer == Owner.Creature && props.IsPoweredAttack() ? Scale(2, 3) : 0;
    public override decimal ModifyBlockAdditive(Creature target, decimal block, ValueProp props, CardModel? cardSource, CardPlay? cardPlay)
        => (Pile?.Type is PileType.Hand or PileType.Discard) && target == Owner.Creature && props.IsPoweredCardOrMonsterMoveBlock() ? Scale(2, 3) : 0;
}
