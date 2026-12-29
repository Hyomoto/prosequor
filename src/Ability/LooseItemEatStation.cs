using Vintagestory.API.Common.Entities;

namespace Prosequor.Ability;

/// <summary>
/// Friendliness gain when an animal eats a player-dropped ground stack.
/// Blank dropper is a miss — unlike crops, unstamped loot is not anonymous care.
/// </summary>
public static class LooseItemEatStation
{
    /// <summary>
    /// Blank <paramref name="dropperUid"/> returns false without adding.
    /// Otherwise every meal adds 1, same as crop pilfer, and skips the petting wait.
    /// </summary>
    public static bool TryGainFriendliness(Entity? animal, string? dropperUid)
    {
        if (string.IsNullOrWhiteSpace(dropperUid))
        {
            return false;
        }

        return CropEatStation.TryGainFriendliness(animal, dropperUid.Trim());
    }
}
