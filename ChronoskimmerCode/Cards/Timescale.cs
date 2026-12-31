using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-TIMESCALE")]
public sealed class Timescale() : ChronoskimmerCard(2, CardType.Power, CardRarity.Uncommon, TargetType.Self)
{
    private int _distributedTurns;

    // Playtest 29-1 card list: the upgrade adds Retain instead of lowering the cost.
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];
    protected override IEnumerable<DynamicVar> CanonicalVars => [new IntVar("Strength", 0), new IntVar("Dexterity", 0)];

    public override Task AfterPlayerTurnStartEarly(PlayerChoiceContext context, Player player)
    {
        if (player == Owner) Distribute();
        return Task.CompletedTask;
    }

    private void Distribute()
    {
        int turn = Owner.PlayerCombatState?.TurnNumber ?? 0;
        while (_distributedTurns < turn)
        {
            string stat = Owner.RunState.Rng.CombatCardGeneration.NextInt(2) == 0 ? "Strength" : "Dexterity";
            DynamicVars[stat].BaseValue++;
            _distributedTurns++;
        }
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        Distribute();
        int strength = DynamicVars["Strength"].IntValue;
        int dexterity = DynamicVars["Dexterity"].IntValue;
        if (strength > 0) await PowerCmd.Apply<StrengthPower>(context, Owner.Creature, strength, Owner.Creature, this);
        if (dexterity > 0) await PowerCmd.Apply<DexterityPower>(context, Owner.Creature, dexterity, Owner.Creature, this);
    }
    // Combat generation creates offers before assigning them to a pile. The
    // card's CombatState property is still null while those offers are built.
    [HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCard), [typeof(CardModel), typeof(Player)])]
    private static class InitializeGeneratedOffer
    {
        private static void Postfix(CardModel __result)
        {
            if (__result is Timescale card) card.Distribute();
        }
    }

}
