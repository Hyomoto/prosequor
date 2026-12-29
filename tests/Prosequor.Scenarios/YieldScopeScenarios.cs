using System.Reflection;
using Atlas.Api;
using Atlas.XUnit;
using Prosequor.Ability;
using Prosequor.Ability.Hooks;
using Prosequor.Player;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Xunit;

namespace Prosequor.Scenarios;

/// <summary>
/// Yield bonuses and refunds stay inside their intended scope: one refund per craft,
/// one press bonus per fruit, and no extra copies of the plant that was just placed.
/// </summary>
public class YieldScopeScenarios : AtlasScenarioBase
{
    const int Rolls = 100;

    IWorldAccessor W => World.Api.World;

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "YieldScope")]
    public async Task Spinthrifty_Should_MeasureEachCraft_When_ShiftCrafting()
    {
        IPlayer player = await Join("ScopeRefund");
        Grant(player, "tailoring", ("threadmaker", 1), ("textile-laborer", 1), ("clothesmending", 1),
            ("tailor", 1), ("spinthrifty", 2));

        // One twine per craft: retain 1 leaves nothing to refund.
        LoadGrid(player, "bomb-ore", crafts: 8);
        Assert.Equal(64, ShiftCraft(player));
        Assert.Equal(0, LeftInGrid(player, "flaxtwine"));

        // Two twine per craft: each craft refunds one.
        LoadGrid(player, "bandage-clean", crafts: 8);
        Assert.Equal(16, ShiftCraft(player));
        Assert.Equal(8, LeftInGrid(player, "flaxtwine"));
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "YieldScope")]
    public async Task PerfectPresser_Should_NotRescale_ReinsertedMash()
    {
        IPlayer player = await Join("ScopePress");
        Grant(player, "cooking", ("brewing-expertise", 1), ("perfect-presser", 3));

        BlockPos pos = Place(player, "fruitpress-ns");
        var press = (BlockEntityFruitPress)W.BlockAccessor.GetBlockEntity(pos);
        MethodInfo? interact = typeof(BlockEntityFruitPress).GetMethod(
            "InteractMashContainer", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(interact);
        var sel = new BlockSelection { Position = pos, Face = BlockFacing.UP, HitPosition = new Vec3d(0.5, 0.5, 0.5) };
        ItemSlot hand = player.InventoryManager.ActiveHotbarSlot;

        ItemStack apples = Stack("fruit-redapple", 4);
        double vanilla = 4 * press.getJuiceableProps(apples).LitresPerItem!.Value;
        hand.Itemstack = apples;
        Assert.True((bool)interact!.Invoke(press, [player, sel])!);
        double boosted = Litres(press);
        Assert.True(boosted > vanilla + 0.01, $"Fresh fruit should gain the bonus, got {boosted} from {vanilla}.");

        ItemStack mash = press.MashSlot.Itemstack.Clone();
        hand.Itemstack = null;
        Assert.True((bool)interact.Invoke(press, [player, sel])!);
        Assert.True(press.MashSlot.Empty);

        hand.Itemstack = mash;
        Assert.True((bool)interact.Invoke(press, [player, sel])!);
        Assert.Equal(boosted, Litres(press), precision: 4);
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "YieldScope")]
    public async Task FarmingYield_Should_BoostProduce_AndNotThePlant()
    {
        IPlayer player = await Join("ScopeFarm");
        Grant(player, "farming", ("seed-bank", 1), ("fieldexpertise", 1), ("farmhand", 1), ("repotting", 1),
            ("greenthumb", 3), ("fruit-picker", 2), ("berrygrower", 2));

        CollectionIndex collections = ProsequorModSystem.For(World.Api)!.Collections!.Index;
        Assert.True(collections.Contains(HarvestDropCollections.HarvestedProduceTag, "game:vegetable-olive"));
        Assert.False(collections.Contains(HarvestDropCollections.HarvestedProduceTag, "game:fruittree-cutting"));

        Assert.Equal(Rolls, BreakTotal(player, "fruitingbushcutting-blueberry-free", "fruitingbushcutting-blueberry-free"));
        Assert.Equal(Rolls, BreakTotal(player, "smallberrybush-blueberry-empty", "smallberrybush-blueberry-empty"));
        Assert.Equal(Rolls, BreakTotal(player, "fruittree-cutting", "fruittree-cutting"));
        Assert.Equal(Rolls, BreakTotal(player, "crop-carrot-1", "seeds-carrot", floor: "farmland-dry-medium"));

        Assert.True(HarvestTotal(player, "fruitingbush-grown-blueberry-free", "fruit-blueberry") > Rolls);
        Assert.True(HarvestTotal(player, "fruittree-branch", "fruit-redapple") > Rolls);
        Assert.True(HarvestTotal(player, "crop-carrot-7", "vegetable-carrot") > Rolls);
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "YieldScope")]
    public async Task ForestryYield_Should_NeedFelling_AndSkipCuttings()
    {
        IPlayer player = await Join("ScopeForest");
        Grant(player, "forestry", ("seasoned-logger", 3), ("axe-care", 1), ("sapjack", 1));
        player.InventoryManager.ActiveHotbarSlot.Itemstack = Stack("axe-felling-copper");

        Assert.Equal(0, BreakTotal(player, "log-placed-pine-ud", "resin", rolls: 1000));
        Assert.True(BreakTotal(player, "log-grown-pine-ud", "resin", rolls: 1000, felled: true) > 0);
        Assert.True(BreakTotal(player, "log-grown-oak-ud", "log-placed-oak-ud", felled: true) > Rolls);
        Assert.Equal(Rolls, BreakTotal(player, "fruittree-cutting", "fruittree-cutting", felled: true));
    }

    int BreakTotal(IPlayer player, string block, string drop, int rolls = Rolls, bool felled = false,
        string floor = "soil-medium-none")
    {
        BlockPos pos = Place(player, block, floor);
        Block placed = W.BlockAccessor.GetBlock(pos);
        if (felled)
        {
            TreeFellScope.Begin();
            TreeFellScope.Note([pos]);
        }

        try
        {
            int total = 0;
            for (int i = 0; i < rolls; i++)
            {
                total += placed.GetDrops(W, pos, player)
                    .Where(d => d?.Collectible.Code.Path == drop)
                    .Sum(d => d.StackSize);
            }

            return total;
        }
        finally
        {
            if (felled)
            {
                TreeFellScope.End();
            }

            W.BlockAccessor.SetBlock(0, pos);
        }
    }

    int HarvestTotal(IPlayer player, string block, string drop)
    {
        BlockPos pos = Place(player, block);
        Block placed = W.BlockAccessor.GetBlock(pos);
        AbilityAction fact = DropsFactBuilder.ForHarvest(player, placed, pos);
        int total = 0;
        for (int i = 0; i < Rolls; i++)
        {
            total += DropsStation.RunOneStack(W, player, Stack(drop), fact, placed, pos)?.StackSize ?? 0;
        }

        W.BlockAccessor.SetBlock(0, pos);
        return total;
    }

    BlockPos Place(IPlayer player, string block, string floor = "soil-medium-none")
    {
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(2, 0, 0);
        W.BlockAccessor.SetBlock(Stack(floor).Block.BlockId, pos.DownCopy());
        W.BlockAccessor.SetBlock(0, pos);
        W.BlockAccessor.SetBlock(Stack(block).Block.BlockId, pos);
        return pos;
    }

    void LoadGrid(IPlayer player, string output, int crafts)
    {
        InventoryCraftingGrid grid = Grid(player);
        for (int i = 0; i < 9; i++)
        {
            grid[i].Itemstack = null;
        }

        GridRecipe recipe = W.GridRecipes.First(r =>
            r.Output?.ResolvedItemStack?.Collectible.Code.Path == output
            && r.ResolvedIngredients!.Any(ing => ing?.ResolvedItemStack?.Collectible.Code.Path == "flaxtwine"));
        for (int i = 0; i < recipe.ResolvedIngredients!.Length; i++)
        {
            CraftingRecipeIngredient? ing = recipe.ResolvedIngredients[i];
            if (ing == null)
            {
                continue;
            }

            ItemStack stack = ing.ResolvedItemStack?.Clone() ?? Stack("linen-normal-down");
            stack.StackSize = ing.Quantity * crafts;
            grid[i / recipe.Width * 3 + i % recipe.Width].Itemstack = stack;
        }

        grid.OnItemSlotModified(grid[0]);
        Assert.Equal(output, grid[9].Itemstack?.Collectible.Code.Path);
    }

    int ShiftCraft(IPlayer player)
    {
        var sink = new DummySlot();
        var op = new ItemStackMoveOperation(W, EnumMouseButton.Left, EnumModifierKey.SHIFT,
            EnumMergePriority.AutoMerge, 999) { ActingPlayer = player };
        Grid(player)[9].TryPutInto(sink, ref op);
        return sink.StackSize;
    }

    static int LeftInGrid(IPlayer player, string code) =>
        Enumerable.Range(0, 9)
            .Select(i => Grid(player)[i])
            .Where(slot => slot.Itemstack?.Collectible.Code.Path == code)
            .Sum(slot => slot.StackSize);

    static InventoryCraftingGrid Grid(IPlayer player) =>
        (InventoryCraftingGrid)player.InventoryManager.GetOwnInventory(GlobalConstants.craftingInvClassName);

    static double Litres(BlockEntityFruitPress press) =>
        press.MashSlot.Itemstack.Attributes.GetDouble("juiceableLitresLeft");

    ItemStack Stack(string code, int size = 1)
    {
        var loc = new AssetLocation("game", code);
        CollectibleObject? obj = (CollectibleObject?)W.GetItem(loc) ?? W.GetBlock(loc);
        Assert.True(obj != null, $"Missing {loc}.");
        return new ItemStack(obj, size);
    }

    async Task<IPlayer> Join(string name)
    {
        ITestPlayer joined = await World.JoinPlayer(name);
        joined.Player.WorldData.CurrentGameMode = EnumGameMode.Survival;
        return joined.Player;
    }

    static void Grant(IPlayer player, string skill, params (string Node, int Tiers)[] nodes)
    {
        IPlayerProgress? progress = ProsequorModSystem.GetProgress(player);
        Assert.NotNull(progress);
        progress!.AddUnlockPoints(50);
        progress.SetPlayerLevel(50);
        progress.SetSkillLevel(skill, 100);
        foreach ((string node, int tiers) in nodes)
        {
            for (int i = 0; i < tiers; i++)
            {
                Assert.True(progress.GrantUnlock(skill, node), $"Could not grant {skill}/{node}.");
            }
        }
    }
}
