using Atlas.Api;
using Atlas.XUnit;
using Prosequor;
using Prosequor.Ability;
using Prosequor.Player;
using Prosequor.Xp;
using Prosequor.Xp.Activity;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace Prosequor.Scenarios;

/// <summary>
/// Collect-XP stamp → buffer enqueue → watch flush (no live hen required).
/// </summary>
public class CollectXpScenarios : AtlasScenarioBase
{
    const string Skill = "husbandry";

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CollectXp")]
    public async Task TryGive_Should_EnqueueStampedEgg_AndFlushPays()
    {
        ITestPlayer joined = await World.JoinPlayer("CollectXpEgg");
        IPlayer player = joined.Player;
        EntityBehaviorProgress progress = RequireBehavior(player);

        ItemStack egg = NewRawEggStack(3);
        CollectXpStamp.Set(egg);
        Assert.True(CollectXpStamp.Has(egg));

        CollectXpBuffer buffer = RequireBuffer();
        buffer.Discard(player.PlayerUID);

        bool given = player.InventoryManager.TryGiveItemstack(egg);
        Assert.True(given, "Expected TryGiveItemstack to accept stamped eggs.");
        Assert.True(
            buffer.Peek(player.PlayerUID, "game:egg-chicken-raw") >= 1
            || buffer.Peek(player.PlayerUID, EventFactBuilder.CodeOf(egg) ?? "") >= 1,
            "Expected stamped give to enqueue collect-XP.");

        // Stamp should be cleared from fully consumed source, or leftovers keep it.
        if (egg.StackSize > 0)
        {
            Assert.True(CollectXpStamp.Has(egg), "Leftover units should keep the stamp.");
        }

        string? eggCode = EventFactBuilder.CodeOf(egg) ?? "game:egg-chicken-raw";
        int pending = Math.Max(
            buffer.Peek(player.PlayerUID, eggCode),
            buffer.Peek(player.PlayerUID, "game:egg-chicken-raw"));
        Assert.True(pending >= 1);
        float expected = ScenarioXp.PlannedDeed(
            World.Api.World,
            Skill,
            player.PlayerUID,
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            CallerIdentities.Hand,
            eggCode,
            outputs: [new Deed.QuantityUnit(eggCode, pending)],
            activity: CollectXpItem.Activity);
        Assert.True(expected > 0f, "PlanPays should grant husbandry XP for stamped egg collect.");

        float before = TotalSkillXp(progress);
        buffer.Flush(World.Api, player.PlayerUID);
        float gained = TotalSkillXp(progress) - before;
        ScenarioXp.AssertPaid(gained, expected, "collect stamped eggs");
        Assert.False(buffer.HasPending(player.PlayerUID), "Flush should clear the bag.");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CollectXp")]
    public async Task TryGive_Should_IgnoreUnstampedEgg()
    {
        ITestPlayer joined = await World.JoinPlayer("CollectXpNoStamp");
        IPlayer player = joined.Player;
        _ = RequireBehavior(player);

        ItemStack egg = NewRawEggStack(2);
        Assert.False(CollectXpStamp.Has(egg));

        CollectXpBuffer buffer = RequireBuffer();
        buffer.Discard(player.PlayerUID);

        bool given = player.InventoryManager.TryGiveItemstack(egg);
        Assert.True(given);
        Assert.False(buffer.HasPending(player.PlayerUID), "Unstamped eggs must not enqueue.");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CollectXp")]
    public async Task Enqueue_Should_MergeSameCode()
    {
        ITestPlayer joined = await World.JoinPlayer("CollectXpMerge");
        IPlayer player = joined.Player;
        _ = RequireBehavior(player);

        CollectXpBuffer buffer = RequireBuffer();
        buffer.Discard(player.PlayerUID);

        ItemStack a = NewRawEggStack(1);
        ItemStack b = NewRawEggStack(2);
        CollectXpStamp.Set(a);
        CollectXpStamp.Set(b);
        Assert.True(player.InventoryManager.TryGiveItemstack(a));
        Assert.True(player.InventoryManager.TryGiveItemstack(b));

        string? code = EventFactBuilder.CodeOf(a) ?? "game:egg-chicken-raw";
        Assert.True(buffer.Peek(player.PlayerUID, code) >= 3, "Same-code pickups should merge.");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CollectXp")]
    public async Task DroppedEgg_Should_EnqueueOnceOnPickup()
    {
        ITestPlayer joined = await World.JoinPlayer("CollectXpDrop");
        IPlayer player = joined.Player;
        _ = RequireBehavior(player);
        player.WorldData.CurrentGameMode = EnumGameMode.Survival;

        ItemStack egg = NewRawEggStack(1);
        CollectXpStamp.Set(egg);
        CollectXpBuffer buffer = RequireBuffer();
        buffer.Discard(player.PlayerUID);
        string eggCode = EventFactBuilder.CodeOf(egg) ?? "game:egg-chicken-raw";

        World.Api.World.SpawnItemEntity(egg, player.Entity.Pos.XYZ.Add(0.4, 0.1, 0));
        await World.Ticks(1);

        EntityItem? dropped = FindStampedEgg(player);
        if (dropped != null)
        {
            EntityBehaviorCollectEntities? collect = player.Entity.GetBehavior<EntityBehaviorCollectEntities>();
            Assert.NotNull(collect);
            Assert.True(collect!.OnFoundCollectible(dropped), "Collecting the dropped egg should succeed.");
            Assert.False(dropped.Alive, "A fully collected egg entity should despawn.");
        }

        Assert.Equal(1, buffer.Peek(player.PlayerUID, eggCode));
        await World.Ticks(3);
        Assert.Equal(1, buffer.Peek(player.PlayerUID, eggCode));
    }

    EntityItem? FindStampedEgg(IPlayer player)
    {
        foreach (Entity entity in World.Api.World.GetEntitiesAround(
                     player.Entity.Pos.XYZ,
                     4f,
                     4f,
                     e => e is EntityItem))
        {
            if (entity is EntityItem item && CollectXpStamp.Has(item.Itemstack))
            {
                return item;
            }
        }

        return null;
    }

    static float TotalSkillXp(EntityBehaviorProgress progress)
    {
        var skill = progress.State.GetOrCreateSkill(Skill);
        return progress.GetSkillXp(Skill) + skill.Accrued;
    }

    static EntityBehaviorProgress RequireBehavior(IPlayer player)
    {
        EntityBehaviorProgress? progress = player.Entity?.GetBehavior<EntityBehaviorProgress>();
        Assert.NotNull(progress);
        return progress!;
    }

    CollectXpBuffer RequireBuffer()
    {
        CollectXpBuffer? buffer = ProsequorModSystem.For(World.Api)?.ActivityWatch?.CollectXp;
        Assert.NotNull(buffer);
        return buffer!;
    }

    ItemStack NewRawEggStack(int size)
    {
        IWorldAccessor world = World.Api.World;
        Item? item = world.GetItem(new AssetLocation("game:egg-chicken-raw"))
            ?? world.GetItem(new AssetLocation("egg-chicken-raw"));
        Assert.NotNull(item);
        return new ItemStack(item, size);
    }
}
