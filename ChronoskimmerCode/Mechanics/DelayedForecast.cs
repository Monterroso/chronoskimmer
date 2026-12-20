namespace Chronoskimmer.ChronoskimmerCode.Mechanics;

internal readonly record struct DelayedForecast(int Total, int Blocked, int Capped)
{
    public int HpLoss => Total - Blocked - Capped;

    internal static DelayedForecast Calculate(int block, int cap, IEnumerable<(int PerHit, int Hits)> attacks, int slippery = 0, int? hardenedShell = null)
    {
        int total = 0, blocked = 0, capped = 0;
        foreach (var attack in attacks)
            for (int hit = 0; hit < attack.Hits; hit++)
            {
                int unblocked = ApplyBlock(ref block, attack.PerHit);
                total += attack.PerHit;
                blocked += attack.PerHit - unblocked;
                capped += unblocked - LimitHpLoss(unblocked, cap, ref slippery, ref hardenedShell);
            }
        return new(total, blocked, capped);
    }

    internal static int LimitHpLoss(int damage, int perHitCap, ref int slippery, ref int? shell)
    {
        if (perHitCap > 0) damage = Math.Min(damage, perHitCap);
        if (shell is int remaining) damage = Math.Min(damage, remaining);
        if (damage > 0 && slippery > 0)
        {
            damage = 1;
            slippery--;
        }
        if (shell.HasValue) shell -= damage;
        return damage;
    }

    internal static int ReplayDamage(int damage, int percent, bool immediate)
    {
        percent = Math.Clamp(percent, 0, 99);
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
