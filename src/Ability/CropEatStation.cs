using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace Prosequor.Ability;

/// <summary>
/// Guaranteed friendliness gain when an animal eats a farmland crop.
/// Credited to the crop planter; no Feedhand / trough pipeline and no XP deed.
/// </summary>
public static class CropEatStation
{
    /// <summary>
    /// Always <see cref="HusbandryFriendliness.Add"/>s 1 (meals skip the petting wait;
    /// favorite roll stays). Blank planter becomes the anonymous sentinel inside <c>Add</c>.
    /// </summary>
    public static bool TryGainFriendliness(Entity? animal, string? planterUid)
    {
        if (animal?.WatchedAttributes == null || animal.World?.Side != EnumAppSide.Server)
        {
            return false;
        }

        int before = HusbandryFriendliness.Get(animal);
        HusbandryFriendliness.Add(animal, planterUid, 1, respectCooldown: false);
        return HusbandryFriendliness.Get(animal) > before;
    }
}
