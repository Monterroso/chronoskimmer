using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.UI;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Models.Powers;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-TEMPORAL_RESEARCH")]
public sealed class TemporalResearch() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
    gainsBlock: true)
{
    protected override CardKeyword[] AddOnUpgrade => [CardKeyword.Retain];

    private int _damage = 5;
    private int _block = 5;
    private int _weak = 1;
    private int _vulnerable = 1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { } target) return;
        var wasAlive = target.IsAlive;
        await Attack(context, play, _damage);
        await Block(play, _block);
        if (target.IsAlive)
        {
            await Apply<WeakPower>(context, target, _weak);
            await Apply<VulnerablePower>(context, target, _vulnerable);
        }

        if (!wasAlive || target.IsAlive) return;
        switch (await CombatChoice.Select(context, Owner, "Temporal Research", ["+5 damage", "+5 block", "+1 Weak", "+1 Vulnerable"]))
        {
            case 0: _damage += 5; break;
            case 1: _block += 5; break;
            case 2: _weak++; break;
            case 3: _vulnerable++; break;
        }
    }

    protected override void AddExtraArgsToDescription(LocString description)
    {
        base.AddExtraArgsToDescription(description);
        description.Add("ResearchDamage", _damage);
        description.Add("ResearchBlock", _block);
        description.Add("ResearchWeak", _weak);
        description.Add("ResearchVulnerable", _vulnerable);
    }
}
