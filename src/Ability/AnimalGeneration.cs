using Vintagestory.API.Common.Entities;

namespace Prosequor.Ability;

/// <summary>
/// Single behavioral entry point for reading an animal's effective generation.
/// Currently returns the stored <c>generation</c> watched attribute; future friendliness
/// scaling plugs in here without touching call sites.
/// </summary>
public static class AnimalGeneration
{
    public const string AttrKey = "generation";

    /// <summary>
    /// Behavioral generation for <paramref name="entity"/>. Does not add the vanilla
    /// <c>tamed</c> +10 bonus (callers that apply <c>tamed</c> keep doing so).
    /// </summary>
    public static int Effective(Entity? entity)
    {
        if (entity?.WatchedAttributes == null)
        {
            return 0;
        }

        return entity.WatchedAttributes.GetInt(AttrKey, 0);
    }
}
