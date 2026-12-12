using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Commands.Builders;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Afflictions;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.MonsterMoves.Intents;
using MegaCrit.Sts2.Core.MonsterMoves.MonsterMoveStateMachine;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class RealityMonsterEdits
{
    private sealed class HitAdjustment
    {
        internal int Delta;
        internal int OriginalRepeats;
    }

    private static readonly ConditionalWeakTable<ThievingHopper, object> EditedEscapes = new();
    private static readonly ConditionalWeakTable<MultiAttackIntent, HitAdjustment> HitAdjustments = new();
    private static readonly AccessTools.FieldRef<AttackCommand, int> HitCount =
        AccessTools.FieldRefAccess<AttackCommand, int>("_hitCount");

    internal static void ChangeRepeats(MultiAttackIntent intent, int delta)
    {
        var adjustment = HitAdjustments.GetValue(intent, value => new HitAdjustment { OriginalRepeats = value.Repeats });
        int updated = Math.Max(1, adjustment.OriginalRepeats + adjustment.Delta + delta);
        adjustment.Delta = updated - adjustment.OriginalRepeats;
    }

    internal static async Task ChangeEscape(PlayerChoiceContext context, EscapeArtistPower power, int delta, CardModel source)
    {
        if (power.Owner.Monster is not ThievingHopper hopper || power.Amount + delta < 1) return;
        await PowerCmd.ModifyAmount(context, power, delta, source.Owner.Creature, source);
        if (power.Amount > 1) power.StopPulsing();
        EditedEscapes.GetOrCreateValue(hopper);
        ReconcileEscape(hopper);
    }

    private static void ReconcileEscape(ThievingHopper hopper)
    {
        if (hopper.MoveStateMachine is not { } machine || hopper.Creature.GetPower<EscapeArtistPower>() is not { } power) return;
        string? move = (power.Amount, hopper.NextMove.Id) switch
        {
            (> 1, "ESCAPE_MOVE") => "NAB_MOVE",
            (1, not "ESCAPE_MOVE") => "ESCAPE_MOVE",
            _ => null
        };
        if (move is not null && machine.States.TryGetValue(move, out var state) && state is MoveState next)
            hopper.SetMoveImmediate(next, forceTransition: true);
    }

    [HarmonyPatch(typeof(MonsterModel), nameof(MonsterModel.RollMove))]
    private static class HonorEscapeTimer
    {
        private static void Postfix(MonsterModel __instance)
        {
            if (__instance is ThievingHopper hopper && EditedEscapes.TryGetValue(hopper, out _)) ReconcileEscape(hopper);
        }
    }

    [HarmonyPatch(typeof(MultiAttackIntent), "get_Repeats")]
    private static class ShowEditedRepeats
    {
        private static void Postfix(MultiAttackIntent __instance, ref int __result)
        {
            if (HitAdjustments.TryGetValue(__instance, out var edit))
            {
                edit.OriginalRepeats = __result;
                __result = Math.Max(1, __result + edit.Delta);
            }
        }
    }

    [HarmonyPatch(typeof(AttackCommand), nameof(AttackCommand.Execute))]
    private static class UseEditedRepeats
    {
        private static void Prefix(AttackCommand __instance)
        {
            var monster = __instance.Attacker?.Monster;
            if (monster?.IsPerformingMove != true) return;
            foreach (var intent in monster.NextMove.Intents.OfType<MultiAttackIntent>())
            {
                if (!HitAdjustments.TryGetValue(intent, out var edit) || HitCount(__instance) != edit.OriginalRepeats) continue;
                __instance.WithHitCount(intent.Repeats);
                return;
            }
        }
    }

    [HarmonyPatch(typeof(VitalSparkPower), nameof(VitalSparkPower.AfterPowerAmountChanged))]
    private static class RestoreVitalSpark
    {
        private static void Postfix(VitalSparkPower __instance, PowerModel power, decimal amount, ref Task __result)
        {
            if (power == __instance && amount > 0 && __instance.Amount > 0)
                __result = AfflictExistingSkills(__result, __instance);
        }

        private static async Task AfflictExistingSkills(Task original, PowerModel power)
        {
            await original;
            if (power.Owner.CombatState is not { } combat) return;
            foreach (var player in combat.Players)
            {
                if (player.PlayerCombatState is not { } state) continue;
                foreach (var card in state.AllCards.Where(card => card.Type == CardType.Skill && card.Affliction is null).ToArray())
                    await CardCmd.Afflict<Tainted>(card, power.Amount);
            }
        }
    }

    internal static Rect2? IntentNumberBounds(Control? control, bool repeats)
    {
        if (control is not RichTextLabel { } label || !GodotObject.IsInstanceValid(label) || !label.IsVisibleInTree()) return null;
        var text = label.GetParsedText().Trim();
        int split = text.IndexOfAny(['×', 'x', 'X', '*']);
        if (split <= 0) return repeats ? null : label.GetGlobalRect();

        var font = label.GetThemeFont("normal_font");
        int fontSize = label.GetThemeFontSize("normal_font_size");
        float Width(string value) => font.GetStringSize(value, fontSize: fontSize).X;
        var size = label.Size;
        float fullWidth = Width(text);
        float start = label.HorizontalAlignment switch
        {
            HorizontalAlignment.Center => (size.X - fullWidth) / 2,
            HorizontalAlignment.Right => size.X - fullWidth,
            _ => 0
        };
        float left = start + (repeats ? Width(text[..(split + 1)]) : 0);
        float width = repeats ? Width(text[(split + 1)..]) : Width(text[..split]);
        float height = Math.Min(size.Y, font.GetHeight(fontSize));
        var bounds = new Rect2(left, (size.Y - height) / 2, width, height);
        return label.GetGlobalTransformWithCanvas() * bounds;
    }
}
