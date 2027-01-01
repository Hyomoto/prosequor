using System.Reflection;
using Atlas.Api;
using Atlas.XUnit;
using Prosequor;
using Prosequor.Ability;
using Prosequor.Player;
using Prosequor.Xp;
using Prosequor.Xp.Activity;
using Prosequor.Xp.Adapters;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.API.Server;
using Vintagestory.GameContent;
using Xunit;

namespace Prosequor.Scenarios;

/// <summary>
/// Hunting XP when a food animal dies to a bow. The melee case is a left-click
/// attack while the bow is in hand. The shot case is <see cref="ItemBow.OnHeldInteractStop"/>
/// and the spawned arrow's own impact. Both must pay <c>hunting</c> for a
/// non-cleaver-certain kill.
/// </summary>
public class HuntKillXpScenarios : HuntKillXpFixture
{
    [AtlasScenario(TimeoutMs = 180_000)]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "Hunting")]
    public async Task BowMeleeHit_Should_PayHuntingXpOnDeath()
    {
        IPlayer player = await JoinHunter("HuntBowHit");
        Item bow = RequireBow(World.Api.World);
        ItemSlot bowSlot = Hold(player, bow);
        Entity animal = SpawnPrey(player);
        await World.Ticks(2);

        string target = animal.Code.ToString();
        string caller = EventFactBuilder.HeldCode(player) ?? bow.Code.ToString();
        float expected = ExpectedHuntingKill(World.Api.World, player.PlayerUID, caller, target, animal.Properties.Weight);
        Assert.True(expected > 0f, $"Loaded hunting rules should pay for a bow melee kill of {target}.");

        WoundToNextHit(animal);
        float before = HuntingXp(player);
        animal.OnInteract(
            (EntityAgent)player.Entity,
            bowSlot,
            new Vec3d(0.2, 0.3, 0.2),
            EnumInteractMode.Attack);
        await World.Ticks(1);

        Assert.False(
            animal.Alive,
            $"Bow melee hit should kill the wounded {target}. health={HealthOf(animal):0.###} "
            + $"attack={bow.GetAttackPower(bowSlot.Itemstack):0.###} caller={caller}.");
        ScenarioXp.AssertPaid(HuntingXp(player) - before, expected, $"bow melee kill of {target}");
    }

    [AtlasScenario(FreshWorld = true, TimeoutMs = 180_000)]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "Hunting")]
    public async Task BasketTrap_Should_PayOnlyOnSuccessfulCatch_AndOnlyOnce()
    {
        IPlayer player = await JoinHunter("HuntTrap");
        IWorldAccessor world = World.Api.World;
        Block trapBlock = RequireTrapBlock(world);
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(2, 0, 0);
        Item bait = RequireCarrot(world);
        BlockEntityAnimalTrap trap = PlaceTrap(world, pos, trapBlock);

        bool paidOnce = false;
        bool sawFail = false;
        Entity? marked = null;
        for (int attempt = 0; attempt < 24 && !(paidOnce && sawFail); attempt++)
        {
            trap = ResetAndBaitTrap(world, pos, trapBlock, player, bait);
            Assert.Equal(player.PlayerUID, AnimalTrapStarterStation.TryResolvePayeeUid(trap));

            Entity hare = SpawnPrey(player);
            float before = HuntingXp(player);
            trap.ConsumeOnePortion(hare);
            await World.Ticks(4);

            float gained = HuntingXp(player) - before;
            if (HuntXp.TrapHasCaughtCreature(trap))
            {
                Assert.True(gained > 0f, "A successful first catch should pay hunting trap XP.");
                if (!paidOnce)
                {
                    paidOnce = true;
                    marked = ReleaseCaughtAnimal(world, pos, trapBlock, player, trap);
                    Assert.True(HuntXp.HasTrapXpPaid(marked), "A caught animal should keep the trap-XP mark.");
                }
            }
            else
            {
                Assert.Equal(0f, gained, precision: 3);
                sawFail = true;
                Assert.True(hare.Alive, "A failed catch should leave the animal alive.");
            }
        }

        Assert.True(paidOnce, "At least one trap attempt should catch the hare.");
        Assert.True(sawFail, "At least one trap attempt should fail so the no-pay path is covered.");
        Assert.NotNull(marked);

        bool recaught = false;
        for (int attempt = 0; attempt < 24 && !recaught; attempt++)
        {
            trap = ResetAndBaitTrap(world, pos, trapBlock, player, bait);
            float beforeRepeat = HuntingXp(player);
            trap.ConsumeOnePortion(marked!);
            await World.Ticks(4);
            if (!HuntXp.TrapHasCaughtCreature(trap))
            {
                Assert.Equal(0f, HuntingXp(player) - beforeRepeat, precision: 3);
                Assert.True(marked!.Alive, "A failed recatch should leave the marked animal alive.");
                continue;
            }

            recaught = true;
            Assert.Equal(0f, HuntingXp(player) - beforeRepeat, precision: 3);
        }

        Assert.True(recaught, "The marked animal should be catchable a second time without paying again.");
    }

    BlockEntityAnimalTrap PlaceTrap(IWorldAccessor world, BlockPos pos, Block trapBlock)
    {
        EnsureFloor(world, pos);
        world.BlockAccessor.SetBlock(0, pos);
        world.BlockAccessor.SetBlock(trapBlock.BlockId, pos);
        trapBlock.OnBlockPlaced(world, pos);
        BlockEntityAnimalTrap? trap = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityAnimalTrap;
        Assert.NotNull(trap);
        return trap!;
    }

    BlockEntityAnimalTrap ResetAndBaitTrap(
        IWorldAccessor world,
        BlockPos pos,
        Block trapBlock,
        IPlayer player,
        Item bait)
    {
        BlockEntityAnimalTrap? existing = world.BlockAccessor.GetBlockEntity(pos) as BlockEntityAnimalTrap;
        if (existing != null && existing.TrapState != EnumTrapState.Empty)
        {
            EmptyHotbar(player);
            BlockSelection pickup = SelectionAt(pos);
            existing.Interact(player, pickup);
        }

        ClearCreatureContainers(player);
        BlockEntityAnimalTrap trap = PlaceTrap(world, pos, trapBlock);
        HoldItem(player, bait, 4);
        Assert.True(trap.Interact(player, SelectionAt(pos)), "Baiting an empty trap should succeed.");
        Assert.Equal(EnumTrapState.Ready, trap.TrapState);
        return trap;
    }

    Entity ReleaseCaughtAnimal(
        IWorldAccessor world,
        BlockPos trapPos,
        Block trapBlock,
        IPlayer player,
        BlockEntityAnimalTrap trap)
    {
        EmptyHotbar(player);
        Assert.True(trap.Interact(player, SelectionAt(trapPos)), "Picking up a trapped basket should succeed.");

        ItemSlot? slot = FindCreatureSlot(player);
        Assert.NotNull(slot);
        BlockPos floorPos = player.Entity.Pos.AsBlockPos.AddCopy(-2, -1, 0);
        EnsureFloor(world, floorPos.UpCopy());
        world.BlockAccessor.SetBlock(0, floorPos.UpCopy());
        world.BlockAccessor.SetBlock(0, floorPos.UpCopy(2));
        HashSet<long> before = NearbyEntityIds(player.Entity.Pos.XYZ, 8f);
        BlockSelection releaseSel = new()
        {
            Position = floorPos,
            Face = BlockFacing.UP,
            HitPosition = new Vec3d(0.5, 1.0, 0.5)
        };
        Assert.True(
            BlockBehaviorCreatureContainer.ReleaseCreature(slot!, releaseSel, player.Entity),
            "Releasing the caught animal should succeed.");
        slot!.MarkDirty();

        Entity? released = null;
        foreach (Entity entity in world.GetEntitiesAround(player.Entity.Pos.XYZ, 8f, 8f, e => e.Alive))
        {
            if (!before.Contains(entity.EntityId) && entity is not EntityPlayer)
            {
                released = entity;
                break;
            }
        }

        Assert.NotNull(released);
        _ = trapBlock;
        return released!;
    }

    static Block RequireTrapBlock(IWorldAccessor world)
    {
        Block? block = world.GetBlock(new AssetLocation("game:baskettrap-reed"))
            ?? world.GetBlock(new AssetLocation("game:baskettrap-papyrus"));
        Assert.NotNull(block);
        return block!;
    }

    static Item RequireCarrot(IWorldAccessor world)
    {
        Item? item = world.GetItem(new AssetLocation("game:vegetable-carrot"));
        Assert.NotNull(item);
        return item!;
    }

    static void HoldItem(IPlayer player, Item item, int count)
    {
        ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
        slot.Itemstack = new ItemStack(item, count);
        slot.MarkDirty();
    }

    static void EmptyHotbar(IPlayer player)
    {
        ItemSlot slot = player.InventoryManager.ActiveHotbarSlot;
        slot.Itemstack = null;
        slot.MarkDirty();
    }

    static void ClearCreatureContainers(IPlayer player)
    {
        foreach (IInventory inventory in PlayerCarryInventories(player))
        {
            for (int i = 0; i < inventory.Count; i++)
            {
                ItemSlot? slot = inventory[i];
                ItemStack? stack = slot?.Itemstack;
                if (slot != null
                    && stack?.Collectible?.GetCollectibleBehavior<BlockBehaviorCreatureContainer>(true) != null)
                {
                    slot.Itemstack = null;
                    slot.MarkDirty();
                }
            }
        }
    }

    static ItemSlot? FindCreatureSlot(IPlayer player)
    {
        foreach (IInventory inventory in PlayerCarryInventories(player))
        {
            for (int i = 0; i < inventory.Count; i++)
            {
                ItemStack? stack = inventory[i]?.Itemstack;
                BlockBehaviorCreatureContainer? container =
                    stack?.Collectible?.GetCollectibleBehavior<BlockBehaviorCreatureContainer>(true);
                if (container != null && container.HasAnimal(stack!))
                {
                    return inventory[i];
                }
            }
        }

        return null;
    }

    static IEnumerable<IInventory> PlayerCarryInventories(IPlayer player)
    {
        yield return player.InventoryManager.GetHotbarInventory();
        IInventory? backpack = player.InventoryManager.GetOwnInventory(GlobalConstants.backpackInvClassName);
        if (backpack != null)
        {
            yield return backpack;
        }

        IInventory? mouse = player.InventoryManager.GetOwnInventory(GlobalConstants.mousecursorInvClassName);
        if (mouse != null)
        {
            yield return mouse;
        }
    }

    HashSet<long> NearbyEntityIds(Vec3d origin, float range)
    {
        HashSet<long> ids = [];
        foreach (Entity entity in World.Api.World.GetEntitiesAround(origin, range, range, _ => true))
        {
            ids.Add(entity.EntityId);
        }

        return ids;
    }

    static void EnsureFloor(IWorldAccessor world, BlockPos pos)
    {
        Block? dirt = world.GetBlock(new AssetLocation("game:soil-low-none"))
            ?? world.GetBlock(new AssetLocation("game:dirt"));
        if (dirt != null)
        {
            world.BlockAccessor.SetBlock(dirt.BlockId, pos.DownCopy());
        }
    }

    static BlockSelection SelectionAt(BlockPos pos) =>
        new()
        {
            Position = pos,
            Face = BlockFacing.UP,
            HitPosition = new Vec3d(0.5, 0.5, 0.5)
        };

    [AtlasScenario(TimeoutMs = 180_000)]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "Hunting")]
    public async Task BowShotArrow_Should_PayHuntingXpOnDeath()
    {
        await AssertBowShotPays("HuntBowShot", arrowCode: null);
    }
}

/// <summary>
/// Butchering bone arrows (<c>butchering:arrow-bone</c>) fired from the vanilla bow.
/// Same shot and impact path as <see cref="HuntKillXpScenarios.BowShotArrow_Should_PayHuntingXpOnDeath"/>.
/// </summary>
[AtlasWorld(Mods = ["staged-butchering"])]
public class ButcheringBoneArrowHuntScenarios : HuntKillXpFixture
{
    [AtlasScenario(TimeoutMs = 180_000)]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "Hunting")]
    public async Task BoneArrowShot_Should_PayHuntingXpOnDeath()
    {
        await AssertBowShotPays("HuntBoneArrow", "butchering:arrow-bone");
    }
}

public class HuntingProjectileScenarios : HuntKillXpFixture
{
    [AtlasScenario(FreshWorld = true, TimeoutMs = 180_000)]
    [Trait("Layer", "Action")]
    [Trait("Kind", "Hunting")]
    public async Task BowRelease_Should_ApplyFlightRecoveryAndFocusOnce()
    {
        IPlayer player = await JoinWithFocusShot("HuntBowLaunch");
        await PlaceShooterInOpenAir(player);
        ItemSlot bow = Hold(player, RequireBow(World.Api.World));
        Item arrow = RequireArrow(World.Api.World, "game:arrow-flint");
        Give(player, arrow, hotbarIndex: 1, count: 1);
        EntityProjectile quick = Release<EntityProjectile>(player, bow, 1f);
        double baselineSpeed = HorizontalSpeed(quick);
        Assert.True(
            baselineSpeed > 0.1,
            $"Plain arrow launch speed should be readable in open air. speed={baselineSpeed:0.###} collided={quick.Collided}.");
        Assert.False(quick.Collided, "Plain arrow should still be in flight when launch speed is measured.");

        // Fix the quality roll so the launch test is independent of crafting RNG.
        ItemStack quality = Give(player, arrow, hotbarIndex: 1, count: 1);
        CraftAttributeMods.SetFactor(quality, FlightAttributeMutator.KeyName, 1.2f);
        EntityProjectile focused = Release<EntityProjectile>(player, bow, 5f);

        // Nice Shot I reduces flint's 25% break chance by five points on both draws.
        Assert.Equal(0.80f, quick.DropOnImpactChance, 4);
        Assert.Equal(0.80f, focused.DropOnImpactChance, 4);
        Assert.False(focused.Collided, "Quality arrow should still be in flight when launch speed is measured.");
        // Gravity is applied equally after spawn, so Fletcher is the horizontal launch scale.
        Assert.Equal(baselineSpeed * 1.2, HorizontalSpeed(focused), 4);
        Assert.Equal(quick.Damage * 1.4f, focused.Damage, 4);
    }

    static double HorizontalSpeed(Entity entity)
    {
        Vec3d motion = entity.Pos.Motion;
        return Math.Sqrt(motion.X * motion.X + motion.Z * motion.Z);
    }

    async Task PlaceShooterInOpenAir(IPlayer player)
    {
        // Default Atlas aim looks down into the floor, which zeros arrow motion on impact.
        // Pitch 0 is horizontal; Atlas never fills the client's aim-random attributes.
        player.Entity.TeleportToDouble(player.Entity.Pos.X, player.Entity.Pos.Y + 12, player.Entity.Pos.Z);
        await World.Ticks(2);
        player.Entity.Pos.Pitch = 0f;
        player.Entity.WatchedAttributes.SetDouble("aimingRandPitch", 0);
        player.Entity.WatchedAttributes.SetDouble("aimingRandYaw", 0);
    }

    [AtlasScenario(FreshWorld = true, TimeoutMs = 180_000)]
    [Trait("Layer", "Action")]
    [Trait("Kind", "Hunting")]
    public async Task SlingRelease_Should_ApplyOnlyFocusAndLeaveHandThrowsUnchanged()
    {
        IPlayer player = await JoinWithFocusShot("HuntSlingLaunch");
        ItemSlot sling = Hold(player, Assert.IsType<ItemSling>(World.Api.World.GetItem(new AssetLocation("game:sling"))));
        Item stone = Assert.IsType<ItemStone>(World.Api.World.GetItem(new AssetLocation("game:stone-granite")));
        Give(player, stone, hotbarIndex: 1, count: 2);
        EntityThrownStone quick = Release<EntityThrownStone>(player, sling, 1f);
        EntityThrownStone focused = Release<EntityThrownStone>(player, sling, 5f);
        Assert.Equal(quick.Damage * 1.4f, focused.Damage, 4);
        Assert.Equal(0f, ((IProjectile)focused).DropOnImpactChance);

        EntityThrownItem thrown = Release<EntityThrownItem>(player, Hold(player, stone), 5f);
        Assert.Equal(1f, thrown.Damage);
        Assert.Equal(0.5f, thrown.DropOnImpactChance);
    }

    async Task<IPlayer> JoinWithFocusShot(string name)
    {
        IPlayer player = await JoinHunter(name);
        IPlayerProgress? progress = ProsequorModSystem.GetProgress(player);
        Assert.NotNull(progress);
        progress.SetPlayerLevel(50);
        progress.SetSkillLevel(Skill, 40);
        progress.AddUnlockPoints(20);
        foreach (string node in new[] { "stalker", "tracker", "fletcher", "nice-shot", "hunter", "bowyer", "focus-shot" })
        {
            Assert.True(progress.GrantUnlock(Skill, node), $"Could not grant {node}.");
        }

        return player;
    }
}

public abstract class HuntKillXpFixture : AtlasScenarioBase
{
    protected const string Skill = "hunting";

    static readonly string[] PreyCodes =
    [
        "game:hare-european-adult-male",
        "game:hare-arctic-adult-male",
        "game:hare-european-adult-female",
        "game:chicken-hen"
    ];

    protected async Task AssertBowShotPays(string playerName, string? arrowCode)
    {
        IPlayer player = await JoinHunter(playerName);
        IWorldAccessor world = World.Api.World;
        Item bow = RequireBow(world);
        Item arrow = RequireArrow(world, arrowCode);
        ItemSlot bowSlot = Hold(player, bow);
        Give(player, arrow, hotbarIndex: 1, count: 8);

        Entity animal = SpawnPrey(player);
        await World.Ticks(2);
        Assert.True(animal.Alive, "Prey should be alive before the shot.");

        string loadedArrow = arrow.Code.ToString();
        string? entityCode = arrow.Attributes?["arrowEntityCode"].AsString();
        EntityProjectile shot = Release<EntityProjectile>(player, bowSlot, 1f);
        string shotArrow = shot.ProjectileStack?.Collectible?.Code?.ToString() ?? "";
        Assert.True(
            shot.FiredBy?.EntityId == player.Entity.EntityId,
            $"The arrow spawned by the bow should record the shooter. loaded={loadedArrow} "
            + $"arrowEntityCode={entityCode ?? "<missing>"} shot={shot.Code} stack={shotArrow}.");
        Assert.Equal(bow.Code.ToString(), shot.WeaponStack?.Collectible?.Code?.ToString());
        Assert.Equal(loadedArrow, shotArrow);

        string target = animal.Code.ToString();
        float expected = ExpectedHuntingKill(
            world,
            player.PlayerUID,
            shotArrow,
            target,
            animal.Properties.Weight);
        Assert.True(
            expected > 0f,
            $"Loaded hunting rules should pay for an arrow kill of {target}. caller={shotArrow}.");

        WoundToNextHit(animal);
        float before = HuntingXp(player);
        Impact(shot, animal);
        await World.Ticks(1);

        Assert.False(
            animal.Alive,
            $"Arrow impact should kill the wounded {target}. health={HealthOf(animal):0.###} "
            + $"arrowDamage={shot.Damage:0.###} firedBy={shot.FiredBy?.Code} "
            + $"projectile={shot.Code} stack={shotArrow} entityAttr={entityCode ?? "<missing>"} "
            + $"arrowAlive={shot.Alive}.");
        ScenarioXp.AssertPaid(
            HuntingXp(player) - before,
            expected,
            $"arrow shot kill of {target} arrow={shotArrow} projectile={shot.Code} damage={shot.Damage:0.###}");
    }

    protected async Task<IPlayer> JoinHunter(string name)
    {
        ITestPlayer joined = await World.JoinPlayer(name);
        IPlayer player = joined.Player;
        Assert.NotNull(player.Entity);
        Assert.NotNull(player.WorldData);
        player.WorldData.CurrentGameMode = EnumGameMode.Survival;
        if (player is IServerPlayer server && !server.HasPrivilege(Privilege.attackcreatures))
        {
            server.SetRole("suplayer");
        }

        await World.Ticks(2);
        EntityBehaviorProgress? progress = player.Entity.GetBehavior<EntityBehaviorProgress>();
        Assert.NotNull(progress);
        Assert.True(
            progress!.HasSkillAccess(Skill),
            "The joined player should have the hunting skill.");
        return player;
    }

    protected Entity SpawnPrey(IPlayer player)
    {
        BlockPos origin = player.Entity.Pos.AsBlockPos.AddCopy(2, 0, 0);
        Exception? last = null;
        foreach (string code in PreyCodes)
        {
            try
            {
                Entity animal = World.SpawnEntity(code, origin);
                animal.WatchedAttributes.SetInt("generation", 0);
                Assert.True(
                    ProsequorModSystem.For(World.Api)?.AnimalWeight?.IsListed(animal) == true,
                    $"{animal.Code} is not a huntable animal.");
                Assert.False(
                    AnimalWeightCatalog.CanCleaverSlaughter(animal),
                    $"{animal.Code} spawned at cleaver-certain generation.");
                return animal;
            }
            catch (Exception ex) when (ex is not Xunit.Sdk.XunitException)
            {
                last = ex;
            }
        }

        throw new InvalidOperationException(
            "Could not spawn a listed prey animal: " + string.Join(", ", PreyCodes),
            last);
    }

    /// <summary>
    /// Headless ticks do not sweep the arrow's hit box into the animal.
    /// <c>ImpactOnEntity</c> is the server method a connecting arrow calls.
    /// </summary>
    static void Impact(EntityProjectile shot, Entity animal)
    {
        MethodInfo? impact = typeof(EntityProjectileBase).GetMethod(
            "ImpactOnEntity",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(impact);
        impact!.Invoke(shot, [animal]);
    }

    protected static void WoundToNextHit(Entity animal)
    {
        EntityBehaviorHealth? health = animal.GetBehavior<EntityBehaviorHealth>();
        Assert.NotNull(health);
        Assert.True(animal.Alive && health!.Health > 0f, $"{animal.Code} has no health to wound.");
        health.Health = 0.2f;
    }

    protected static float HealthOf(Entity animal) =>
        animal.GetBehavior<EntityBehaviorHealth>()?.Health ?? -1f;

    protected static float HuntingXp(IPlayer player) => ScenarioXp.TotalSkill(player, Skill);

    protected static float ExpectedHuntingKill(
        IWorldAccessor world,
        string playerUid,
        string caller,
        string target,
        float weight)
    {
        ProsequorModSystem? mod = ProsequorModSystem.For(world.Api);
        Assert.NotNull(mod);
        Assert.NotNull(mod!.AnimalWeight);
        Assert.True(
            mod.AnimalWeight!.TryGetRange(out float min, out float max),
            "Animal weight catalog has no span.");
        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            mod.XpRules,
            mod.Collections.Index,
            playerUid,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Killed },
            caller,
            target,
            mount: null,
            ground: null,
            lastCraft: null,
            weight,
            min,
            max,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: AnimalWeightCatalog.MetricDomain);
        float total = 0f;
        foreach (Deed.PlannedPay pay in pays)
        {
            if (!string.Equals(pay.SkillId, Skill, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.Equals(pay.Fact.ActorUid, playerUid, StringComparison.Ordinal))
            {
                continue;
            }

            total += pay.Amount;
        }

        return total;
    }

    HashSet<long> EntityIdsNear(Vec3d origin, float range)
    {
        HashSet<long> ids = [];
        foreach (Entity entity in World.Api.World.GetEntitiesAround(origin, range, range, _ => true))
        {
            ids.Add(entity.EntityId);
        }

        return ids;
    }

    protected T Release<T>(IPlayer player, ItemSlot slot, float seconds) where T : Entity, IProjectile
    {
        Vec3d origin = player.Entity.Pos.XYZ;
        HashSet<long> existing = EntityIdsNear(origin, 16f);
        player.Entity.Attributes.SetInt("aimingCancel", 0);
        Assert.NotNull(slot.Itemstack);
        slot.Itemstack.Collectible.OnHeldInteractStop(seconds, slot, player.Entity, null, null);
        return Assert.Single(World.Api.World.GetEntitiesAround(origin, 16f, 8f,
            entity => entity is T && !existing.Contains(entity.EntityId)).OfType<T>());
    }

    protected static ItemSlot Hold(IPlayer player, Item bow)
    {
        IInventory hotbar = player.InventoryManager.GetHotbarInventory();
        Assert.True(hotbar.Count >= 2, "Expected a hotbar with at least two slots.");
        player.InventoryManager.ActiveHotbarSlotNumber = 0;
        ItemSlot? slot = hotbar[0];
        Assert.NotNull(slot);
        Assert.IsNotType<ItemSlotCreative>(slot);
        slot.Itemstack = new ItemStack(bow, 1);
        slot.MarkDirty();
        return slot;
    }

    protected static ItemStack Give(IPlayer player, Item item, int hotbarIndex, int count)
    {
        IInventory hotbar = player.InventoryManager.GetHotbarInventory();
        ItemSlot? slot = hotbar[hotbarIndex];
        Assert.NotNull(slot);
        Assert.IsNotType<ItemSlotCreative>(slot);
        slot.Itemstack = new ItemStack(item, count);
        slot.MarkDirty();
        return slot.Itemstack;
    }

    protected static Item RequireBow(IWorldAccessor world)
    {
        Item? preferred = world.GetItem(new AssetLocation("game:bow-simple"));
        if (preferred is ItemBow found)
        {
            return found;
        }

        foreach (Item item in world.Items)
        {
            if (item is ItemBow && item.Id != 0)
            {
                return item;
            }
        }

        Assert.Fail("No ItemBow is loaded.");
        throw new InvalidOperationException();
    }

    protected static Item RequireArrow(IWorldAccessor world, string? code)
    {
        string preferredCode = string.IsNullOrEmpty(code) ? "game:arrow-flint" : code;
        Item? preferred = world.GetItem(new AssetLocation(preferredCode));
        if (preferred is { Id: > 0 })
        {
            return preferred;
        }

        if (!string.IsNullOrEmpty(code))
        {
            Assert.Fail($"Arrow {code} is not loaded.");
            throw new InvalidOperationException();
        }

        foreach (Item item in world.Items)
        {
            string? path = item?.Code?.Path;
            if (item != null
                && item.Id != 0
                && item.Code?.Domain == "game"
                && path != null
                && path.StartsWith("arrow-", StringComparison.Ordinal))
            {
                return item;
            }
        }

        Assert.Fail("No arrow item is loaded.");
        throw new InvalidOperationException();
    }
}
