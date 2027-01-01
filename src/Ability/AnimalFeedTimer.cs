using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace Prosequor.Ability;

/// <summary>
/// Per-animal player-feed gate. Stores the calendar <c>TotalHours</c> at which the animal
/// may next be hand-fed. Missing or ≤0 → ready. Independent of vanilla multiply cooldowns.
/// </summary>
public static class AnimalFeedTimer
{
    public const string AttrReadyAt = "prosequorFeedReadyAt";

    /// <summary>Ready-at <c>TotalHours</c>, or false when absent/≤0.</summary>
    public static bool TryGetReadyAt(Entity? entity, out double totalHours)
    {
        totalHours = 0;
        if (entity?.WatchedAttributes == null)
        {
            return false;
        }

        double stamped = entity.WatchedAttributes.GetDouble(AttrReadyAt, 0);
        if (stamped <= 0)
        {
            return false;
        }

        totalHours = stamped;
        return true;
    }

    /// <summary>True when the calendar has reached the ready-at stamp (or none is set).</summary>
    public static bool CanFeed(Entity? entity, double? nowTotalHours = null)
    {
        if (entity?.WatchedAttributes == null)
        {
            return false;
        }

        double now = nowTotalHours ?? entity.World?.Calendar?.TotalHours ?? 0;
        return !TryGetReadyAt(entity, out double readyAt) || now >= readyAt;
    }

    /// <summary>Calendar hours left before <see cref="CanFeed"/>; 0 when ready.</summary>
    public static double HoursUntilReady(Entity? entity, double? nowTotalHours = null)
    {
        if (!TryGetReadyAt(entity, out double readyAt))
        {
            return 0;
        }

        double now = nowTotalHours ?? entity!.World?.Calendar?.TotalHours ?? 0;
        return Math.Max(0, readyAt - now);
    }

    /// <summary>Server-only. Stamps ready-at <c>TotalHours</c>; ≤0 clears.</summary>
    public static void SetReadyAt(Entity? entity, double totalHours)
    {
        if (entity?.WatchedAttributes == null || entity.World?.Side != EnumAppSide.Server)
        {
            return;
        }

        if (totalHours <= 0)
        {
            Clear(entity);
            return;
        }

        entity.WatchedAttributes.SetDouble(AttrReadyAt, totalHours);
        entity.WatchedAttributes.MarkPathDirty(AttrReadyAt);
    }

    /// <summary>Server-only. Ready-at becomes now + <paramref name="hours"/> calendar hours.</summary>
    public static void SetCooldown(Entity? entity, double hours)
    {
        if (entity?.World?.Calendar == null)
        {
            return;
        }

        SetReadyAt(entity, entity.World.Calendar.TotalHours + Math.Max(0, hours));
    }

    /// <summary>Server-only. Removes the stamp so the animal is ready.</summary>
    public static void Clear(Entity? entity)
    {
        if (entity?.WatchedAttributes == null
            || entity.World?.Side != EnumAppSide.Server
            || !entity.WatchedAttributes.HasAttribute(AttrReadyAt))
        {
            return;
        }

        entity.WatchedAttributes.RemoveAttribute(AttrReadyAt);
        entity.WatchedAttributes.MarkPathDirty(AttrReadyAt);
    }
}
