using BaseLib.Abstracts;
using BaseLib.Utils;
using Chronoskimmer.ChronoskimmerCode.Character;
using Chronoskimmer.ChronoskimmerCode.Extensions;

namespace Chronoskimmer.ChronoskimmerCode.Potions;

[Pool(typeof(ChronoskimmerPotionPool))]
public abstract class ChronoskimmerPotion : CustomPotionModel
{
	public override string? CustomPackedImagePath =>
		"potion.png".PotionImagePath();
	public override string? CustomPackedOutlinePath =>
		"potion.png".PotionOutlineImagePath();
}
