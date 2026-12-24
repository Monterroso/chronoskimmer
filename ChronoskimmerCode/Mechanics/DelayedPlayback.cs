using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Animation;
using MegaCrit.Sts2.Core.Bindings.MegaSpine;
using MegaCrit.Sts2.Core.Commands;

namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal static class DelayedPlayback
{
    private static readonly AsyncLocal<float> Rate = new();
    internal static float Speed => Math.Max(1, Rate.Value);

    internal static float SpeedFor(int index) => Math.Min(5f, 1f + Math.Max(0, index - 3) * 0.05f);

    // A repeated instance of Delayed damage speeds up the rest of its sequence.
    internal static void Accelerate() => Rate.Value = Math.Min(5f, Speed + 0.05f);

    internal static async Task Run(int index, Func<Task> action)
    {
        float previous = Rate.Value;
        Rate.Value = SpeedFor(index);
        try { await action(); }
        finally { Rate.Value = previous; }
    }

    [HarmonyPatch(typeof(CreatureAnimator), nameof(CreatureAnimator.SetTrigger))]
    private static class ScaleHitAnimation
    {
        private static void Postfix(string trigger, MegaSprite ____spineController)
        {
            if (trigger != CreatureAnimator.hitTrigger || Speed <= 1) return;
            using var hit = ____spineController.GetAnimationState().GetCurrent(0);
            hit?.SetTimeScale(Speed);
        }
    }

    [HarmonyPatch(typeof(Cmd), nameof(Cmd.CustomScaledWait))]
    private static class ScaleDamagePresentationWait
    {
        private static void Prefix(ref float fastSeconds, ref float standardSeconds)
        {
            fastSeconds /= Speed;
            standardSeconds /= Speed;
        }
    }
}
