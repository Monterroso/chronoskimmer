using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Extensions;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

[CustomID("CHRONOSKIMMER-DELAYED_POTION")]
public sealed class DelayedPotion : ChronoskimmerPotion
{
    public override PotionRarity Rarity => PotionRarity.Common;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyEnemy;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new IntVar("Damage", 15), new IntVar("Block", 9)];

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        if (target is null) return;
        await DelayedDamagePower.EnqueuePotion(context, target, this, DynamicVars["Damage"].IntValue);
        await DelayedBlockPower.Enqueue(context, Owner.Creature, DynamicVars["Block"].IntValue, source: null);
    }
}

[CustomID("CHRONOSKIMMER-BOTTLED_IDEAS")]
public sealed class BottledIdeas : ChronoskimmerPotion
{
    public override PotionRarity Rarity => PotionRarity.Uncommon;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.Self;

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        for (int i = 0; i < 2; i++)
            await DiscoverySelection.Run(context, Owner, _ => true, int.MaxValue);
    }
}

[CustomID("CHRONOSKIMMER-LIQUID_LUCK")]
public sealed class LiquidLuck : ChronoskimmerPotion
{
    public override PotionRarity Rarity => PotionRarity.Rare;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.Self;

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        var discarded = (await OrderedScry.Execute(context, Owner, 7))
            .Where(card => card.Pile?.Type == PileType.Discard && !card.Keywords.Contains(CardKeyword.Unplayable)).ToArray();
        if (discarded.Length > 0)
            await CardCmd.AutoPlay(context, Owner.RunState.Rng.CombatCardSelection.NextItem(discarded)!, null);
    }
}
