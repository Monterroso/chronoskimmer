using BaseLib.Abstracts;
using BaseLib.Utils;
using Chronoskimmer.ChronoskimmerCode.Character;

namespace Chronoskimmer.ChronoskimmerCode.Relics;

[Pool(typeof(ChronoskimmerRelicPool))]
public abstract class ChronoskimmerRelic(bool autoAdd = true) : CustomRelicModel(autoAdd)
{
    // Template placeholders shared by all relics.
    public override string PackedIconPath => "res://Chronoskimmer/images/relics/relic.png";
    protected override string PackedIconOutlinePath => "res://Chronoskimmer/images/relics/relic_outline.png";
    protected override string BigIconPath => "res://Chronoskimmer/images/relics/big/relic.png";
}
