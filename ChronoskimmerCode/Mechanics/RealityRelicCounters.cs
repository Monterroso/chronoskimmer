using Chronoskimmer.ChronoskimmerCode.Relics;
using HarmonyLib;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models.Relics;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityRelicCounters
{
    private static readonly IReadOnlyDictionary<Type, (string Property, string Threshold)> Counters =
        new Dictionary<Type, (string, string)>
        {
            [typeof(PenNib)] = (nameof(PenNib.AttacksPlayed), ""),
            [typeof(Nunchaku)] = (nameof(Nunchaku.AttacksPlayed), "Cards"),
            [typeof(HappyFlower)] = (nameof(HappyFlower.TurnsSeen), "Turns"),
            [typeof(Shuriken)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(Kunai)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(OrnamentalFan)] = ("AttacksPlayedThisTurn", "Cards"),
            [typeof(LetterOpener)] = ("SkillsPlayedThisTurn", "Cards")
        };

    internal static bool TryGet(RelicModel relic, PlayerChoiceContext context, out Func<int, Task>? change, out int maximum)
    {
        change = null;
        maximum = 0;
        if (!relic.ShowCounter) return false;
        if (relic is DrawPileRelic edge)
        {
            change = delta => { edge.ChangeCharges(delta); return Task.CompletedTask; };
            maximum = edge.MaximumCharges;
            return true;
        }
        if (!Counters.TryGetValue(relic.GetType(), out var spec)) return false;
        var property = AccessTools.Property(relic.GetType(), spec.Property);
        if (property?.GetSetMethod(nonPublic: true) is not { } setter || property.PropertyType != typeof(int)) return false;
        int period = spec.Threshold.Length == 0 ? 10 : relic.DynamicVars[spec.Threshold].IntValue;
        // Pen Nib's reward is tied to the next attack, which must still be
        // supplied by a genuine card play. Other counters can resolve now.
        maximum = relic is PenNib ? period - 1 : period;
        change = async delta =>
        {
            int value = Math.Max(0, (int)property.GetValue(relic)! + delta);
            if (delta <= 0 || relic is PenNib || value % period != 0)
            {
                setter.Invoke(relic, [value]);
                return;
            }

            setter.Invoke(relic, [relic is HappyFlower ? 0 : value]);
            relic.Flash();
            var owner = relic.Owner.Creature;
            switch (relic)
            {
                case Kunai:
                    await PowerCmd.Apply<DexterityPower>(context, owner, relic.DynamicVars.Dexterity.BaseValue, owner, null);
                    break;
                case Shuriken:
                    await PowerCmd.Apply<StrengthPower>(context, owner, relic.DynamicVars.Strength.BaseValue, owner, null);
                    break;
                case OrnamentalFan:
                    await CreatureCmd.GainBlock(owner, relic.DynamicVars.Block, null);
                    break;
                case LetterOpener when owner.CombatState is { } combat:
                    await CreatureCmd.Damage(context, combat.HittableEnemies, relic.DynamicVars.Damage, owner);
                    break;
                case HappyFlower or Nunchaku:
                    await PlayerCmd.GainEnergy(relic.DynamicVars.Energy.BaseValue, relic.Owner);
                    break;
            }
        };
        return true;
    }
}
