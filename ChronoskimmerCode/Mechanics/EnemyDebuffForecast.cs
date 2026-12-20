using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal readonly record struct EnemyDebuffForecast(bool Weak, bool Shrink, int StrengthLoss, int TenderRecovery)
{
    public static EnemyDebuffForecast For(Creature player)
    {
        if (player.CombatState is not { CurrentSide: CombatSide.Player } combat || !player.IsPlayer)
            return default;
        int tenderRecovery = player.GetPower<TenderPower>()?.DisplayAmount ?? 0;
        if (player.GetPowerAmount<ArtifactPower>() > 0) return new(false, false, 0, tenderRecovery);

        bool weak = false, shrink = false;
        int strengthLoss = 0;
        // DebuffIntent exposes the icon, not the actual power or recipients. These moves in
        // v0.114.0 apply the listed effects to all their player targets without random selection.
        foreach (var enemy in combat.HittableEnemies)
        {
            switch (enemy.Monster, enemy.Monster?.NextMove.Id)
            {
                case (ShrinkerBeetle, "SHRINKER_MOVE"):
                    shrink = true;
                    break;
                case (TheLost, "DEBILITATING_SMOG"):
                    strengthLoss += 2;
                    break;
                case (GremlinMerc, "DOUBLE_SMASH_MOVE"):
                case (SlimedBerserker, "LEECHING_HUG_MOVE"):
                case (Axebot, "HAMMER_UPPERCUT_MOVE"):
                case (HauntedShip, "HAUNT_MOVE"):
                case (KinPriest, "ORB_OF_WEAKNESS_MOVE"):
                case (DecimillipedeSegment, "CONSTRICT_MOVE"):
                case (SoulNexus, "DRAIN_LIFE_MOVE"):
                case (WaterfallGiant, "STOMP_MOVE"):
                case (SludgeSpinner, "OIL_SPRAY_MOVE"):
                case (Crusher, "BUG_STING_MOVE"):
                case (Queen, "YOU_ARE_MINE_MOVE" or "DREAD_INITIAL_MOVE"):
                case (BowlbugSilk, "TOXIC_SPIT_MOVE"):
                    weak = true;
                    break;
            }
        }
        return new(weak && player.GetPower<WeakPower>() is null,
            shrink && player.GetPower<ShrinkPower>() is null, strengthLoss, tenderRecovery);
    }

    public decimal WeakMultiplier(Creature dealer, CardModel source)
    {
        if (!Weak) return 1m;
        decimal factor = ModelDb.Power<WeakPower>().DynamicVars["DamageDecrease"].BaseValue;
        return dealer.GetPower<DebilitatePower>() is { } debilitate
            ? debilitate.ModifyWeakMultiplier(dealer, factor, ValueProp.Move, dealer, source)
            : factor;
    }

    public decimal ShrinkMultiplier => Shrink
        ? (100m - ModelDb.Power<ShrinkPower>().DynamicVars["DamageDecrease"].BaseValue) / 100m
        : 1m;
}
