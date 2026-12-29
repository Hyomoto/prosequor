using Prosequor.Ability.Hooks;
using Prosequor.Player;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;

namespace Prosequor.Ability;

/// <summary>
/// Resolves <c>prosequor:trough-eaten</c> / <c>quantity</c> for a contributor uid
/// (online live progress or parked). Seed is 1 point per meal.
/// </summary>
public static class TroughEatStation
{
    public const int BaseFriendlinessGain = 1;

    public static int ResolveFriendlinessGain(
        ICoreAPI? api,
        string? playerUid,
        Entity? animal)
    {
        if (api == null)
        {
            return BaseFriendlinessGain;
        }

        ProsequorModSystem? mod = ProsequorModSystem.For(api);
        if (mod?.Pipeline == null)
        {
            return BaseFriendlinessGain;
        }

        IPlayerProgress? progress = ProsequorModSystem.GetProgress(api, playerUid);
        if (progress == null)
        {
            return BaseFriendlinessGain;
        }

        IPlayer? player = null;
        if (!string.IsNullOrWhiteSpace(playerUid))
        {
            player = api.World?.PlayerByUid(playerUid.Trim());
        }

        AbilityAction fact = EventFactBuilder.Build(
            AbilityBootstrap.VerbTroughEaten,
            playerUid?.Trim() ?? "",
            held: null,
            target: EventFactBuilder.CodeOf(animal),
            lastCraft: null,
            ground: null,
            op: null,
            tokens: null,
            damage: null,
            inputs: null,
            position: null);

        AnimalBehaviorContext context = new()
        {
            Player = player,
            Progress = progress,
            Fact = fact,
            Animal = animal,
            BaseValue = BaseFriendlinessGain
        };

        int result = mod.Pipeline.Run(
            HookIds.EntityInteraction,
            VerbIds.TroughEaten,
            HookIds.Quantity,
            context,
            BaseFriendlinessGain);
        return Math.Max(0, result);
    }
}
