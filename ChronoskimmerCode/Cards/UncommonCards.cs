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
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Nodes.Cards;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-DAZZLING_BLOW")]
public sealed class DazzlingBlow() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>()]);

    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(14, 17), (2, 3)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Attack(context, play, Scale(14, 17));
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

    // Playtest 26 clarifications (#88): glow like Courage when the owner's last finished card play in this combat
    // was an Attack, including one played on an earlier turn. The game's combat history lasts the whole combat.
    private bool FollowsAttack => CombatState is not null && CombatManager.Instance.History.CardPlaysFinished
        .LastOrDefault(entry => entry.Actor == Owner.Creature)?.CardPlay.Card.Type == CardType.Attack;

    protected override bool ShouldGlowGoldInternal => FollowsAttack;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        bool followsAttack = FollowsAttack;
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
        foreach (var card in await CombatCardSelection.Choose(context, this, PileType.Draw,
            filter: card => !card.Keywords.Contains(CardKeyword.Unplayable)))
            DiscoverySelection.MakeFreeUntilPlayed(card);
    }
}

[CustomID("CHRONOSKIMMER-TIME_DILATION")]
public sealed class TimeDilation() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override bool ShouldGlowGoldInternal => IsFirstPlayOfTurn;
    protected override IEnumerable<IHoverTip> ExtraHoverTips => base.ExtraHoverTips.Concat([HoverTipFactory.FromPower<WeakPower>(), HoverTipFactory.FromPower<VulnerablePower>()]);

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        if (IsFirstPlayOfTurn)
            await Apply<VulnerablePower>(context, play.Target!, 2);
        else
            await Apply<WeakPower>(context, play.Target!, 2);
    }
}

[CustomID("CHRONOSKIMMER-ADAPTIVE_RIPOSTE")]
public sealed class AdaptiveRiposte() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy, gainsBlock: true)
{
    protected override int DamageDisplayValue => 1;
    protected override int BlockDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(6, 9), (10, 13), (2, 3)];
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromPower<VulnerablePower>()];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        bool attacking = target.Monster?.IntendsToAttack == true;
        await Attack(context, play, Value(1));
        if (CombatManager.Instance.IsOverOrEnding) return;
        if (attacking) await Block(play, Value(2));
        else if (target.IsAlive) await Apply<VulnerablePower>(context, target, Value(3));
    }
}

[CustomID("CHRONOSKIMMER-TOLL_OF_TIME")]
public sealed class TollOfTime() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new CalculationBaseVar(0), new ExtraDamageVar(5),
            new CalculatedDamageVar(ValueProp.Move).WithMultiplier((card, _) => card.IsMutable
                ? card.Owner?.PlayerCombatState?.TurnNumber ?? 0 : 0)];

    protected override void OnUpgrade()
    {
        DynamicVars.ExtraDamage.UpgradeValueBy(1);
    }

    // Playtest 29: the bell is 60% higher on turn 1 and 10% lower on each later turn, so it is at its own pitch on turn
    // 7, down to 40% lower from turn 11 on.
    internal static float PitchForTurn(int turn) => 1f + Math.Max(-0.4f, 0.6f - 0.1f * (Math.Max(1, turn) - 1));

    internal float BellPitch => PitchForTurn(Owner?.PlayerCombatState?.TurnNumber ?? 1);

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        // Playtest 27: the supplied bell toll is the attack sound.
        // Playtest 29: its pitch follows the turn instead of shifting at random (BellPitch).
        var attack = DamageCmd.Attack(DynamicVars.CalculatedDamage).FromCardCompatibility(this, play).Targeting(target);
        // Playtest 29-1: the bell starts first and the hit lands at its impact (AttackSounds.SetTimedSound).
        UI.AttackSounds.SetTimedSound(attack, UI.ModSounds.BellToll, BellPitch);
        await attack.Execute(context);
    }
}

[CustomID("CHRONOSKIMMER-GLIMPSE_CHAOS")]
public sealed class GlimpseChaos() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    internal bool EmptyDrawPile => CombatState is not null && PileType.Draw.GetPile(Owner).Cards.Count == 0;

    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => DiscoverySelection.Glimpse(context, this);

    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];
}

[CustomID("CHRONOSKIMMER-PREMONITION")]
public sealed class Premonition() : ChronoskimmerCard(2, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    // Card list 30: costs 2 and gains 5 (7) block first.
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 7)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Discover];
    protected override IEnumerable<IHoverTip> ExtraHoverTips => [HoverTipFactory.FromKeyword(CardKeyword.Retain)];
    protected override CardKeyword[] RemoveOnUpgrade => [CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(5, 7));
        await Discover(context, DiscoverySelection.PremonitionFilter(Owner), int.MaxValue, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-THE_LONG_GAME")]
public sealed class TheLongGame() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(40, 50)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        await Delay(context, play, play.Target!, Scale(40, 50));
    }
}

[CustomID("CHRONOSKIMMER-NIRVANA")]
public sealed class Nirvana() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<NirvanaPower>(context, Owner.Creature, Scale(3, 4));
    }
}

[CustomID("CHRONOSKIMMER-CURIOSITY")]
public sealed class Curiosity() : ChronoskimmerCard(0, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override (int Basic, int Upgraded)[] DisplayValues => [(1, 2)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override Task OnPlay(PlayerChoiceContext context, CardPlay play)
        => Apply<CuriosityPower>(context, Owner.Creature, DynamicVars["Value1"].IntValue);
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
            CardCmd.PreviewCardPileAdd(await CardPileCmd.AddGeneratedCardToCombat(combat.CreateCard<Patience>(Owner),
                PileType.Draw, creator: Owner, position: CardPilePosition.Bottom));
    }
}

[CustomID("CHRONOSKIMMER-CARPE_DIEM")]
public sealed class CarpeDiem() : ChronoskimmerCard(0, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(2, 3)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Draw(context, Value(1));
        await Apply<CheatTimePower>(context, Owner.Creature, 1);
    }
}

[Pool(typeof(MegaCrit.Sts2.Core.Models.CardPools.TokenCardPool))]
[CustomID("CHRONOSKIMMER-DOPPELGANGER")]
public sealed class Doppleganger() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Token, TargetType.Self)
{
    public override bool CanBeGeneratedInCombat => false;
    public override bool CanBeGeneratedByModifiers => false;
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
        int dealt = attack.Results.SelectMany(hits => hits).Where(hit => hit.Receiver == target)
            .Sum(hit => hit.BlockedDamage + hit.UnblockedDamage); // Playtest 23: blocked damage counts too.
        if (!target.IsAlive || dealt <= 0) return;
        var power = await PowerCmd.Apply<EchoingDamagePower>(context, target, dealt, Owner.Creature, this);
        power?.Record(this, dealt);
        // Playtest 26: the first Delayed damage is an attack (the amount stays the damage dealt). The repeats at the
        // start of each turn are still ability damage.
        await DelayedDamagePower.Enqueue(context, target, this, dealt, 1, alreadyModified: true, nonAttack: false);
    }
}

[CustomID("CHRONOSKIMMER-ASSURANCE")]
public sealed class Assurance() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 10)];
    // Playtest 29-1 card list: the upgrade no longer adds Retain.
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock, CardKeyword.Exhaust];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Block(play, Scale(7, 10));
        await Apply<AssurancePower>(context, Owner.Creature, 1);
    }
}

[CustomID("CHRONOSKIMMER-FORESIGHT")]
public sealed class Foresight() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override int[] RealityValueIndices => [1];
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<ForesightPower>(context, Owner.Creature, Value(1));
    }
}

[CustomID("CHRONOSKIMMER-DELAY_THE_INEVITABLE")]
public sealed class DelayTheInevitable() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override int BlockDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(5, 6)];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int count = await UI.OrderedHandSelection.MoveToTop(context, this, required: false);
        if (count > 0) await Block(play, Value(1) * count);
    }
}

[CustomID("CHRONOSKIMMER-PERFECT_TIMING")]
public sealed class PerfectTiming() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Discover];
    protected override int[] RealityValueIndices => [2];
    protected override int DamageDisplayValue => 1;
    // Playtest 29 card list: costs 2, deals 18 (21) and gains 2 (3) energy.
    protected override (int Basic, int Upgraded)[] DisplayValues => [(18, 21), (2, 3)];

    // Playtest 28-1: the hit plays the supplied anvil drop, or the metal pipe one time in a hundred. The pick uses the
    // run's shared Niche random stream while the card is played, which every client does in the same order, so all
    // players hear the same sound. Playtest 29: both files were replaced by the versions with an impact time.
    internal const string AnvilDrop = UI.ModSounds.AnvilDrop;
    internal const string MetalPipe = UI.ModSounds.MetalPipe;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is null) return;
        var target = play.Target!;
        bool alive = target.IsAlive;
        string sound = Owner.RunState.Rng.Niche.NextInt(100) == 0 ? MetalPipe : AnvilDrop;
        var attack = DamageCmd.Attack(Value(1)).FromCardCompatibility(this, play).Targeting(target);
        // Playtest 29-1: the sound starts first and the hit lands at its impact (AttackSounds.SetTimedSound).
        UI.AttackSounds.SetTimedSound(attack, sound);
        await attack.Execute(context);
        // Playtest 28-1: any kill counts, minions included. The card no longer uses the Fatal keyword, which
        // excludes minions.
        if (alive && !target.IsAlive)
        {
            await PlayerCmd.GainEnergy(Value(2), Owner);
            if (!CombatManager.Instance.IsOverOrEnding)
                await Discover(context, _ => true);
        }
    }
}

[CustomID("CHRONOSKIMMER-CONTINGENCY_PLAN")]
public sealed class ContingencyPlan() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override bool BlockIsDelayed => true;
    protected override int BlockDisplayValue => 1;
    // Playtest 28: not generated or Discovered during combat.
    public override bool CanBeGeneratedInCombat => false;
    // Playtest 27 card list: 7 (9).
    protected override (int Basic, int Upgraded)[] DisplayValues => [(7, 9), (7, 9)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayBlock(context, play, Scale(7, 9));
        var applied = await PowerCmd.Apply<ContingencyPlanPower>(context, Owner.Creature, Value(2), Owner.Creature, this);
        applied?.SetStartingHp(ContingencyPlanPower.StartingHpOf(Owner.Creature));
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

[CustomID("CHRONOSKIMMER-MANIFESTING")]
public sealed class Manifesting() : ChronoskimmerCard(2, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        // Playtest 32: each of the first 1 (2) Scries of the turn draws 1 card. The power's amount is the number of
        // Scries that draw each turn.
        await PowerCmd.Apply<MomentaryInsightPower>(context, Owner.Creature, IsUpgraded ? 2 : 1, Owner.Creature, this);
    }
}

[CustomID("CHRONOSKIMMER-UNLEASH_PSYCHE")]
public sealed class UnleashPsyche() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(4, 6)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Scry, ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        var power = await PowerCmd.Apply<ForeseeCalamityPower>(context, Owner.Creature, Value(1), Owner.Creature, this);
        if (power is not null) power.Source = this;
    }
}

[CustomID("CHRONOSKIMMER-REVERBERATIONS")]
public sealed class Reverberations() : ChronoskimmerCard(1, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    // Playtest 23: exactly 1/3 (2/3). The value counts thirds so the power can use integer arithmetic.
    // Playtest 29-1 card list: costs 2 (1) and stays at 1/3 when upgraded.
    // Playtest 32 card list: costs 1, and gives exactly 1/3 (4/9). The value counts ninths: 3 (4).
    // Playtest 32-1 card list: the upgrade gives 55.5555...% (5/9), so the value is 3 (5).
    protected override (int Basic, int Upgraded)[] DisplayValues => [(3, 5)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Apply<AllInTheirHeadsPower>(context, Owner.Creature, DynamicVars["Value1"].IntValue);
    }
}

[CustomID("CHRONOSKIMMER-INSPIRATION")]
public sealed class Inspiration() : ChronoskimmerCard(3, CardType.Attack, CardRarity.Uncommon, TargetType.AnyEnemy)
{
    protected override int DamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(15, 20)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.Buried, ChronoskimmerKeywords.Discover];
    protected override CardKeyword[] RemoveOnUpgrade => [ChronoskimmerKeywords.Buried];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await Attack(context, play, Scale(15, 20));
        if (CombatManager.Instance.IsOverOrEnding) return;
        await Discover(context, card => !card.EnergyCost.CostsX && card.EnergyCost.Canonical >= 2, int.MaxValue, anyColor: true);
    }
}

[CustomID("CHRONOSKIMMER-NOW_AND_THEN")]
public sealed class NowAndThen() : ChronoskimmerCard(1, CardType.Skill, CardRarity.Uncommon, TargetType.Self, gainsBlock: true)
{
    protected override bool ShouldGlowGoldInternal => IsFirstPlayOfTurn;
    protected override int BlockDisplayValue => 1;
    protected override int DelayedBlockDisplayValue => 2;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(9, 12), (11, 14)];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedBlock];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (IsFirstPlayOfTurn) await Block(play, Scale(9, 12));
        else await DelayBlock(context, play, Scale(11, 14));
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

[CustomID("CHRONOSKIMMER-FEEDBACK")]
public sealed class Feedback() : ChronoskimmerCard(0, CardType.Skill, CardRarity.Uncommon, TargetType.Self)
{
    protected override bool HasEnergyCostX => true;
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Exhaust, ChronoskimmerKeywords.Scry];

    // Playtest 27 card list: shown as Pull from Tomorrow. Scry X, draw 2X, gain X/2 energy rounded down
    // (rounded up when upgraded). The upgrade no longer adds 1 to X.
    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        int energy = ResolveEnergyXValue();
        if (energy <= 0) return;
        await Scry(context, energy);
        await Draw(context, 2 * energy);
        int gained = IsUpgraded ? (energy + 1) / 2 : energy / 2;
        if (gained > 0) await PlayerCmd.GainEnergy(gained, Owner);
    }
}
