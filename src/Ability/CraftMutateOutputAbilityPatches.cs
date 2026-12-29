using HarmonyLib;
using Prosequor.Xp;
using Prosequor.Xp.Adapters;
using Vintagestory.API.Common;
using Vintagestory.Common;

namespace Prosequor.Ability;

/// <summary>
/// Snapshots crafting-grid ingredients, stamps last-craft, and awards craft XP on successful take.
/// Craft count comes from <see cref="InventoryCraftingGrid.ConsumeIngredients"/> calls during the
/// take — vanilla shift multi-craft (<c>CraftMany</c>) does not return total moved quantity.
/// </summary>
[HarmonyPatch(typeof(ItemSlotCraftingOutput), nameof(ItemSlotCraftingOutput.TryPutInto))]
public static class CraftMutateOutputAbilityPatches
{
    [ThreadStatic]
    static ItemStack? takeOutput;

    [HarmonyPrefix]
    public static void TryPutIntoPrefix(ItemSlotCraftingOutput __instance)
    {
        takeOutput = null;
        CraftTakeScope.Begin();

        InventoryBase? inv = __instance?.Inventory;
        IWorldAccessor? world = inv?.Api?.World;
        if (world == null || world.Side != EnumAppSide.Server)
        {
            CraftGridScope.Push(Array.Empty<ItemStack>());
            return;
        }

        ItemStack? preview = null;
        if (inv != null && inv.Count > 0)
        {
            preview = inv[inv.Count - 1]?.Itemstack;
        }

        CraftGridScope.Push(CraftGridScope.CaptureIngredients(inv), preview?.Clone());

        IPlayer? player = null;
        if (inv is InventoryBasePlayer playerInv)
        {
            player = playerInv.Player;
        }

        ItemStack? output = null;
        if (inv != null && inv.Count > 0)
        {
            output = inv[inv.Count - 1]?.Itemstack;
        }

        takeOutput = output?.Clone();
        LastCraftStation.Remember(player, output);
    }

    [HarmonyPostfix]
    public static void TryPutIntoPostfix(
        ItemSlotCraftingOutput __instance,
        ItemSlot sinkSlot,
        int __result)
    {
        try
        {
            InventoryBase? inv = __instance?.Inventory;
            IWorldAccessor? world = inv?.Api?.World;
            if (world == null || world.Side != EnumAppSide.Server)
            {
                return;
            }

            IPlayer? player = null;
            if (inv is InventoryBasePlayer playerInv)
            {
                player = playerInv.Player;
            }

            if (player == null || takeOutput == null)
            {
                return;
            }

            // Prefer consume count: CraftMany returns only the last iteration's MovedQuantity.
            int craftCount = CraftTakeScope.ConsumeCount;
            if (craftCount <= 0)
            {
                // No full recipe completion (e.g. leftovers-only take) → no XP / yield.
                return;
            }

            if (__result > 0 && sinkSlot != null)
            {
                CraftMutateOutputStation.ApplyTakeYield(player, sinkSlot, takeOutput, craftCount);
            }

            CraftXpAdapter? adapter = ProsequorModSystem.For(world.Api)?.CraftXp;
            if (adapter == null)
            {
                return;
            }

            int beforeUnits = 0;
            if (CraftGridScope.TryGet(out IReadOnlyList<ItemStack> before))
            {
                beforeUnits = CraftXpAdapter.SumTotalUnits(before);
            }

            int afterUnits = CraftXpAdapter.SumIngredientUnitsInGrid(inv!);
            int consumed = Math.Max(0, beforeUnits - afterUnits);
            int unitsPerCraft = XpGrantFormulas.UnitsPerCraft(consumed, craftCount);

            adapter.NotifyTake(player, takeOutput, unitsPerCraft, craftCount);
        }
        finally
        {
            takeOutput = null;
        }
    }

    [HarmonyFinalizer]
    public static void TryPutIntoFinalizer()
    {
        takeOutput = null;
        CraftTakeScope.End();
        CraftGridScope.Pop();
    }
}

/// <summary>
/// Marks craft consume for item-interaction craft verb, counts multi-craft completions, then runs refund.
/// Refunds read a snapshot taken before this one consume. The per-take <see cref="CraftGridScope"/>
/// snapshot spans a whole shift multi-craft, so measuring against it would count earlier crafts too.
/// </summary>
[HarmonyPatch(typeof(InventoryCraftingGrid), "ConsumeIngredients")]
public static class CraftConsumeIngredientsScopePatch
{
    [HarmonyPrefix]
    public static void Prefix(InventoryCraftingGrid __instance, out ConsumeRefundState? __state)
    {
        CraftConsumeScope.Push();
        if (!CraftTakeScope.IsActive || __instance?.Api?.World?.Side != EnumAppSide.Server)
        {
            __state = null;
            return;
        }

        ItemStack? output = null;
        if (__instance.Count > 0)
        {
            output = __instance[__instance.Count - 1]?.Itemstack?.Clone();
        }

        // Vanilla moves the crafted stack off the grid before ConsumeIngredients.
        if (output == null)
        {
            CraftGridScope.TryGetOutput(out output);
            output = output?.Clone();
        }

        __state = new ConsumeRefundState
        {
            Ingredients = CraftGridScope.CaptureIngredients(__instance),
            Output = output
        };
    }

    [HarmonyPostfix]
    public static void Postfix(InventoryCraftingGrid __instance, ConsumeRefundState? __state)
    {
        CraftTakeScope.NoteConsume();

        if (__state == null || __instance?.Api?.World?.Side != EnumAppSide.Server)
        {
            return;
        }

        IPlayer? player = null;
        if (__instance is InventoryBasePlayer playerInv)
        {
            player = playerInv.Player;
        }

        if (player == null)
        {
            return;
        }

        CraftMutateOutputStation.TryRefundIngredients(player, __instance, __state.Ingredients, __state.Output);
    }

    [HarmonyFinalizer]
    public static void Finalizer() => CraftConsumeScope.Pop();
}

/// <summary>Ingredients and crafted output captured before one <c>ConsumeIngredients</c>.</summary>
public sealed class ConsumeRefundState
{
    public required ItemStack[] Ingredients { get; init; }
    public ItemStack? Output { get; init; }
}
