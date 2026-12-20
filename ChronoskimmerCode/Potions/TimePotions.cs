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
    public override TargetType TargetType => TargetType.AnyPlayer;
    protected override IEnumerable<DynamicVar> CanonicalVars => [new IntVar("Damage", 12), new IntVar("Block", 9)];

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        await DelayedBlock.Enqueue(context, target, DynamicVars["Block"].IntValue, source: null);
        await DelayedDamagePower.EnqueueAreaPotion(context, this, DynamicVars["Damage"].IntValue);
    }
}

[CustomID("CHRONOSKIMMER-BOTTLED_IDEAS")]
public sealed class BottledIdeas : ChronoskimmerPotion
{
    public override PotionRarity Rarity => PotionRarity.Uncommon;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyPlayer;

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        if (target.Player is not { } player) return;
        for (int i = 0; i < 2; i++)
            await DiscoverySelection.Run(context, player, _ => true, int.MaxValue);
    }
}

[CustomID("CHRONOSKIMMER-LIQUID_LUCK")]
public sealed class LiquidLuck : ChronoskimmerPotion
{
    public override string? CustomPackedImagePath => "res://Chronoskimmer/images/potions/vision_extract.png";
    public override string? CustomPackedOutlinePath => "res://Chronoskimmer/images/potions/outline/vision_extract.png";
    public override PotionRarity Rarity => PotionRarity.Rare;
    public override PotionUsage Usage => PotionUsage.CombatOnly;
    public override TargetType TargetType => TargetType.AnyPlayer;

    protected override async Task OnUse(PlayerChoiceContext context, Creature? target)
    {
        AssertValidForTargetedPotion(target);
        if (target.Player is not { } player) return;
        var discarded = (await OrderedScry.Execute(context, player, 7))
            .Where(card => card.Pile?.Type == PileType.Discard && !card.Keywords.Contains(CardKeyword.Unplayable)).ToArray();
        if (discarded.Length > 0)
            await CardCmd.AutoPlay(context, player.RunState.Rng.CombatCardSelection.NextItem(discarded)!, null);
    }
}
