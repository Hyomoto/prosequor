using System.Reflection;
using HarmonyLib;
using Prosequor.Ability.Hooks;
using Prosequor.Player;
using Prosequor.Xp;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;

namespace Prosequor.Ability;

/// <summary>
/// Projectile launch folds: Nice Shot break chance, Fletcher flight speed, and Focus Shot damage.
/// Focus Shot applies when the weapon is in <c>ranged-weapons</c> and the charge was recorded.
/// </summary>
public static class HuntingProjectileStation
{
    public static void ApplyLaunchFolds(Entity entity)
    {
        if (entity.World?.Side != EnumAppSide.Server
            || entity is not IProjectile projectile
            || projectile.FiredBy is not EntityPlayer shooter
            || shooter.Player is not { } player)
        {
            return;
        }

        // Use the same arrow check as Fletcher crafting. Sling stones only get Focus Shot.
        if (projectile.ProjectileStack is { } arrow
            && AbilityBootstrap.AttributeMutators.Accepts(arrow, FlightAttributeMutator.KeyName))
        {
            float flight = CraftAttributeMods.GetFactor(arrow, FlightAttributeMutator.KeyName);
            if (flight > 1.0001f)
            {
                // At PreInitialize the bow has already assigned the launch velocity.
                entity.Pos.Motion.Mul(flight);
            }

            float breakChance = 1f - Math.Clamp(projectile.DropOnImpactChance, 0f, 1f);
            float nextBreak = PlayerInteractionStation.ResolveArrowBreakChance(player, breakChance);
            projectile.DropOnImpactChance = 1f - Math.Clamp(nextBreak, 0f, 1f);
        }

        if (ItemBowFocusShotPatch.TryRead(out float drawnSeconds)
            && IsRangedWeapon(projectile, shooter))
        {
            projectile.Damage = FocusShot.ScaleDamage(
                projectile.Damage,
                drawnSeconds,
                PlayerInteractionStation.ResolveFocusShotHoldSeconds(player),
                PlayerInteractionStation.ResolveFocusShotDamageFactor(player));
        }
    }

    static bool IsRangedWeapon(IProjectile projectile, EntityPlayer holder)
    {
        ItemStack? weapon = projectile.WeaponStack
            ?? holder.RightHandItemSlot?.Itemstack
            ?? holder.LeftHandItemSlot?.Itemstack;
        return RangedAccAttributeMutator.InRangedWeapons(weapon, holder.World);
    }
}

/// <summary>
/// A bow or sling held for the required duration gets the Focus Shot damage multiplier.
/// </summary>
public static class FocusShot
{
    public static float ScaleDamage(float damage, float secondsUsed, float holdSeconds, float factor)
    {
        if (holdSeconds <= 0f || secondsUsed < holdSeconds)
        {
            return damage;
        }

        return damage * factor;
    }
}

/// <summary>
/// Stashes a ranged-weapon charge length for the launch fold on the same call, then clears it.
/// The patch attribute sits on the class so assembly PatchAll picks it up.
/// </summary>
[HarmonyPatch(typeof(ItemBow), nameof(ItemBow.OnHeldInteractStop))]
public static class ItemBowFocusShotPatch
{
    [ThreadStatic]
    static float? drawSeconds;

    internal static bool TryRead(out float secondsUsed)
    {
        if (drawSeconds is float value)
        {
            secondsUsed = value;
            return true;
        }

        secondsUsed = 0f;
        return false;
    }

    internal static void Note(float secondsUsed, EntityAgent? byEntity)
    {
        drawSeconds = null;
        if (byEntity?.World?.Side == EnumAppSide.Server)
        {
            drawSeconds = secondsUsed;
        }
    }

    internal static void Clear() => drawSeconds = null;

    [HarmonyPrefix]
    public static void Prefix(float secondsUsed, EntityAgent byEntity) =>
        Note(secondsUsed, byEntity);

    [HarmonyPostfix]
    public static void Postfix() => Clear();
}

/// <summary>Same charge stash as <see cref="ItemBowFocusShotPatch"/>, for the sling.</summary>
[HarmonyPatch(typeof(ItemSling), nameof(ItemSling.OnHeldInteractStop))]
public static class ItemSlingFocusShotPatch
{
    [HarmonyPrefix]
    public static void Prefix(float secondsUsed, EntityAgent byEntity) =>
        ItemBowFocusShotPatch.Note(secondsUsed, byEntity);

    [HarmonyPostfix]
    public static void Postfix() => ItemBowFocusShotPatch.Clear();
}

/// <summary>
/// Bows skip SpawnProjectile. Both bows and slings call their projectile's explicit
/// IProjectile.PreInitialize after setting motion and before spawning it in the world.
/// </summary>
[HarmonyPatch]
public static class HuntingProjectilePatches
{
    [HarmonyTargetMethods]
    static IEnumerable<MethodBase> TargetMethods()
    {
        foreach (Type type in new[] { typeof(EntityProjectile), typeof(EntityThrownStone) })
        {
            var map = type.GetInterfaceMap(typeof(IProjectile));
            int index = Array.FindIndex(map.InterfaceMethods,
                method => method.Name == nameof(IProjectile.PreInitialize));
            yield return map.TargetMethods[index];
        }
    }

    [HarmonyPrefix]
    static void Prefix(Entity __instance) =>
        HuntingProjectileStation.ApplyLaunchFolds(__instance);
}

/// <summary>
/// Heartseeker: extra damage vs animals whose current alert-meter threat is below a threshold.
/// </summary>
public static class HeartseekerStation
{
    public static void TryApply(DamageSource damageSource, Entity victim, ref float damage)
    {
        if (victim?.World == null || victim.World.Side != EnumAppSide.Server || damage <= 0f)
        {
            return;
        }

        if (damageSource == null)
        {
            return;
        }

        EnumDamageType type = damageSource.Type;
        if (type != EnumDamageType.BluntAttack
            && type != EnumDamageType.SlashingAttack
            && type != EnumDamageType.PiercingAttack)
        {
            return;
        }

        IPlayer? player = ResolveAttackingPlayer(damageSource);
        if (player == null)
        {
            return;
        }

        if (!AnimalWeightCatalog.IsAnimal(victim))
        {
            return;
        }

        float threshold = PlayerInteractionStation.ResolveUnawareDamageThreshold(player);
        if (threshold <= 0f)
        {
            return;
        }

        // Calm prey have no overlay values. Check meter eligibility before treating missing threat as zero.
        if (victim.WatchedAttributes == null
            || !AnimalAlertService.TryGet(victim, out AnimalAlertState state)
            || !state.SensesPlayers
            || victim.WatchedAttributes.GetInt(AnimalAlertService.AttrThreat, 0) >= threshold)
        {
            return;
        }

        float factor = PlayerInteractionStation.ResolveUnawareDamageFactor(player);
        if (factor > 1.0001f)
        {
            damage *= factor;
        }
    }

    static IPlayer? ResolveAttackingPlayer(DamageSource damageSource)
    {
        Entity? source = damageSource.SourceEntity ?? damageSource.CauseEntity;
        if (source is EntityPlayer ep)
        {
            return ep.Player;
        }

        if (source is EntityProjectileBase projectile
            && projectile.FiredBy is EntityPlayer fired)
        {
            return fired.Player;
        }

        return null;
    }
}

/// <summary>Notes the last player who baited a trap for trapped XP payee.</summary>
public static class AnimalTrapStarterStation
{
    public static void NoteInteractor(BlockEntityAnimalTrap? trap, IPlayer? player)
    {
        if (trap?.Api?.Side != EnumAppSide.Server || string.IsNullOrEmpty(player?.PlayerUID))
        {
            return;
        }

        string uid = player!.PlayerUID;
        ProsequorBlockPedigreeStation.Mutate(trap, box => box.LastInteractorUid = uid);
    }

    public static string? TryResolvePayeeUid(BlockEntityAnimalTrap? trap)
    {
        if (trap == null)
        {
            return null;
        }

        if (ProsequorBlockPedigreeStation.TryGetSoleContributor(trap, out string? uid)
            && !string.IsNullOrWhiteSpace(uid))
        {
            return uid.Trim();
        }

        if (ProsequorBlockPedigreeStation.TryGetBox(trap, out ProsequorChunkPedigree.Box box)
            && !string.IsNullOrWhiteSpace(box.LastInteractorUid))
        {
            return box.LastInteractorUid.Trim();
        }

        return null;
    }
}

/// <summary>Harmony adapters for trap interactor tracking.</summary>
public static class AnimalTrapAbilityPatches
{
    [HarmonyPatch(typeof(BlockEntityAnimalTrap), "Interact")]
    public static class AnimalTrapInteractPatch
    {
        [HarmonyPrefix]
        public static void Prefix(BlockEntityAnimalTrap __instance, out EnumTrapState __state) =>
            __state = __instance.TrapState;

        [HarmonyPostfix]
        public static void Postfix(
            BlockEntityAnimalTrap __instance,
            IPlayer player,
            EnumTrapState __state)
        {
            if (__state == EnumTrapState.Empty && __instance.TrapState == EnumTrapState.Ready)
            {
                AnimalTrapStarterStation.NoteInteractor(__instance, player);
            }
        }
    }
}
