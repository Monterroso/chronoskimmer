namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal readonly record struct DelayedForecast(int Total, int Blocked, int Capped)
{
    public int HpLoss => Total - Blocked - Capped;

    internal static DelayedForecast Calculate(int block, int cap, IEnumerable<(int PerHit, int Hits)> attacks, int slippery = 0)
    {
        int total = 0, blocked = 0, capped = 0;
        foreach (var attack in attacks)
            for (int hit = 0; hit < attack.Hits; hit++)
            {
                int unblocked = ApplyBlock(ref block, attack.PerHit);
                total += attack.PerHit;
                blocked += attack.PerHit - unblocked;
                if (unblocked > 0 && slippery > 0)
                {
                    capped += Math.Max(0, unblocked - 1);
                    slippery--;
                }
                else if (cap > 0) capped += Math.Max(0, unblocked - cap);
            }
        return new(total, blocked, capped);
    }

    internal static int ReplayDamage(int damage, int percent, bool immediate)
    {
        int scaled = (int)(damage * (long)percent / 100);
        return immediate ? Math.Min(scaled, damage - 1) : scaled;
    }

    internal static int ApplyBlock(ref int block, int damage)
    {
        int absorbed = Math.Min(block, damage);
        block -= absorbed;
        return damage - absorbed;
    }
}
