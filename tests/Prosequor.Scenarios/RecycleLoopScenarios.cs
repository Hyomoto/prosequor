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
/// Crafting quantity bonuses stay off reshape, disassembly, and dye recipes.
/// A round trip through a boosted output must not return more than it cost.
/// </summary>
public class RecycleLoopScenarios : AtlasScenarioBase
{
    const int Takes = 24;

    static int nextOffset = 12;

    IWorldAccessor W => World.Api.World;

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "RecycleLoop")]
    public async Task CraftBonuses_Should_SkipExcludedRecipes_AndKeepNormalOnes()
    {
        IPlayer player = await Join("RecycleCraft");
        GrantMaxCraft(player);

        Assert.True(
            PreviewAboveVanilla(player, "claybricks-good-fire", "burnedbrick-fire", "mortar"),
            "Bricklayer should still raise a normal clay-brick craft.");
        Assert.Equal(
            Takes * 2,
            TakeTotal(player, "brickcourse-four-soldier-brown", Takes, "brickcourse-four-running-brown"));
        // Each take crafts one reshape; vanilla output is 2 and the exclusion keeps it there.

        Assert.True(
            TakeTotal(player, "planks-oak-ud", Takes, "plank-oak") > Takes,
            "Framemaker should still raise plank-block crafts.");
        Assert.Equal(
            Takes,
            TakeTotal(player, "plankslab-oak-down-free", Takes, "plankslab-oak-down-free"));

        Assert.True(
            TakeTotal(player, "plank-oak", 8, "log-placed-oak-ud", "saw-copper") > 8 * 12,
            "Carpentry should still raise log-to-plank crafts.");
        Assert.Equal(
            8 * 3,
            TakeTotal(player, "plank-oak", 8, "planks-oak-ud", "saw-copper"));

        ItemStack bricks = Stack("claybricks-good-fire", 4);
        Assert.True(
            CraftMutateOutputStation.ResolveQuantity(player, bricks, 4) > 4f,
            "ResolveQuantity without inputs should still pay Bricklayer.");
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "RecycleLoop")]
    public async Task BarrelDye_Should_SkipQuantityBonus_AndTanningShouldKeepIt()
    {
        IPlayer player = await Join("RecycleBarrel");
        Grant(player, "tailoring", ("tanning", 3));
        Grant(player, "construction", ("material-mixer", 3));

        Assert.True(
            CompleteBarrel(player, leather: 1, liquid: "strongtanninportion", litres: 4, solid: "hide-prepared-medium") > 2,
            "Tanning should still raise a hide-to-leather barrel.");
        for (int i = 0; i < 8; i++)
        {
            Assert.Equal(
                1,
                CompleteBarrel(player, leather: 1, liquid: "dye-blue", litres: 5, solid: "leather-normal-plain"));
            Assert.Equal(
                10,
                CompleteBarrel(player, leather: 10, liquid: "dye-blue", litres: 1, solid: "daubraw-tan"));
        }
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "RecycleLoop")]
    public async Task ConstructionRefund_Should_Fire_OnExactIngredientCraft()
    {
        IPlayer player = await Join("RecycleRefund");
        IPlayerProgress progress = RequireProgress(player);
        progress.SetSkillLevel("construction", 50);

        bool refunded = false;
        for (int i = 0; i < 80 && !refunded; i++)
        {
            LoadNamed(player, "claybricks-good-fire", 1, "burnedbrick-fire", "mortar");
            TakeOnce(player);
            refunded = CountGrid(player, "burnedbrick-fire") + CountGrid(player, "mortar") > 0;
            ClearGrid(player);
        }

        Assert.True(refunded, "Expected the construction refund to restock an exact clay-brick craft.");
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "RecycleLoop")]
    public async Task BoostedCrafts_Should_NotProfit_OnRoundTrip()
    {
        IPlayer player = await Join("RecycleWalk");
        GrantMaxCraft(player);
        RequireProgress(player).SetSkillLevel("construction", 50);

        List<string> profits = [];
        foreach (GridRecipe recipe in W.GridRecipes)
        {
            ItemStack? output = recipe.Output?.ResolvedItemStack;
            if (output?.Collectible?.Code == null || recipe.ResolvedIngredients == null)
            {
                continue;
            }

            if (!TryLoad(player, recipe, crafts: 1))
            {
                continue;
            }

            string? matched = Grid(player)[9].Itemstack?.Collectible?.Code?.ToString();
            if (!string.Equals(matched, output.Collectible.Code.ToString(), StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            Dictionary<string, float> spent = Spent(player);
            if (spent.Count == 0)
            {
                continue;
            }

            string[] inputs = GridCodes(player);
            float produced = CraftMutateOutputStation.ResolveQuantity(
                player,
                Grid(player)[9].Itemstack,
                Math.Max(1, recipe.Output.Quantity),
                inputs);
            Dictionary<string, float> recovered = Recover(output, produced, spent);
            AddRefund(player, output, spent, recovered);

            foreach ((string code, float cost) in spent)
            {
                recovered.TryGetValue(code, out float back);
                if (back > cost + 0.001f)
                {
                    profits.Add($"{recipe.Name}: {code} cost {cost} returned {back}");
                    break;
                }
            }
        }

        Assert.True(profits.Count == 0, "Round trip returned more than it cost:\n" + string.Join("\n", profits.Take(12)));
    }

    void GrantMaxCraft(IPlayer player)
    {
        Grant(player, "construction", ("stonelayer", 3), ("framemaker", 3), ("material-mixer", 3));
        Grant(player, "forestry", ("axe-care", 1), ("seasoned-logger", 1), ("lumberjack", 1), ("carpentry", 3), ("cleansplitter", 3));
        Grant(player, "tailoring", ("threadmaker", 3), ("textile-laborer", 3), ("tanning", 3));
    }

    bool PreviewAboveVanilla(IPlayer player, string output, params string[] ingredients)
    {
        LoadNamed(player, output, 4, ingredients);
        ItemStack preview = Grid(player)[9].Itemstack!;
        int vanilla = CraftMutateOutputStation.TryGetRecipeBase(preview, out int recipeBase)
            ? recipeBase
            : preview.StackSize;
        return preview.StackSize > vanilla;
    }

    int TakeTotal(IPlayer player, string output, int crafts, params string[] ingredients)
    {
        int total = 0;
        for (int i = 0; i < crafts; i++)
        {
            LoadNamed(player, output, 1, ingredients);
            total += TakeOnce(player);
            ClearGrid(player);
        }

        return total;
    }

    int CompleteBarrel(IPlayer player, int leather, string liquid, int litres, string solid)
    {
        BlockEntityBarrel barrel = PlaceBarrel(player);
        barrel.Inventory[0].Itemstack = Stack(solid, leather);
        barrel.Inventory[0].MarkDirty();
        barrel.Inventory[1].Itemstack = Portion(liquid, litres);
        barrel.Inventory[1].MarkDirty();
        Assert.True(barrel.GetCanSeal(player), $"Expected a barrel recipe for {solid} + {liquid}.");
        barrel.OnReceivedClientPacket(player, 1337, null);
        Assert.True(barrel.Sealed);
        barrel.SealedSinceTotalHours = W.Calendar.TotalHours - 1000;
        TickBarrel(barrel);
        Assert.False(barrel.Sealed);
        ItemStack? made = barrel.Inventory[0].Itemstack ?? barrel.Inventory[1].Itemstack;
        Assert.NotNull(made);
        int size = made!.StackSize;
        W.BlockAccessor.SetBlock(0, barrel.Pos);
        return size;
    }

    Dictionary<string, float> Recover(ItemStack output, float produced, Dictionary<string, float> spent)
    {
        Dictionary<string, float> recovered = new(StringComparer.OrdinalIgnoreCase);
        string product = output.Collectible.Code.ToString();
        if (spent.ContainsKey(product))
        {
            recovered[product] = produced;
        }

        foreach (GridRecipe recipe in W.GridRecipes)
        {
            ItemStack? made = recipe.Output?.ResolvedItemStack;
            if (made?.Collectible?.Code == null || recipe.ResolvedIngredients == null)
            {
                continue;
            }

            string madeCode = made.Collectible.Code.ToString();
            if (!spent.ContainsKey(madeCode) || !ConsumesOnly(recipe, product))
            {
                continue;
            }

            float crafts = produced / Math.Max(1, ConsumedOf(recipe, product));
            float back = crafts * Math.Max(1, recipe.Output.Quantity);
            recovered[madeCode] = Math.Max(recovered.GetValueOrDefault(madeCode), back);
        }

        if (output.Block != null)
        {
            foreach (BlockDropItemStack drop in output.Block.Drops ?? [])
            {
                string? code = drop.ResolvedItemstack?.Collectible?.Code?.ToString();
                if (code == null || !spent.ContainsKey(code))
                {
                    continue;
                }

                float qty = drop.ResolvedItemstack!.StackSize * produced;
                recovered[code] = Math.Max(recovered.GetValueOrDefault(code), qty);
            }
        }

        return recovered;
    }

    void AddRefund(
        IPlayer player,
        ItemStack output,
        Dictionary<string, float> spent,
        Dictionary<string, float> recovered)
    {
        if (output.Block == null)
        {
            return;
        }

        CollectionIndex collections = ProsequorModSystem.For(World.Api)!.Collections!.Index;
        if (collections.Contains("recyclable-plank-blocks", output.Collectible.Code.ToString()))
        {
            return;
        }

        bool constructionBase = spent.Keys.Any(code => collections.Contains("construction-base", code));
        if (!constructionBase)
        {
            return;
        }

        float chance = Math.Min(1f, 0.002f * RequireProgress(player).GetSkillLevel("construction"));
        foreach (string code in spent.Keys)
        {
            if (collections.Contains("construction-base", code))
            {
                recovered[code] = recovered.GetValueOrDefault(code) + chance;
            }
        }
    }

    static bool ConsumesOnly(GridRecipe recipe, string product)
    {
        bool sawProduct = false;
        foreach (CraftingRecipeIngredient? ingredient in recipe.ResolvedIngredients!)
        {
            ItemStack? stack = ingredient?.ResolvedItemStack;
            if (stack?.Collectible == null || ingredient!.IsTool)
            {
                continue;
            }

            if (!string.Equals(stack.Collectible.Code.ToString(), product, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            sawProduct = true;
        }

        return sawProduct;
    }

    static int ConsumedOf(GridRecipe recipe, string product)
    {
        int total = 0;
        foreach (CraftingRecipeIngredient? ingredient in recipe.ResolvedIngredients!)
        {
            ItemStack? stack = ingredient?.ResolvedItemStack;
            if (stack?.Collectible == null || ingredient!.IsTool)
            {
                continue;
            }

            if (string.Equals(stack.Collectible.Code.ToString(), product, StringComparison.OrdinalIgnoreCase))
            {
                total += Math.Max(1, ingredient.Quantity);
            }
        }

        return Math.Max(1, total);
    }

    Dictionary<string, float> Spent(IPlayer player)
    {
        Dictionary<string, float> spent = new(StringComparer.OrdinalIgnoreCase);
        InventoryCraftingGrid grid = Grid(player);
        for (int i = 0; i < 9; i++)
        {
            ItemStack? stack = grid[i].Itemstack;
            if (stack?.Collectible == null || grid[i] is ItemSlotCraftingOutput)
            {
                continue;
            }

            if (stack.Collectible.Tool != null)
            {
                continue;
            }

            string code = stack.Collectible.Code.ToString();
            spent[code] = spent.GetValueOrDefault(code) + stack.StackSize;
        }

        return spent;
    }

    string[] GridCodes(IPlayer player)
    {
        List<string> codes = [];
        InventoryCraftingGrid grid = Grid(player);
        for (int i = 0; i < 9; i++)
        {
            string? code = grid[i].Itemstack?.Collectible?.Code?.ToString();
            if (!string.IsNullOrWhiteSpace(code))
            {
                codes.Add(code);
            }
        }

        return codes.ToArray();
    }

    void LoadNamed(IPlayer player, string output, int crafts, params string[] ingredients)
    {
        GridRecipe recipe = W.GridRecipes.First(r =>
            r.Output?.ResolvedItemStack?.Collectible.Code.Path == output
            && ingredients.All(need =>
                r.ResolvedIngredients!.Any(ing => ing?.ResolvedItemStack?.Collectible.Code.Path == need)));
        Assert.True(TryLoad(player, recipe, crafts), $"Could not load recipe for {output}.");
        Assert.Equal(output, Grid(player)[9].Itemstack?.Collectible.Code.Path);
    }

    bool TryLoad(IPlayer player, GridRecipe recipe, int crafts)
    {
        ClearGrid(player);
        if (recipe.ResolvedIngredients == null || recipe.Width <= 0)
        {
            return false;
        }

        InventoryCraftingGrid grid = Grid(player);
        for (int i = 0; i < recipe.ResolvedIngredients.Length; i++)
        {
            CraftingRecipeIngredient? ingredient = recipe.ResolvedIngredients[i];
            if (ingredient?.ResolvedItemStack == null)
            {
                continue;
            }

            int slot = i / recipe.Width * 3 + i % recipe.Width;
            if (slot < 0 || slot >= 9)
            {
                return false;
            }

            ItemStack stack = ingredient.ResolvedItemStack.Clone();
            stack.StackSize = Math.Max(1, ingredient.Quantity) * crafts;
            grid[slot].Itemstack = stack;
        }

        grid.OnItemSlotModified(grid[0]);
        return grid[9].Itemstack?.Collectible != null;
    }

    int TakeOnce(IPlayer player)
    {
        DummySlot sink = new();
        ItemStackMoveOperation op = new(W, EnumMouseButton.Left, EnumModifierKey.SHIFT,
            EnumMergePriority.AutoMerge, 999) { ActingPlayer = player };
        Grid(player)[9].TryPutInto(sink, ref op);
        return sink.StackSize;
    }

    static int CountGrid(IPlayer player, string path) =>
        Enumerable.Range(0, 9)
            .Select(i => Grid(player)[i].Itemstack)
            .Where(stack => stack?.Collectible.Code.Path == path)
            .Sum(stack => stack!.StackSize);

    void ClearGrid(IPlayer player)
    {
        InventoryCraftingGrid grid = Grid(player);
        for (int i = 0; i < grid.Count; i++)
        {
            grid[i].Itemstack = null;
        }
    }

    BlockEntityBarrel PlaceBarrel(IPlayer player)
    {
        int offset = nextOffset;
        nextOffset += 3;
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(offset, 1, 0);
        Block? soil = W.GetBlock(new AssetLocation("game:soil-medium-none"));
        Assert.NotNull(soil);
        W.BlockAccessor.SetBlock(soil!.BlockId, pos.DownCopy());
        W.BlockAccessor.SetBlock(0, pos);
        Block? barrelBlock = W.GetBlock(new AssetLocation("game:barrel-burned"))
            ?? W.GetBlock(new AssetLocation("game:barrel"));
        Assert.NotNull(barrelBlock);
        W.BlockAccessor.SetBlock(barrelBlock!.BlockId, pos);
        Assert.True(W.BlockAccessor.GetBlockEntity(pos) is BlockEntityBarrel, "Expected a barrel.");
        return (BlockEntityBarrel)W.BlockAccessor.GetBlockEntity(pos);
    }

    static void TickBarrel(BlockEntityBarrel barrel)
    {
        MethodInfo? tick = typeof(BlockEntityBarrel).GetMethod(
            "OnEvery3Second",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(tick);
        tick!.Invoke(barrel, [3f]);
    }

    ItemStack Portion(string code, int litres)
    {
        ItemStack stack = Stack(code, 1);
        int perLitre = stack.Collectible.Attributes?["waterTightContainerProps"]?["itemsPerLitre"].AsInt(1) ?? 1;
        stack.StackSize = Math.Max(1, litres * Math.Max(1, perLitre));
        return stack;
    }

    ItemStack Stack(string code, int size = 1)
    {
        AssetLocation loc = new("game", code);
        CollectibleObject? obj = (CollectibleObject?)W.GetItem(loc) ?? W.GetBlock(loc);
        Assert.True(obj != null, $"Missing {loc}.");
        return new ItemStack(obj, size);
    }

    static InventoryCraftingGrid Grid(IPlayer player) =>
        (InventoryCraftingGrid)player.InventoryManager.GetOwnInventory(GlobalConstants.craftingInvClassName);

    async Task<IPlayer> Join(string name)
    {
        ITestPlayer joined = await World.JoinPlayer(name);
        joined.Player.WorldData.CurrentGameMode = EnumGameMode.Survival;
        return joined.Player;
    }

    static IPlayerProgress RequireProgress(IPlayer player)
    {
        IPlayerProgress? progress = ProsequorModSystem.GetProgress(player);
        Assert.NotNull(progress);
        return progress!;
    }

    static void Grant(IPlayer player, string skill, params (string Node, int Tiers)[] nodes)
    {
        IPlayerProgress progress = RequireProgress(player);
        progress.AddUnlockPoints(80);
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
