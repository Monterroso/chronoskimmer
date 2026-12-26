using Godot;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace Chronoskimmer.ChronoskimmerCode.UI;

// The fixed multiplayer hit schedule for one Delayed strike. Every client waits the same
// time before each hit, whatever its orb settings and whether it draws the orbs at all.
// The orbs adjust their flight so that each hit lands on this schedule.
internal sealed class StrikePace
{
    // Seconds before the first hit: windup and flight of a normal strike, the area lift
    // plus its branch flight, and the flight of an Instant Gratification strike.
    internal const float SingleLead = 0.4f;
    internal const float AreaLead = 0.6f;
    internal const float DirectLead = 0.3f;
    // Seconds between consecutive hits of one multi-hit strike.
    private const float HitGap = 0.08f;
    // Shortest flight an orb is given when its windup already used up the lead.
    internal const float MinFlight = 0.08f;

    private readonly ulong _start = Time.GetTicksMsec();
    private readonly float _lead;
    private readonly float _speed;
    private int _next;

    private StrikePace(float lead, float speed)
    {
        _lead = lead;
        _speed = Math.Max(1, speed);
    }

    internal static StrikePace? ForMultiplayer(float lead)
        => RunManager.Instance.NetService.Type.IsMultiplayer() ? new StrikePace(lead, Mechanics.DelayedPlayback.Speed) : null;

    // Seconds after the strike began at which this hit lands.
    internal float LandTime(int hit) => (_lead + hit * HitGap) / _speed;

    internal float Elapsed => (Time.GetTicksMsec() - _start) / 1000f;

    // Waits until the next hit is due.
    internal async Task Next()
    {
        float wait = LandTime(_next++) - Elapsed;
        if (wait <= 0 || Engine.GetMainLoop() is not SceneTree tree) return;
        var timer = tree.CreateTimer(wait);
        await tree.ToSignal(timer, SceneTreeTimer.SignalName.Timeout);
    }
}
