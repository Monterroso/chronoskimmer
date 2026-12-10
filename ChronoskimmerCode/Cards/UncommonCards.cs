using MegaCrit.Sts2.Core.Localization.DynamicVars;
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

[CustomID("CHRONOSKIMMER-STUNNING_BLOW")]
public sealed class StunningBlow() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>()]);

    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(13, 16), (2, 3)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Attack(context, play, Scale(13, 16));
        await Apply<WeakPower>(context, play.Target!, Scale(2, 3));
    }
}

[CustomID("CHRONOSKIMMER-WEAVE")]
public sealed class Weave() : ChronoskimmerCard(0, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy), IAfterScryed
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 6)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(4, 6));
    }

    public Task AfterScryed(PlayerChoiceContext context, Player player, int scryAmount, int discardAmount,
        List<CardModel> seen, List<CardModel> discarded)
        => player == Owner && Pile?.Type == PileType.Discard
            ? CardPileCmd.Add(this, PileType.Hand)
            : Task.CompletedTask;
}

[CustomID("CHRONOSKIMMER-FOLLOW_UP")]
public sealed class FollowUp() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(21, 26)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        bool followsAttack = TimeRelic?.LastCard?.Type == CardType.Attack;
        await Delay(context, play, play.Target!, Scale(21, 26));
        if (followsAttack) await DelayedDamagePower.Resolve(context, play.Target!, consume: true);
    }
}

[CustomID("CHRONOSKIMMER-CLARITY")]
public sealed class Clarity() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        foreach (var card in await Select(context, PileType.Draw))
            DiscoverySelection.MakeFreeUntilPlayed(card);
    }
}

[CustomID("CHRONOSKIMMER-TIME_DILATION")]
public sealed class TimeDilation() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>(), HoverTipFactory.FromPower<VulnerablePower>()]);

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        if (TimeRelic?.PlaysThisTurn == 0)
            await Apply<VulnerablePower>(context, play.Target!, 2);
        else
            await Apply<WeakPower>(context, play.Target!, 2);
    }
}

[CustomID("CHRONOSKIMMER-ADAPTIVE_RIPOSTE")]
public sealed class AdaptiveRiposte() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override int DelayedBlockDisplayValue => 3;
    protected override int DelayedDamageDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(14, 18), (7, 9), (7, 9)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(14, 18));
        var power = await PowerCmd.Apply<AdaptiveRipostePower>(context, Owner.Creature, Scale(7, 9), Owner.Creature, this);
        if (power is not null) power.Source = this;
    }
}

[CustomID("CHRONOSKIMMER-STOLEN_FUTURE")]
public sealed class StolenFuture() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 5)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Draw(context, Scale(4, 5));
        await Apply<FewerCardsNextTurnPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-TOLL_OF_TIME")]
public sealed class TollOfTime() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new CalculationBaseVar(0), new ExtraDamageVar(5),
            new CalculatedDamageVar(ValueProp.Move).WithMultiplier((card, _) => card.CombatState is not null
                ? card.Owner.PlayerCombatState?.TurnNumber ?? 0 : 0)];

    protected override void OnUpgrade()
    {
        DynamicVars.ExtraDamage.UpgradeValueBy(1);
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        await DamageCmd.Attack(DynamicVars.CalculatedDamage).FromCardCompatibility(this, play)
            .Targeting(target).Execute(context);
    }
}

[CustomID("CHRONOSKIMMER-FOREIGN_INFLUENCE")]
public sealed class ForeignInfluence() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Discover(context, card => card.Type == CardType.Attack, int.MaxValue, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-PREMONITION")]
public sealed class Premonition() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Discover(context, DiscoverySelection.IsPremonitionCandidate, int.MaxValue, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-THE_LONG_GAME")]
public sealed class TheLongGame() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(50, 65)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(50, 65));
    }
}

[CustomID("CHRONOSKIMMER-NIRVANA")]
public sealed class Nirvana() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<NirvanaPower>(context, Owner.Creature, Scale(3, 4));
    }
}

[CustomID("CHRONOSKIMMER-CURIOSITY")]
public sealed class Curiosity() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<CuriosityPower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-PERFECTION_TAKES")]
public sealed class PerfectionTakes() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(10, 15)];

    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromCard(ModelDb.Card<Patience>())];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(10, 15));
        if (CombatState is { } combat)
            await CardPileCmd.AddGeneratedCardToCombat(combat.CreateCard<Patience>(Owner),
                PileType.Draw, creator: Owner, position: CardPilePosition.Bottom);
    }
}

[CustomID("CHRONOSKIMMER-CHEAT_TIME")]
public sealed class CheatTime() : ChronoskimmerCard(0, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 3)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Draw(context, Scale(2, 3));
        await Apply<CheatTimePower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-DOPPLEGANGER")]
public sealed class Doppleganger() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override bool HasEnergyCostX => true;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int amount = ResolveEnergyXValue() + (IsUpgraded ? 1 : 0);
        if (amount == 0) return;
        await Apply<NextTurnEnergyPower>(context, Owner.Creature, amount);
        await Apply<NextTurnDrawPower>(context, Owner.Creature, amount);
    }
}

[CustomID("CHRONOSKIMMER-ECHOING_STRIKE")]
public sealed class EchoingStrike() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 12)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        var target = play.Target;
        var attack = await DamageCmd.Attack(Scale(9, 12)).FromCardCompatibility(this, play).Targeting(target).Execute(context);
        int dealt = attack.Results.SelectMany(hits => hits).Sum(hit => hit.UnblockedDamage);
        if (!target.IsAlive || dealt <= 0) return;
        var power = await PowerCmd.Apply<EchoingDamagePower>(context, target, dealt, Owner.Creature, this);
        power?.Record(this, dealt);
    }
}

[CustomID("CHRONOSKIMMER-ASSURANCE")]
public sealed class Assurance() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 8)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, CardKeyword.Exhaust];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(5, 8));
        int amount = Owner.Creature.GetPowerAmount<DelayedBlockPower>();
        if (amount > 0) await CreatureCmd.GainBlock(Owner.Creature, amount, ValueProp.Unpowered, null);
    }
}

[CustomID("CHRONOSKIMMER-FORESIGHT")]
public sealed class Foresight() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 4)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<ForesightPower>(context, Owner.Creature, Scale(3, 4));
    }
}

[CustomID("CHRONOSKIMMER-DELAY_THE_INEVITABLE")]
public sealed class DelayTheInevitable() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 7)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        var cards = await Select(context, PileType.Hand, 0, int.MaxValue);
        foreach (var card in cards.Reverse())
            await CardPileCmd.Add(card, PileType.Draw, CardPilePosition.Top);
        if (cards.Count > 0) await Block(play, Scale(5, 7) * cards.Count);
    }
}

[CustomID("CHRONOSKIMMER-PERFECT_TIMING")]
public sealed class PerfectTiming() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(10, 13), (1, 2)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        var target = play.Target!;
        bool alive = target.IsAlive;
        await Attack(context, play, Scale(10, 13));
        if (alive && !target.IsAlive)
        {
            await PlayerCmd.GainEnergy(Scale(1, 2), Owner);
            await Draw(context, 2);
        }
    }
}

[CustomID("CHRONOSKIMMER-CONTINGENCY_PLAN")]
public sealed class ContingencyPlan() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10), (9, 12)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];

    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayBlock(context, play, Scale(7, 10));
        var applied = await PowerCmd.Apply<ContingencyPlanPower>(context, Owner.Creature, Scale(9, 12), Owner.Creature, this);
        if (applied is not null) applied.StartingHp = TimeRelic?.StartingHp ?? Owner.Creature.CurrentHp;
    }
}

[CustomID("CHRONOSKIMMER-PREMEDITATED_MURDER")]
public sealed class PremeditatedMurder() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(12, 15), (8, 11)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Retain, ChronoskimmerKeywords.DelayedDamage];
    public override Task AfterFlush(PlayerChoiceContext context, Player player, IReadOnlyCollection<CardModel> flushedCards, IReadOnlyCollection<CardModel> retainedCards)
    {
        if (retainedCards.Contains(this))
        {
            DynamicVars["Value1"].BaseValue += DynamicVars["Value2"].BaseValue;
            NCard.FindOnTable(this, PileType.Hand)?.UpdateVisuals(PileType.Hand, CardPreviewMode.None);
        }
        return Task.CompletedTask;
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, DynamicVars["Value1"].IntValue);
    }
}

[CustomID("CHRONOSKIMMER-FLOW_OF_TIME")]
public sealed class FlowOfTime() : ChronoskimmerCard(2, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<FlowOfTimePower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-FORESEE_CALAMITY")]
public sealed class ForeseeCalamity() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 7)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        var power = await PowerCmd.Apply<ForeseeCalamityPower>(context, Owner.Creature, Scale(5, 7), Owner.Creature, this);
        if (power is not null) power.Source = this;
    }
}

[CustomID("CHRONOSKIMMER-ALL_IN_THEIR_HEADS")]
public sealed class AllInTheirHeads() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(25, 50)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<AllInTheirHeadsPower>(context, Owner.Creature, DynamicVars["Value1"].IntValue);
    }
}

[CustomID("CHRONOSKIMMER-FORGET")]
public sealed class Forget() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(8, 10), (2, 3)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(8, 10));
        await Scry(context, Scale(2, 3));
        foreach (var card in await Select(context, PileType.Discard))
            await CardCmd.Exhaust(context, card);
    }
}

[CustomID("CHRONOSKIMMER-EPIPHANY")]
public sealed class Epiphany() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 20)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [ChronoskimmerKeywords.Buried];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(15, 20));
        await Discover(context, card => !card.EnergyCost.CostsX && card.EnergyCost.Canonical >= 2, int.MaxValue, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-NOW_AND_THEN")]
public sealed class NowAndThen() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override int DelayedBlockDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(10, 13), (12, 15)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (TimeRelic?.PlaysThisTurn == 0) await Block(play, Scale(10, 13));
        else await DelayBlock(context, play, Scale(12, 15));
    }
}

[CustomID("CHRONOSKIMMER-SELF_IMPROVEMENT")]
public sealed class SelfImprovement() : ChronoskimmerCard(0, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Innate];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<SelfImprovementPower>(context, Owner.Creature, 1);
    }
}
