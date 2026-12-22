using Chronoskimmer.ChronoskimmerCode.Powers;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

// Delayed block is gained normally next turn, so its preview ignores Future Me's Problem.
internal sealed class DelayedBlockVar(string name, int amount, ValueProp props) : BlockVar(name, amount, props)
{
    public override void UpdateCardPreview(CardModel card, CardPreviewMode previewMode, Creature? target, bool runGlobalHooks)
        => DelayedBlock.Preview(() => base.UpdateCardPreview(card, previewMode, target, runGlobalHooks));
}
