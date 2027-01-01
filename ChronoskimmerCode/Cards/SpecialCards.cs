using BaseLib.Extensions;
using BaseLib.Hooks;
using Chronoskimmer.ChronoskimmerCode.Relics;
using MegaCrit.Sts2.Core.Entities.Creatures;
using Chronoskimmer.ChronoskimmerCode.Mechanics;
using Chronoskimmer.ChronoskimmerCode.Powers;
using BaseLib.Utils.Attributes;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;

namespace Chronoskimmer.ChronoskimmerCode.Cards;

[CustomID("CHRONOSKIMMER-SHAPE_REALITY")]
public sealed class ShapeReality() : ChronoskimmerCard(3, CardType.Skill, CardRarity.Ancient, TargetType.Self)
{
    public override IEnumerable<CardKeyword> CanonicalKeywords => [CardKeyword.Retain, CardKeyword.Exhaust];
    protected override int CostUpgrade => -1;

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        // Playtest 29: a finger snap when it is played. Playtest 32-1: 50% louder.
        UI.ModSounds.Play(UI.ModSounds.Snap, volume: 1.5f);
        // Playtest 27: an old clock ticks, with reverb, while the selection is open.
        // Playtest 32-1: one tick every 3 seconds instead of the clock's own pace (about one a second). The snap is the
        // first tick, so the clock's first tick comes 3 seconds after it.
        var ticking = ChronoskimmerConfig.TickingSounds && MegaCrit.Sts2.Core.Context.LocalContext.IsMe(Owner)
            ? UI.ModSounds.SparseTicks.Start(UI.ModSounds.OldTicking, UI.ModSounds.RealityTickSeconds, reverb: true) : null;
        try { await RealityEditor.Run(context, this); }
        finally { ticking?.Stop(); }
    }
}

[CustomID("CHRONOSKIMMER-EVENT_HORIZON")]
public sealed class EventHorizon() : ChronoskimmerCard(1, CardType.Attack, CardRarity.Ancient, TargetType.AllEnemies)
{
    protected override int DelayedDamageDisplayValue => 1;
    protected override (int Basic, int Upgraded)[] DisplayValues => [(20, 25), (2, 2)];
    protected override int[] RealityValueIndices => [2];
    public override IEnumerable<CardKeyword> CanonicalKeywords => [ChronoskimmerKeywords.DelayedDamage];

    protected override async Task OnPlay(PlayerChoiceContext context, CardPlay play)
    {
        await DelayAll(context, play, Scale(20, 25), Value(2));
    }
}
