using BaseLib.Utils;
using BaseLib.Utils.Attributes;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.HoverTips;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-CHRONOLOGY")]
public sealed class Chronology() : ChronoskimmerCard(2, CardType.Attack, CardRarity.Rare, TargetType.AnyEnemy,
    gainsBlock: true)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords
        => [CardKeyword.Exhaust, ChronoskimmerKeywords.DelayedDamage];
    protected override CardKeyword[] AddOnUpgrade => [ChronoskimmerKeywords.DelayedBlock];

    protected override IEnumerable<IHoverTip> ExtraHoverTips =>
        base.ExtraHoverTips.Append(HoverTipFactory.Static(StaticHoverTip.Fatal));

    private int _value = 5;

    [SavedProperty]
    public int ResearchValue
    {
        get => _value;
        set
        {
            AssertMutable();
            _value = value;
            DynamicVars.Damage.BaseValue = value;
            DynamicVars.Block.BaseValue = value;
            DynamicVars["DelayedDamage"].BaseValue = value;
            DynamicVars["DelayedBlock"].BaseValue = value;
        }
    }

    protected override IEnumerable<DynamicVar> CanonicalVars =>
        [new DamageVar(ResearchValue, ValueProp.Move), new BlockVar(ResearchValue, ValueProp.Move),
            new DelayedDamageVar("DelayedDamage", ResearchValue, ValueProp.Move),
            new DelayedBlockVar("DelayedBlock", ResearchValue, ValueProp.Move)];

    protected override void AddExtraArgsToDescription(LocString description)
    {
        description.Add("DelayedDamageAmount", SeparateAmount(DynamicVars.Damage, DynamicVars["DelayedDamage"]));
        description.Add("DelayedBlockAmount", SeparateAmount(DynamicVars.Block, DynamicVars["DelayedBlock"]));

        static string SeparateAmount(DynamicVar immediate, DynamicVar delayed)
            => (int)immediate.PreviewValue == (int)delayed.PreviewValue ? "" : delayed.ToHighlightedString(false) + " ";
    }

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        if (play.Target is not { IsHittable: true } target) return;
        int value = ResearchValue;
        bool countsForFatal = CanTriggerFatal(target);
        var attack = DamageCmd.Attack(value).FromCardCompatibility(this, play).Targeting(target);
        await attack.Execute(context);
        bool fatal = countsForFatal && attack.Results.SelectMany(hits => hits).Any(hit => hit.WasTargetKilled);
        await Delay(context, play, target, value);
        await Block(play, value);
        if (IsUpgraded) await DelayBlock(context, play, value);
        if (fatal) Improve();
    }

    internal static bool CanTriggerFatal(Creature target)
        => target.Powers.All(power => power.ShouldOwnerDeathTriggerFatal());

    internal void Improve()
    {
        ResearchValue++;
        if (DeckVersion is Chronology original && original != this)
            original.ResearchValue++;
    }
}
