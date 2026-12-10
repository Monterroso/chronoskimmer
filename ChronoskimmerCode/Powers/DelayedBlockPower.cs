using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Powers;

[CustomID("CHRONOSKIMMER-DELAYED_BLOCK_POWER")]
public sealed class DelayedBlockPower : ChronoskimmerBuff
{
    internal static async Task Enqueue(PlayerChoiceContext context, Creature target, int amount, CardModel? source)
    {
        if (amount <= 0 || !target.IsAlive) return;
        if (target.GetPower<ChronoskimmerBorrowedTimePower>() is { } borrowed)
            await borrowed.Settle(context, amount);
        else if (target.GetPowerAmount<InstantGratificationPower>() > 0)
            await CreatureCmd.GainBlock(target, amount, ValueProp.Unpowered, null);
        else
            await PowerCmd.Apply<DelayedBlockPower>(context, target, amount, target, source);
    }

    public override Task AfterBlockCleared(Creature creature) => creature == Owner
        ? Resolve(new ThrowingPlayerChoiceContext(), consume: true)
        : Task.CompletedTask;

    internal async Task Resolve(PlayerChoiceContext context, bool consume)
    {
        var creature = Owner;
        int amount = Amount;
        int repeat = creature.GetPowerAmount<TimeLoopPower>();
        if (consume) await PowerCmd.Remove(this);
        if (creature.GetPower<ChronoskimmerBorrowedTimePower>() is { } borrowed)
            await borrowed.Settle(context, amount);
        else
            await CreatureCmd.GainBlock(creature, amount, ValueProp.Unpowered, null);
        if (consume) await Enqueue(context, creature, amount * repeat / 100, source: null);
    }
}
