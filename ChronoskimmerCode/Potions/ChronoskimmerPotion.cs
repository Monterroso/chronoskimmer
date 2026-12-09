using BaseLib.Abstracts;
using BaseLib.Extensions;
using BaseLib.Utils;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Extensions;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

[Pool(typeof(ChronoskimmerPotionPool))]
public abstract class ChronoskimmerPotion : CustomPotionModel
{
	public override string? CustomPackedImagePath =>
		$"{Id.Entry.RemovePrefix().ToLowerInvariant()}.png".PotionImagePath();
	public override string? CustomPackedOutlinePath =>
		$"{Id.Entry.RemovePrefix().ToLowerInvariant()}.png".PotionOutlineImagePath();
}
