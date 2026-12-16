using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Models.Powers;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[CustomID("CHRONOSKIMMER-TEMPORITE")]
public sealed class AmalgamChunk : ChronoskimmerRelic
{
    protected override string ArtName => "temporite";
    private bool _used;
    public override RelicRarity Rarity => RelicRarity.Uncommon;

    public override Task AfterCombatEnd(CombatRoom room) => BeforeCombatStart();

    public override Task BeforeCombatStart()
    {
        _used = false;
        Status = RelicStatus.Normal;
        return Task.CompletedTask;
    }

    public override async Task BeforeDamageReceived(PlayerChoiceContext context, Creature target, decimal amount,
        ValueProp props, Creature? dealer, CardModel? source)
    {
        if (_used || target != Owner.Creature || amount <= target.Block || target.GetPower<BlockNextTurnPower>() is not { } power)
            return;
        _used = true;
        Flash();
        Status = RelicStatus.Disabled;
        int block = power.Amount;
        await PowerCmd.Remove(power);
        int before = target.Block;
        await CreatureCmd.GainBlock(target, block, ValueProp.Unpowered, null);
        if (target.Block > before)
            await PowerCmd.Apply<TemporiteGuard>(context, target, target.Block - before, target, source, silent: true);
    }
}

[CustomID("CHRONOSKIMMER-TEMPORITE_GUARD")]
public sealed class TemporiteGuard : ChronoskimmerBuff
{
    protected override bool IsVisibleInternal => false;

    public override async Task AfterDamageReceived(PlayerChoiceContext context, Creature target, DamageResult result,
        ValueProp props, Creature? dealer, CardModel? cardSource)
    {
        if (target != Owner || result.BlockedDamage <= 0) return;
        await PowerCmd.ModifyAmount(context, this, -Math.Min(Amount, result.BlockedDamage), Owner, null, silent: true);
    }

    public override async Task AfterSideTurnEnd(PlayerChoiceContext context, CombatSide side, IEnumerable<Creature> participants)
    {
        int remaining = Math.Min(Amount, Owner.Block);
        if (remaining > 0) await CreatureCmd.LoseBlock(context, Owner, remaining, Owner);
        await PowerCmd.Remove(this);
    }
}
