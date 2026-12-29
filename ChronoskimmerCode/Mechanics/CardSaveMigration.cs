using Chronoskimmer.ChronoskimmerCode.Cards;
using HarmonyLib;
using MegaCrit.Sts2.Core.DevConsole.ConsoleCommands;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

[HarmonyPatch(typeof(CardModel), nameof(CardModel.FromSerializable))]
internal static class CardSaveMigration
{
    private static void Prefix(SerializableCard save)
    {
        save.Id = save.Id?.Entry switch
        {
            "CHRONOSKIMMER-VIVVID_VISIONS" => ModelDb.Card<VividVisions>().Id,
            "CHRONOSKIMMER-TEMPORAL_RESEARCH" => ModelDb.Card<Chronology>().Id,
            "CHRONOSKIMMER-FOREIGN_INFLUENCE" => ModelDb.Card<GlimpseChaos>().Id,
            "CHRONOSKIMMER-IMPROVISED_WEAPON" => ModelDb.Card<TemporalWeapon>().Id,
            "CHRONOSKIMMER-FLOW_OF_TIME" => ModelDb.Card<Manifesting>().Id,
            "CHRONOSKIMMER-EPIPHANY" => ModelDb.Card<Inspiration>().Id,
            "CHRONOSKIMMER-CHEAT_DEATH" => ModelDb.Card<Epiphany>().Id,
            "CHRONOSKIMMER-MULTIPLE_TIMELINES" => ModelDb.Card<ParallelTimeline>().Id,
            "CHRONOSKIMMER-BLASPHEMOUS_DIVINITY" => ModelDb.Card<NowOrNever>().Id,
            "CHRONOSKIMMER-BORROWED_TIME" => ModelDb.Card<FutureMesProblem>().Id,
            "CHRONOSKIMMER-CONJURE_BLADE" => ModelDb.Card<PoweringMyPhaser>().Id,
            "CHRONOSKIMMER-ESTABLISHMENT" => ModelDb.Card<TimeInvestment>().Id,
            "CHRONOSKIMMER-CROSSING_TIMELINES" => ModelDb.Card<ParallelTimeline>().Id,
            "CHRONOSKIMMER-END_OF_TIMES" => ModelDb.Card<NowOrNever>().Id,
            "CHRONOSKIMMER-EXPUNGER" or "CHRONOSKIMMER-PHASER" => ModelDb.Card<NowToken>().Id,
            "CHRONOSKIMMER-TIME_TO_END_THIS" => ModelDb.Card<Feedback>().Id,
            "CHRONOSKIMMER-FUTURE_CLEAVE" => ModelDb.Card<RippleInTime>().Id,
            "CHRONOSKIMMER-FORESEE_LIFE" => ModelDb.Card<RepeatDefend>().Id,
            "CHRONOSKIMMER-FORESEE_DEATH" => ModelDb.Card<RepeatStrike>().Id,
            "CHRONOSKIMMER-PROMISED_DEATH" => ModelDb.Card<ChaptersEnd>().Id,
            "CHRONOSKIMMER-SLOW_TIME" => ModelDb.Card<SpeedLimit>().Id,
            "CHRONOSKIMMER-CHEAT_TIME" => ModelDb.Card<CarpeDiem>().Id,
            "CHRONOSKIMMER-DOPPLEGANGER" => ModelDb.Card<Doppleganger>().Id,
            "CHRONOSKIMMER-WRATH" => ModelDb.Card<Accelerate>().Id,
            "CHRONOSKIMMER-CALM" => ModelDb.Card<BetterTomorrow>().Id,
            "CHRONOSKIMMER-TRIGGER_POINTS" => ModelDb.Card<TempusFugit>().Id,
            "CHRONOSKIMMER-FORESEE_CALAMITY" => ModelDb.Card<UnleashPsyche>().Id,
            "CHRONOSKIMMER-ALL_IN_THEIR_HEADS" => ModelDb.Card<Reverberations>().Id,
            "CHRONOSKIMMER-INVESTMENT" => ModelDb.Card<TimeInvestment>().Id,
            "CHRONOSKIMMER-FAST_FORWARD" => ModelDb.Card<StuckOnReplay>().Id,
            "CHRONOSKIMMER-DEJAVU" => ModelDb.Card<DejaVuStrike>().Id,
            "CHRONOSKIMMER-IMPENDING_DOOM" => ModelDb.Card<OnATimer>().Id,
            "CHRONOSKIMMER-VIVID-VISIONS" => ModelDb.Card<VividVisions>().Id,
            "CHRONOSKIMMER-MOMENTARY_INSIGHT" => ModelDb.Card<Manifesting>().Id,
            "CHRONOSKIMMER-TIMELINE_CROSSOVER" => ModelDb.Card<ParallelTimeline>().Id,
            "CHRONOSKIMMER-END_OF_TIME" => ModelDb.Card<NowOrNever>().Id,
            // Playtest 20 named this card Fear. Playtest 21 restored Confidence.
            "CHRONOSKIMMER-FEAR" => ModelDb.Card<Confidence>().Id,
            "CHRONOSKIMMER-STUNNING_BLOW" => ModelDb.Card<DazzlingBlow>().Id,
            // Playtest 26 removed Quantum Entanglement. Saved copies load as Protect, the other multiplayer card.
            "CHRONOSKIMMER-QUANTUM_ENTANGLEMENT" => ModelDb.Card<Protect>().Id,
            // Playtest 27 replaced Stolen Future (shown as Pull from Tomorrow in playtest 26) with Superposition.
            "CHRONOSKIMMER-STOLEN_FUTURE" => ModelDb.Card<Superposition>().Id,
            _ => save.Id
        };
    }
    // Old saves used EPIPHANY for the card now called Inspiration.
    [HarmonyPatch(typeof(CardConsoleCmd), nameof(CardConsoleCmd.Process))]
    private static class ResolveEpiphanyConsoleName
    {
        private static void Prefix(ref string[] args)
        {
            if (args.Length == 0 || !args[0].Equals("CHRONOSKIMMER-EPIPHANY", StringComparison.OrdinalIgnoreCase)) return;
            args = (string[])args.Clone();
            args[0] = "CHRONOSKIMMER-EPIPHANY_SKILL";
        }
    }
}
