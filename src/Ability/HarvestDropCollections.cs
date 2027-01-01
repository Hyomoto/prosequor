using Prosequor.Ability.Hooks;
using Vintagestory.API.Common;
using Vintagestory.GameContent;

namespace Prosequor.Ability;

/// <summary>
/// Fills drop collections from the drop tables blocks declare, so yield bonuses follow
/// modded produce and leave out the plant itself (cuttings, bushes, re-plantable trunks).
/// </summary>
public static class HarvestDropCollections
{
    public const string HarvestedProduceTag = "harvested-produce";
    public const string FelledDropsTag = "felled-drops";

    public static void Fill(ICoreAPI api, CollectionIndex index)
    {
        index.EnsureKey(HarvestedProduceTag);
        index.EnsureKey(FelledDropsTag);

        IWorldAccessor world = api.World;
        foreach (Block block in world.Blocks)
        {
            if (block?.Code == null || block.Id == 0)
            {
                continue;
            }

            if (index.Contains(AbilityBootstrap.BerryBushTag, block.Code.ToString())
                || AbilityBootstrap.IsBerryBushBlock(block))
            {
                AddProduce(world, index, block.GetBehavior<BlockBehaviorFruitingBush>()?.harvestedStacks);
                AddProduce(world, index, block.GetBehavior<BlockBehaviorHarvestable>()?.harvestedStacks);
            }

            if (block is BlockFruitTreeBranch { TypeProps: not null } branch)
            {
                foreach (FruitTreeTypeProperties props in branch.TypeProps.Values)
                {
                    AddProduce(world, index, props?.FruitStacks);
                }
            }

            if (BlockBreakClassification.IsFellingWood(block) && block.Drops != null)
            {
                foreach (BlockDropItemStack drop in block.Drops)
                {
                    CollectibleObject? dropped = Resolve(world, drop);
                    if (dropped?.Code == null
                        || (dropped is Block droppedBlock && BlockBreakClassification.IsFellingWood(droppedBlock)))
                    {
                        continue;
                    }

                    index.AddCode(FelledDropsTag, dropped.Code.ToString());
                }
            }
        }
    }

    static void AddProduce(IWorldAccessor world, CollectionIndex index, BlockDropItemStack[]? stacks)
    {
        if (stacks == null)
        {
            return;
        }

        foreach (BlockDropItemStack stack in stacks)
        {
            string? code = Resolve(world, stack)?.Code?.ToString();
            if (code == null
                || index.Contains(AbilityBootstrap.BerryBushTag, code)
                || index.Contains(AbilityBootstrap.FruitTreeTag, code))
            {
                continue;
            }

            index.AddCode(HarvestedProduceTag, code);
        }
    }

    static CollectibleObject? Resolve(IWorldAccessor world, BlockDropItemStack? drop)
    {
        if (drop?.ResolvedItemstack?.Collectible is CollectibleObject resolved)
        {
            return resolved;
        }

        if (drop?.Code == null)
        {
            return null;
        }

        return drop.Type == EnumItemClass.Block ? world.GetBlock(drop.Code) : world.GetItem(drop.Code);
    }
}
