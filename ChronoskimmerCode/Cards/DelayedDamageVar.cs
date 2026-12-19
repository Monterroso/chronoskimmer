using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

internal sealed class DelayedDamageVar(string name, int amount, ValueProp props) : DamageVar(name, amount, props)
{
    public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
    {
        base.UpdateCardPreview(card, previewMode, target: null, runGlobalHooks: runGlobalHooks && target is null);
        if (runGlobalHooks && target?.CombatState is { } combat)
            PreviewValue = DelayedDamagePower.PreviewHit(card, target, combat, IntValue);
    }
}
