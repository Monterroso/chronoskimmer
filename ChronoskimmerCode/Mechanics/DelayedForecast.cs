namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal readonly record struct DelayedForecast(int Total, int Blocked, int Capped)
{
    public int HpLoss => Total - Blocked - Capped;

    internal static DelayedForecast Calculate(int block, int cap, IEnumerable<(int PerHit, int Hits)> attacks)
    {
        int total = 0, blocked = 0, capped = 0;
        foreach (var attack in attacks)
            for (int hit = 0; hit < attack.Hits; hit++)
            {
                int absorbed = Math.Min(block, attack.PerHit);
                block -= absorbed;
                total += attack.PerHit;
                blocked += absorbed;
                if (cap > 0) capped += Math.Max(0, attack.PerHit - absorbed - cap);
            }
        return new(total, blocked, capped);
    }
}
