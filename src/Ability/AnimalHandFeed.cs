using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Prosequor.Ability;

public enum HandFeedResult
{
    /// <summary>Not server side, or the animal is missing or dead.</summary>
    Rejected,

    /// <summary><see cref="AnimalFeedTimer"/> has not reached its ready-at stamp.</summary>
    NotReady,

    /// <summary>Timer stamped; vanilla would not eat (pregnant, multiply cooldown, portions full).</summary>
    FedTimerOnly,

    /// <summary>Timer stamped and a vanilla saturation portion applied.</summary>
    FedWithPortion
}

/// <summary>
/// Player-initiated feeding layered on vanilla animal hunger. Gated by
/// <see cref="AnimalFeedTimer"/>; applies the same <c>hunger</c> write as the AI eat tasks
/// only when vanilla would eat. Does not consume the food stack.
/// </summary>
public static class AnimalHandFeed
{
    /// <summary>Mirrors the AI eat gate: no multiply behavior, or its <c>ShouldEat</c>.</summary>
    public static bool VanillaWouldEat(Entity? animal)
    {
        if (animal == null)
        {
            return false;
        }

        EntityBehaviorMultiplyBase? multiply = animal.GetBehavior<EntityBehaviorMultiplyBase>();
        return multiply == null || multiply.ShouldEat;
    }

    /// <summary>True when the animal's <c>creatureDiet</c> accepts <paramref name="food"/>.</summary>
    public static bool IsSuitableFood(Entity? animal, ItemStack? food)
    {
        if (animal?.Properties?.Attributes == null || food == null)
        {
            return false;
        }

        CreatureDiet? diet = animal.Properties.Attributes["creatureDiet"].AsObject<CreatureDiet>();
        return diet != null && diet.Matches(food);
    }

    /// <summary>Server-only. Same state write as the vanilla seek-food-and-eat task.</summary>
    public static void ApplyVanillaPortion(Entity? animal, float saturation = 1f)
    {
        if (animal?.WatchedAttributes == null || animal.World?.Side != EnumAppSide.Server)
        {
            return;
        }

        ITreeAttribute? hunger = animal.WatchedAttributes.GetTreeAttribute("hunger");
        if (hunger == null)
        {
            animal.WatchedAttributes["hunger"] = hunger = new TreeAttribute();
        }

        hunger.SetFloat("saturation", saturation + hunger.GetFloat("saturation", 0));
        animal.WatchedAttributes.SetDouble("lastMealEatenTotalHours", animal.World.Calendar.TotalHours);
        animal.WatchedAttributes.MarkPathDirty("hunger");
    }

    /// <summary>
    /// Server-only. When the feed timer is ready: stamps now + <paramref name="cooldownHours"/>,
    /// applies <paramref name="portions"/> saturation if vanilla would eat, and emits
    /// <c>fed-animal</c> with caller <c>@handfed</c> paying <paramref name="feeder"/>.
    /// </summary>
    public static HandFeedResult TryFeed(
        Entity? animal,
        IPlayer? feeder,
        ItemStack? food,
        double cooldownHours,
        float portions = 1f)
    {
        if (animal == null
            || !animal.Alive
            || animal.World?.Side != EnumAppSide.Server
            || animal.World.Calendar == null)
        {
            return HandFeedResult.Rejected;
        }

        if (!AnimalFeedTimer.CanFeed(animal))
        {
            return HandFeedResult.NotReady;
        }

        AnimalFeedTimer.SetCooldown(animal, cooldownHours);

        HandFeedResult result = HandFeedResult.FedTimerOnly;
        if (VanillaWouldEat(animal))
        {
            ApplyVanillaPortion(animal, portions);
            result = HandFeedResult.FedWithPortion;
        }

        AnimalFeedXp.Emit(
            animal.Api,
            animal,
            feeder?.PlayerUID,
            CallerIdentities.HandFed,
            EventFactBuilder.CodeOf(food),
            animal.Pos.AsBlockPos);

        return result;
    }
}
