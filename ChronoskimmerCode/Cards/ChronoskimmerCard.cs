using MegaCrit.Sts2.Core.Combat;
using BaseLib.Abstracts;
using BaseLib.Commands;
using BaseLib.Extensions;
using BaseLib.Utils;
using MegaCrit.Sts2.Core.Commands.Builders;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[Pool(typeof(ChronoskimmerCardPool))]
public abstract class ChronoskimmerCard(int cost, CardType type, CardRarity rarity, TargetType target,
    bool gainsBlock = false) : CustomCardModel(cost, type, rarity, target, showInCardLibrary: rarity != CardRarity.Token)
{
    private string GetPortrait(string directory)
    {
        string folder = $"{MainFile.ResPath}/images/card_portraits/{directory}";
        string path = $"{folder}{Id.Entry.RemovePrefix().ToLowerInvariant()}.png";
        return Godot.ResourceLoader.Exists(path) ? path : $"{folder}card.png";
    }

    public override string CustomPortraitPath => GetPortrait("big/");
    public override string PortraitPath => GetPortrait("");
    public override string BetaPortraitPath => PortraitPath;
    public override bool GainsBlock => gainsBlock;

    protected bool IsFirstPlayOfTurn => CombatState is { } combat &&
        !CombatManager.Instance.History.CardPlaysFinished.Any(entry => entry.Actor == Owner.Creature && entry.HappenedThisTurn(combat));

    protected int Scale(int basic, int upgraded) => IsUpgraded ? upgraded : basic;
    protected int Value(int index) => DynamicVars[DisplayVariableName(index)].IntValue;
    protected override HashSet<CardTag> CanonicalTags => GetType().Name.EndsWith("Strike", StringComparison.Ordinal)
        ? [CardTag.Strike] : [];
    protected virtual (int Basic, int Upgraded)[] DisplayValues => [];
    protected virtual int DamageDisplayValue => 0;
    protected virtual int DelayedDamageDisplayValue => 0;
    protected virtual int BlockDisplayValue => 0;
    protected virtual int DelayedBlockDisplayValue => 0;
    // The Block value of cards that only gain Delayed block.
    protected virtual bool BlockIsDelayed => false;
    protected override IEnumerable<DynamicVar> CanonicalVars
        => DisplayValues.Select((value, index) => CreateDisplayValue(index + 1, value.Basic));

    private DynamicVar CreateDisplayValue(int number, int value)
    {
        string name = DisplayVariableName(number);
        if (number == DamageDisplayValue) return new DamageVar(name, value, ValueProp.Move);
        if (number == DelayedDamageDisplayValue)
            return new DelayedDamageVar(name, value, Type == CardType.Attack ? ValueProp.Move : ValueProp.Unpowered);
        if (number == DelayedBlockDisplayValue || number == BlockDisplayValue && BlockIsDelayed)
            return new DelayedBlockVar(name, value, ValueProp.Move);
        if (number == BlockDisplayValue)
            return new BlockVar(name, value, ValueProp.Move);
        return new IntVar(name, value);
    }

    private string DisplayVariableName(int number)
    {
        if (number == BlockDisplayValue) return "Block";
        if (number == DelayedBlockDisplayValue) return "DelayedBlock";
        return $"Value{number}";
    }

    protected virtual int[] RealityValueIndices => [];
    internal bool IsRealityValue(string variable) => RealityValueIndices.Any(index => DisplayVariableName(index) == variable);

    protected virtual int CostUpgrade => 0;
    protected virtual CardKeyword[] AddOnUpgrade => [];
    protected virtual CardKeyword[] RemoveOnUpgrade => [];

    protected override void OnUpgrade()
    {
        var values = DisplayValues;
        for (int i = 0; i < values.Length; i++)
        {
            int difference = values[i].Upgraded - values[i].Basic;
            if (difference != 0) DynamicVars[DisplayVariableName(i + 1)].UpgradeValueBy(difference);
        }
        if (CostUpgrade != 0) EnergyCost.UpgradeBy(CostUpgrade);
        foreach (var keyword in RemoveOnUpgrade) RemoveKeyword(keyword);
        foreach (var keyword in AddOnUpgrade) AddKeyword(keyword);
    }

    protected Task Attack(PlayerChoiceContext context, CardPlay play, int amount, int hits = 1)
        => play.Target is { } target
            ? DamageCmd.Attack(amount).FromCardCompatibility(this, play).Targeting(target).WithHitCount(hits).Execute(context)
            : Task.CompletedTask;

    protected Task AttackAll(PlayerChoiceContext context, CardPlay play, int amount)
        => CombatState is { } combat
            ? DamageCmd.Attack(amount).FromCardCompatibility(this, play).TargetingAllOpponents(combat).Execute(context)
            : Task.CompletedTask;

    protected Task Block(CardPlay play, int amount)
        => CreatureCmd.GainBlock(Owner.Creature, amount, ValueProp.Move, play);

    protected Task Draw(PlayerChoiceContext context, int amount) => CardPileCmd.Draw(context, amount, Owner);
    protected Task Scry(PlayerChoiceContext context, int amount) => OrderedScry.Execute(context, Owner, amount);

    // Draws from the bottom of the Draw Pile: each bottom card is moved to the top, then drawn normally.
    protected async Task DrawFromBottom(PlayerChoiceContext context, int amount)
    {
        var draw = PileType.Draw.GetPile(Owner);
        for (int i = 0; i < amount && draw.Cards.Count > 0; i++)
        {
            var bottom = draw.Cards[^1];
            if (draw.Cards.Count > 1)
            {
                draw.RemoveInternal(bottom, silent: true);
                draw.AddInternal(bottom, 0, silent: true);
                draw.InvokeContentsChanged();
            }
            await CardPileCmd.Draw(context, 1, Owner);
        }
    }

    protected Task Apply<T>(PlayerChoiceContext context, Creature target, int amount) where T : PowerModel
        => PowerCmd.Apply<T>(context, target, amount, Owner.Creature, this);

    protected async Task DelayBlock(PlayerChoiceContext context, CardPlay play, int amount)
    {
        if (CombatState is not { } combat) return;
        var creature = Owner.Creature;
        int adjusted = DelayedBlock.Calculate(combat, creature, amount, ValueProp.Move, this, play, out var modifiers);
        // Playtest 26: tell the block modifiers they were used, as gaining block does. Pael's Legion doubles the
        // Delayed block and then goes on cooldown, instead of doubling it again on every card.
        await Hook.AfterModifyingBlockAmount(combat, adjusted, this, play, modifiers);
        await DelayedBlock.Enqueue(context, creature, adjusted, this);
    }

    protected DrawPileRelic? TimeRelic => Owner.Relics.OfType<DrawPileRelic>().FirstOrDefault();

    protected async Task FlushDelayed(PlayerChoiceContext context, bool consume = true, bool ownerOnly = false,
        bool includeBlock = true)
    {
        if (CombatState is not { } combat) return;
        var creatures = combat.GetOpponentsOf(Owner.Creature).Concat(combat.GetTeammatesOf(Owner.Creature))
            .Append(Owner.Creature).Distinct().ToArray();
        await DelayedDamagePower.ResolveCombat(context, combat, creatures, consume, ownerOnly ? Owner : null);
        foreach (var creature in creatures.Where(creature => creature.IsAlive))
        {
            if ((!ownerOnly || creature == Owner.Creature) && creature.GetPower<ChronoskimmerBorrowedTimePower>() is { } borrowed)
                await borrowed.Resolve(consume);
        }
        if (consume) DelayedDamagePower.ClearArea(combat, ownerOnly ? Owner : null);
        if (!includeBlock) return;
        foreach (var creature in creatures.Where(creature => creature.IsAlive))
            if ((!ownerOnly || creature == Owner.Creature) && creature.GetPower<BlockNextTurnPower>() is { } power)
                await DelayedBlock.Resolve(context, power, consume);
    }

    protected Task Delay(PlayerChoiceContext context, CardPlay play, Creature target, int amount, int hits = 1)
        => DelayedDamagePower.Enqueue(context, target, this, amount, hits, play);

    protected async Task DelayAll(PlayerChoiceContext context, CardPlay play, int amount, int hits = 1)
    {
        await DelayedDamagePower.EnqueueArea(context, this, amount, hits, play);
    }

    protected Task<IReadOnlyList<CardModel>> Select(PlayerChoiceContext context, PileType pile,
        int minimum = 1, int maximum = 1)
        => CombatCardSelection.Choose(context, this, pile, minimum, maximum);

    protected Task Discover(PlayerChoiceContext context, Func<CardModel, bool> filter, int discount = 0, bool anyColor = false)
        => DiscoverySelection.Run(context, Owner, filter, discount, anyColor: anyColor, source: this);

}
