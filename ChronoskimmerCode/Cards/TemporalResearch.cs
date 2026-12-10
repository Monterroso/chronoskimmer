using BaseLib.Utils;
using Chronoskimmer.ChronoskimmerCode.Powers;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-TEMPORAL_RESEARCH")]
public sealed class TemporalResearch() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
    gainsBlock: true)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords
        => [CardKeyword.Exhaust, ChronoskimmerKeywords.DelayedDamage, ChronoskimmerKeywords.DelayedBlock];

    private int _value = 5;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { IsHittable: true } target) return;
        int value = _value;
        bool countsForFatal = CanTriggerFatal(target);
        var attack = DamageCmd.Attack(value).FromCardCompatibility(this, play).Targeting(target);
        await attack.Execute(context);
        if (countsForFatal && attack.Results.SelectMany(hits => hits).Any(hit => hit.WasTargetKilled))
            Improve();
        await Delay(context, play, target, value);
        await Block(play, value);
        await Apply<DelayedBlockPower>(context, Owner.Creature, value);
    }

    internal static bool CanTriggerFatal(Creature target)
        => target.Powers.All(power => power.ShouldOwnerDeathTriggerFatal());

    internal void Improve() => _value++;

    protected override void AddExtraArgsToDescription(LocString description)
    {
        base.AddExtraArgsToDescription(description);
        description.Add("ResearchValue", _value);
    }
}
