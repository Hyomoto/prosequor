using Prosequor.Ability;
using Vintagestory.API.Common;

namespace Prosequor.Xp.Activity;

/// <summary>
/// Husbandry acclimation effort poll: reads the best closeness × wildness fraction
/// recorded by <see cref="AnimalAlertService"/> for this player.
/// Registered as <see cref="Effort.PollIdAcclimating"/>.
/// </summary>
public static class EffortAcclimationEmitter
{
    public static EffortPollResult? TryPoll(IPlayer player, EntityAgent entity)
    {
        if (player == null || entity?.World == null)
        {
            return null;
        }

        if (!AnimalAlertService.TryGetAcclimationSample(
                player,
                entity.World.ElapsedMilliseconds,
                out float weight,
                out string? target))
        {
            return null;
        }

        return new EffortPollResult(
            [EffortTokenTags.Acclimating],
            Target: target,
            Channel: EffortTokenTags.Acclimating,
            Weight: weight);
    }
}
