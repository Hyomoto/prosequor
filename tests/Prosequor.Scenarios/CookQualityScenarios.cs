using Atlas.Api;
using Atlas.XUnit;
using Prosequor.Ability;
using Prosequor.Player;
using System.Reflection;
using Vintagestory.API.Common;
using Vintagestory.API.Config;
using Vintagestory.API.MathTools;
using Vintagestory.Common;
using Vintagestory.GameContent;
using Xunit;

namespace Prosequor.Scenarios;

/// <summary>
/// Firepit cook completion: process starter, cooking XP, quality roll, then
/// meal pots keep pedigree until serve while non-serve products take it immediately.
/// Payout cases also cover cattail roast, pot ingredient counts, a second meal,
/// oven loaves, dough crafting, pie assembly, and fruit-press juice.
/// </summary>
public class CookQualityScenarios : AtlasScenarioBase
{
    const string Skill = "cooking";

    static int nextOffset = 4;

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task MealPot_Should_PayAndRollOnFinish_And_PreserveUntilServe()
    {
        ITestPlayer joined = await World.JoinPlayer("CookMeal");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);

        Block pot = RequireBlock("game:claypot-blue-fired", "claypot-blue-fired");
        Item grain = RequireItem("game:grain-spelt", "grain-spelt");
        firepit.inputSlot.Itemstack = new ItemStack(pot, 1);
        firepit.inputSlot.MarkDirty();
        Assert.True(firepit.otherCookingSlots.Length >= 2, "Expected firepit cooking slots.");
        // Porridge grain minQuantity is slot count, not stack size.
        firepit.otherCookingSlots[0].Itemstack = new ItemStack(grain, 1);
        firepit.otherCookingSlots[1].Itemstack = new ItemStack(grain, 1);
        firepit.otherCookingSlots[0].MarkDirty();
        firepit.otherCookingSlots[1].MarkDirty();

        float before = TotalCookingXp(cook);
        firepit.smeltItems();

        ItemStack? cooked = firepit.outputSlot.Itemstack;
        Assert.NotNull(cooked);
        Assert.Contains("cooked", cooked!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            string.IsNullOrEmpty(CraftAttribution.TryGetMakerUid(cooked)),
            "Anonymous pot must not gain Created By from the cook.");
        Assert.True(CraftAttribution.HasContributor(cooked, cook.PlayerUID));
        AssertCookQuality(cooked, "cooked pot");
        float gained = TotalCookingXp(cook) - before;
        int servings = MealServings(cooked);
        float expected = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            cooked,
            servings,
            ingredients: 2,
            caller: EventFactBuilder.CodeOf(pot));
        ScenarioXp.AssertPaid(gained, expected, $"cooked pot ({servings} servings, 2 ingredients)");

        Block bowl = RequireBlock("game:bowl-blue-fired", "bowl-blue-fired");
        ItemSlot potSlot = new DummySlot(cooked);
        ItemSlot bowlSlot = new DummySlot(new ItemStack(bowl, 1));
        var container = (BlockCookedContainerBase)cooked.Collectible;
        bool served = container.ServeIntoStack(bowlSlot, potSlot, World.Api.World);
        Assert.True(served, "Expected ServeIntoStack to mint a meal bowl.");
        ItemStack? meal = bowlSlot.Itemstack;
        Assert.NotNull(meal);
        Assert.Contains("meal", meal!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.True(
            string.IsNullOrEmpty(CraftAttribution.TryGetMakerUid(meal)),
            "Serve must not stamp the cook as the bowl's Created By.");
        Assert.True(CraftAttribution.HasContributor(meal, cook.PlayerUID));
        AssertQualityCopied(cooked, meal, "served meal");
        Assert.True(
            string.IsNullOrEmpty(CraftAttribution.TryGetMakerUid(potSlot.Itemstack)),
            "Serve must not stamp the cook as the pot's Created By.");
        EmptyPot(container, potSlot, bowlSlot, World.Api.World);
        Assert.True(string.IsNullOrEmpty(CraftAttribution.TryGetMakerUid(potSlot.Itemstack)));
        Assert.False(CraftAttribution.HasContributor(potSlot.Itemstack, cook.PlayerUID));
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task MealServe_Should_KeepPotAndBowlMakers_And_CreditCookAsContributor()
    {
        const string potterA = "potter-a";
        const string potterC = "potter-c";
        ITestPlayer joined = await World.JoinPlayer("CookMealCredit");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);

        Block pot = RequireBlock("game:claypot-blue-fired", "claypot-blue-fired");
        Item grain = RequireItem("game:grain-spelt", "grain-spelt");
        ItemStack potStack = new ItemStack(pot, 1);
        CraftAttribution.StampMakerUid(potStack, potterA);
        firepit.inputSlot.Itemstack = potStack;
        firepit.inputSlot.MarkDirty();
        Assert.True(firepit.otherCookingSlots.Length >= 2, "Expected firepit cooking slots.");
        firepit.otherCookingSlots[0].Itemstack = new ItemStack(grain, 1);
        firepit.otherCookingSlots[1].Itemstack = new ItemStack(grain, 1);
        firepit.otherCookingSlots[0].MarkDirty();
        firepit.otherCookingSlots[1].MarkDirty();

        firepit.smeltItems();

        ItemStack? cooked = firepit.outputSlot.Itemstack;
        Assert.NotNull(cooked);
        Assert.Equal(potterA, CraftAttribution.TryGetMakerUid(cooked));
        Assert.True(CraftAttribution.HasContributor(cooked, cook.PlayerUID));
        Assert.False(
            string.Equals(CraftAttribution.TryGetMakerUid(cooked), cook.PlayerUID, StringComparison.Ordinal),
            "Cook must not replace the potter as Created By.");
        AssertCookQuality(cooked!, "cooked pot");

        Block bowl = RequireBlock("game:bowl-blue-fired", "bowl-blue-fired");
        ItemStack bowlStack = new ItemStack(bowl, 1);
        CraftAttribution.StampMakerUid(bowlStack, potterC);
        ItemSlot potSlot = new DummySlot(cooked);
        ItemSlot bowlSlot = new DummySlot(bowlStack);
        var container = (BlockCookedContainerBase)cooked!.Collectible;
        bool served = container.ServeIntoStack(bowlSlot, potSlot, World.Api.World);
        Assert.True(served, "Expected ServeIntoStack to mint a meal bowl.");
        ItemStack? meal = bowlSlot.Itemstack;
        Assert.NotNull(meal);
        Assert.Equal(potterC, CraftAttribution.TryGetMakerUid(meal));
        Assert.True(CraftAttribution.HasContributor(meal, cook.PlayerUID));
        AssertContributorWeight(meal!, cook.PlayerUID, 1);
        AssertQualityCopied(cooked, meal!, "served meal");
        Assert.Equal(potterA, CraftAttribution.TryGetMakerUid(potSlot.Itemstack));
        EmptyPot(container, potSlot, bowlSlot, World.Api.World);
        Assert.Equal(potterA, CraftAttribution.TryGetMakerUid(potSlot.Itemstack));
        Assert.False(
            CraftAttribution.HasContributor(potSlot.Itemstack, cook.PlayerUID),
            "Emptying the pot must drop the cook and keep the potter.");
        Assert.False(MealHostCredit.StillHasMeal(potSlot.Itemstack));
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task MealServe_Should_KeepCrockMaker_And_CreditCookAsContributor()
    {
        const string potter = "crock-potter";
        ITestPlayer joined = await World.JoinPlayer("CookCrock");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);
        Block pot = RequireBlock("game:claypot-blue-fired", "claypot-blue-fired");
        Item grain = RequireItem("game:grain-spelt", "grain-spelt");
        firepit.inputSlot.Itemstack = new ItemStack(pot, 1);
        firepit.inputSlot.MarkDirty();
        firepit.otherCookingSlots[0].Itemstack = new ItemStack(grain, 1);
        firepit.otherCookingSlots[1].Itemstack = new ItemStack(grain, 1);
        firepit.smeltItems();

        ItemStack? cooked = firepit.outputSlot.Itemstack;
        Assert.NotNull(cooked);
        Block crock = RequireBlock("game:crock-blue-fired", "crock-blue-fired");
        ItemStack crockStack = new ItemStack(crock, 1);
        CraftAttribution.StampMakerUid(crockStack, potter);
        ItemSlot potSlot = new DummySlot(cooked);
        ItemSlot crockSlot = new DummySlot(crockStack);
        var container = (BlockCookedContainerBase)cooked!.Collectible;
        bool served = container.ServeIntoStack(crockSlot, potSlot, World.Api.World);
        Assert.True(served, "Expected ServeIntoStack to fill the crock.");
        ItemStack? filled = crockSlot.Itemstack;
        Assert.NotNull(filled);
        Assert.Equal(potter, CraftAttribution.TryGetMakerUid(filled));
        Assert.True(CraftAttribution.HasContributor(filled, cook.PlayerUID));
        AssertQualityCopied(cooked, filled!, "crock meal");
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task SmeltedMeat_Should_StampValuesImmediately()
    {
        ITestPlayer joined = await World.JoinPlayer("CookMeat");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);

        Item raw = RequireItem("game:redmeat-raw", "redmeat-raw");
        firepit.inputSlot.Itemstack = new ItemStack(raw, 4);
        firepit.inputSlot.MarkDirty();

        float before = TotalCookingXp(cook);
        float miningBefore = ScenarioXp.TotalSkill(cook, "mining");
        firepit.smeltItems();

        ItemStack? cooked = firepit.outputSlot.Itemstack;
        Assert.NotNull(cooked);
        Assert.Equal("redmeat-cooked", cooked!.Collectible.Code.Path);
        Assert.Equal(1, cooked.StackSize);
        Assert.Equal(3, firepit.inputSlot.Itemstack?.StackSize);
        AssertPedigree(cooked, cook.PlayerUID, "smelted meat");
        float one = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            cooked,
            quantity: 1,
            ingredients: 1,
            caller: EventFactBuilder.CodeOf(firepit.Block));
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, one, "first roast from a stack of 4");

        string? grade = null;
        if (ItemAffixes.TryGetQuality(cooked, out ItemAffixEntry firstGrade))
        {
            grade = firstGrade.LangKey;
        }

        firepit.smeltItems();
        Assert.Equal(2, firepit.outputSlot.Itemstack?.StackSize);
        Assert.Equal(2, firepit.inputSlot.Itemstack?.StackSize);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, one * 2, "second roast still pays one item");
        if (grade != null)
        {
            Assert.True(ItemAffixes.TryGetQuality(firepit.outputSlot.Itemstack, out ItemAffixEntry secondGrade));
            Assert.Equal(grade, secondGrade.LangKey);
        }

        Assert.Equal(miningBefore, ScenarioXp.TotalSkill(cook, "mining"));
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task FirepitSmelt_Should_NotPayMining_ForANuggetStack()
    {
        ITestPlayer joined = await World.JoinPlayer("CookNugget");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);
        Item nugget = RequireItem("game:nugget-nativecopper", "nugget-nativecopper");
        firepit.inputSlot.Itemstack = new ItemStack(nugget, 8);
        firepit.inputSlot.MarkDirty();

        float miningBefore = ScenarioXp.TotalSkill(cook, "mining");
        float cookingBefore = TotalCookingXp(cook);
        firepit.smeltItems();

        Assert.Equal(miningBefore, ScenarioXp.TotalSkill(cook, "mining"));
        Assert.Equal(cookingBefore, TotalCookingXp(cook));
        Assert.True(
            (firepit.inputSlot.Itemstack?.StackSize ?? 0) >= 7,
            "The unsmelted nuggets must still be in the input.");
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task OvenBake_Should_PayPartBaked_And_StampQualityOnlyAtPerfect()
    {
        ITestPlayer joined = await World.JoinPlayer("CookOven");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityOven oven = PlaceOven(cook);
        OvenCookStarterStation.NoteInteractor(oven, cook);
        Item dough = RequireItem("game:dough-spelt", "dough-spelt");
        Assert.True(oven.Inventory.Count > 0, "Expected an oven inventory.");
        int slot = 0;
        oven.Inventory[slot].Itemstack = new ItemStack(dough, 1);
        oven.Inventory[slot].MarkDirty();

        float before = TotalCookingXp(cook);
        Assert.True(
            BakeUntil(oven, slot, "partbaked"),
            "Expected the oven to turn dough into part-baked bread.");
        ItemStack? part = oven.Inventory[slot].Itemstack;
        Assert.NotNull(part);
        Assert.Contains("partbaked", part!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.False(CookQualityStation.IsOvenFinished(World.Api.World, part));
        AssertNoCookQuality(part, "part-baked loaf");
        float partPay = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            part,
            quantity: 1,
            caller: EventFactBuilder.CodeOf(oven.Block));
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, partPay, "part-baked loaf");

        float afterPart = TotalCookingXp(cook);
        Assert.True(
            BakeUntil(oven, slot, "perfect"),
            "Expected the oven to finish the loaf.");
        ItemStack? perfect = oven.Inventory[slot].Itemstack;
        Assert.NotNull(perfect);
        Assert.Contains("perfect", perfect!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.True(CookQualityStation.IsOvenFinished(World.Api.World, perfect));
        AssertCookQuality(perfect, "perfect loaf");
        Assert.Equal(afterPart, TotalCookingXp(cook));

        float freshnessAtPerfect = CraftAttributeMods.GetFactor(perfect, FreshnessAttributeMutator.KeyName);
        Assert.True(
            BakeUntil(oven, slot, "charred"),
            "Expected the loaf to char.");
        ItemStack? charred = oven.Inventory[slot].Itemstack;
        Assert.NotNull(charred);
        Assert.Contains("charred", charred!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.False(CookQualityStation.IsOvenFinished(World.Api.World, charred));
        AssertNoCookQuality(charred, "charred loaf");
        Assert.Equal(afterPart, TotalCookingXp(cook));
        Assert.True(
            freshnessAtPerfect > 1.0001f && freshnessAtPerfect <= 1.5001f,
            $"Perfect loaf freshness should be a single talent application, got {freshnessAtPerfect}.");
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task CooksInto_Should_StampProductImmediately_WithoutMealXp()
    {
        ITestPlayer joined = await World.JoinPlayer("CookGlue");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);

        Block pot = RequireBlock("game:claypot-blue-fired", "claypot-blue-fired");
        Item resin = RequireItem("game:resin", "resin");
        Item charcoal = RequireItem("game:powder-charcoal", "powder-charcoal");
        firepit.inputSlot.Itemstack = new ItemStack(pot, 1);
        firepit.inputSlot.MarkDirty();
        Assert.True(firepit.otherCookingSlots.Length >= 4, "Expected four cooking slots for glue.");
        firepit.otherCookingSlots[0].Itemstack = new ItemStack(resin, 1);
        firepit.otherCookingSlots[1].Itemstack = new ItemStack(resin, 1);
        firepit.otherCookingSlots[2].Itemstack = new ItemStack(charcoal, 1);
        firepit.otherCookingSlots[3].Itemstack = new ItemStack(charcoal, 1);
        for (int i = 0; i < 4; i++)
        {
            firepit.otherCookingSlots[i].MarkDirty();
        }

        float before = TotalCookingXp(cook);
        firepit.smeltItems();

        ItemStack? glue = FindStack(firepit, pathContains: "glueportion");
        Assert.NotNull(glue);
        Assert.Equal(cook.PlayerUID, CraftAttribution.TryGetMakerUid(glue));
        Assert.True(
            glue!.StackSize >= 1,
            "CooksInto product should be in the firepit immediately, not deferred to serve.");
        float gained = TotalCookingXp(cook) - before;
        Assert.True(
            gained < 0.001f,
            $"Non-meal CooksInto must not pay meal XP (including leftover pots). gained={gained}.");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task CattailRoast_Should_PayOncePerRoot_SameAsRedmeat()
    {
        ITestPlayer joined = await World.JoinPlayer("CookCattail");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);
        Item root = RequireItem("game:cattailroot", "cattailroot");
        firepit.inputSlot.Itemstack = new ItemStack(root, 4);
        firepit.inputSlot.MarkDirty();

        Item cookedMeat = RequireItem("game:redmeat-cooked", "redmeat-cooked");
        ItemStack oneRoast = new(cookedMeat, 1);
        float one = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            oneRoast,
            quantity: 1,
            ingredients: 1,
            caller: EventFactBuilder.CodeOf(firepit.Block));
        Assert.True(one > 0.001f, "One roasted redmeat is the flat roast payout.");

        float before = TotalCookingXp(cook);
        firepit.smeltItems();
        ItemStack? cooked = firepit.outputSlot.Itemstack;
        Assert.NotNull(cooked);
        Assert.Contains("cookedcattailroot", cooked!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, cooked.StackSize);
        Assert.Equal(3, firepit.inputSlot.Itemstack?.StackSize);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, one, "one cattail root from a stack of 4");

        firepit.smeltItems();
        Assert.Equal(2, firepit.outputSlot.Itemstack?.StackSize);
        Assert.Equal(2, firepit.inputSlot.Itemstack?.StackSize);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, one * 2, "second cattail root pays one more");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task MealPot_Should_PayUnitsConsumed_And_PayTheNextPot()
    {
        ITestPlayer joined = await World.JoinPlayer("CookPortions");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityFirepit firepit = PlaceFirepit(cook);
        StartCooking(firepit, cook);
        Block pot = RequireBlock("game:claypot-blue-fired", "claypot-blue-fired");
        Item grain = RequireItem("game:grain-spelt", "grain-spelt");
        string? vessel = EventFactBuilder.CodeOf(pot);

        LoadPorridge(firepit, pot, grain, 1, 1, 1, 1);
        float before = TotalCookingXp(cook);
        firepit.smeltItems();
        ItemStack? first = firepit.outputSlot.Itemstack;
        Assert.NotNull(first);
        Assert.Contains("cooked", first!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, MealServings(first));
        float fourPortions = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            first,
            MealServings(first),
            ingredients: 4,
            caller: vessel);
        float twoPortions = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            first,
            MealServings(first),
            ingredients: 2,
            caller: vessel);
        Assert.True(fourPortions > twoPortions, "Four portions must pay more than two.");
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, fourPortions, "porridge from four single portions");

        firepit.outputSlot.Itemstack = null;
        firepit.outputSlot.MarkDirty();
        LoadPorridge(firepit, pot, grain, 6, 6);
        firepit.smeltItems();
        ItemStack? second = firepit.outputSlot.Itemstack;
        Assert.NotNull(second);
        Assert.Contains("cooked", second!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(6, MealServings(second));
        float twelve = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            second,
            MealServings(second),
            ingredients: 12,
            caller: vessel);
        Assert.True(twelve > fourPortions, "Twelve units must pay more than four portions.");
        ScenarioXp.AssertPaid(
            TotalCookingXp(cook) - before,
            fourPortions + twelve,
            "second pot pays its own twelve units");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task OvenBake_Should_PayEachLoaf_AndStopAtCharred()
    {
        ITestPlayer joined = await World.JoinPlayer("CookLoaves");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityOven oven = PlaceOven(cook);
        OvenCookStarterStation.NoteInteractor(oven, cook);
        Item dough = RequireItem("game:dough-spelt", "dough-spelt");
        Assert.True(oven.Inventory.Count > 1, "Expected a second oven slot.");
        string? caller = EventFactBuilder.CodeOf(oven.Block);

        oven.Inventory[0].Itemstack = new ItemStack(dough, 4);
        oven.Inventory[0].MarkDirty();
        float before = TotalCookingXp(cook);
        Assert.True(BakeUntil(oven, 0, "partbaked"), "Expected four dough to become part-baked bread.");
        ItemStack? first = oven.Inventory[0].Itemstack;
        Assert.NotNull(first);
        Assert.Equal(1, first!.StackSize);
        Assert.Contains("partbaked", first.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        float oneLoaf = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            first,
            quantity: 1,
            caller: caller);
        float countedAsDough = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            first,
            quantity: 1,
            ingredients: 4,
            caller: caller);
        Assert.Equal(oneLoaf, countedAsDough);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, oneLoaf, "one loaf, however much dough was in the slot");

        oven.Inventory[1].Itemstack = new ItemStack(dough, 1);
        oven.Inventory[1].MarkDirty();
        Assert.True(BakeUntil(oven, 1, "partbaked"), "Expected the second slot to bake.");
        ItemStack? second = oven.Inventory[1].Itemstack;
        Assert.NotNull(second);
        Assert.Contains("partbaked", second!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        float secondLoaf = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            second,
            quantity: 1,
            caller: caller);
        Assert.Equal(oneLoaf, secondLoaf);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, oneLoaf + secondLoaf, "second loaf pays on its own");

        float afterLoaves = TotalCookingXp(cook);
        Assert.True(BakeUntil(oven, 0, "perfect"), "Expected the first loaf to finish.");
        Assert.Equal(afterLoaves, TotalCookingXp(cook));
        Assert.True(BakeUntil(oven, 0, "charred"), "Expected the first loaf to char.");
        Assert.Contains("charred", oven.Inventory[0].Itemstack?.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(afterLoaves, TotalCookingXp(cook));
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task PieBake_Should_PayPartBakedOnce_And_StampQualityOnlyAtPerfect()
    {
        ITestPlayer joined = await World.JoinPlayer("CookPie");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityOven oven = PlaceOven(cook);
        OvenCookStarterStation.NoteInteractor(oven, cook);
        Block raw = RequireBlock("game:pie-raw", "pie-raw");
        oven.Inventory[0].Itemstack = new ItemStack(raw, 1);
        oven.Inventory[0].MarkDirty();

        float before = TotalCookingXp(cook);
        Assert.True(BakeUntil(oven, 0, "partbaked"), "Expected the pie to part-bake.");
        ItemStack? part = oven.Inventory[0].Itemstack;
        Assert.NotNull(part);
        Assert.Contains("partbaked", part!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.False(CookQualityStation.IsOvenFinished(World.Api.World, part));
        AssertNoCookQuality(part, "part-baked pie");
        string? caller = EventFactBuilder.CodeOf(oven.Block);
        float onePie = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            part,
            quantity: 1,
            caller: caller);
        float stuffed = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            part,
            quantity: 1,
            ingredients: 10,
            caller: caller);
        Assert.Equal(onePie, stuffed);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, onePie, "one part-baked pie");

        float afterPart = TotalCookingXp(cook);
        Assert.True(BakeUntil(oven, 0, "perfect"), "Expected the pie to finish.");
        ItemStack? perfect = oven.Inventory[0].Itemstack;
        Assert.NotNull(perfect);
        Assert.Contains("perfect", perfect!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.True(CookQualityStation.IsOvenFinished(World.Api.World, perfect));
        AssertCookQuality(perfect, "perfect pie");
        Assert.Equal(afterPart, TotalCookingXp(cook));
        float freshnessAtPerfect = CraftAttributeMods.GetFactor(perfect, FreshnessAttributeMutator.KeyName);

        Assert.True(BakeUntil(oven, 0, "charred"), "Expected the pie to char.");
        ItemStack? charred = oven.Inventory[0].Itemstack;
        Assert.NotNull(charred);
        Assert.Contains("charred", charred!.Collectible.Code.Path, StringComparison.OrdinalIgnoreCase);
        Assert.False(CookQualityStation.IsOvenFinished(World.Api.World, charred));
        AssertNoCookQuality(charred, "charred pie");
        Assert.Equal(afterPart, TotalCookingXp(cook));
        Assert.True(
            freshnessAtPerfect > 1.0001f && freshnessAtPerfect <= 1.5001f,
            $"Perfect pie freshness should be a single talent application, got {freshnessAtPerfect}.");
    }

    [AtlasScenario]
    [Trait("Layer", "Pedigree")]
    [Trait("Kind", "CookQuality")]
    public async Task OvenFinishedStack_Should_RestoreGradeAndFactors_OnTakeOut()
    {
        ITestPlayer joined = await World.JoinPlayer("CookOvenStack");
        IPlayer cook = joined.Player;
        AssertServer();
        _ = cook;

        Item bread = RequireItem("game:bread-spelt-perfect", "bread-spelt-perfect");
        Assert.True(bread.MaxStackSize >= 2, "Expected perfect bread to stack for the pedigree peel test.");

        ItemStack nice = new(bread, 1);
        StampOvenUnit(
            nice,
            qualityLang: "prosequor:affix-quality-1",
            satiety: 1.2f,
            freshness: 1.3f,
            hungerDelay: 1.1f);
        ItemStack superior = new(bread, 1);
        StampOvenUnit(
            superior,
            qualityLang: "prosequor:affix-quality-3",
            satiety: 1.45f,
            freshness: 1.4f,
            hungerDelay: 1.25f);

        Assert.True(ItemAffixes.TryGetQuality(nice, out ItemAffixEntry niceGrade));
        Assert.True(ItemAffixes.TryGetQuality(superior, out ItemAffixEntry superiorGrade));
        Assert.NotEqual(niceGrade.LangKey, superiorGrade.LangKey);

        ItemSlot sink = new DummySlot(nice);
        ItemSlot source = new DummySlot(superior);
        ItemStackMoveOperation merge = new(
            World.Api.World,
            EnumMouseButton.Left,
            (EnumModifierKey)0,
            EnumMergePriority.AutoMerge,
            requestedQuantity: 1);
        int moved = source.TryPutInto(sink, ref merge);
        Assert.Equal(1, moved);
        Assert.True(source.Empty);
        Assert.Equal(2, sink.StackSize);
        Assert.False(
            ProsequorStackPedigree.IsHomogeneous(sink.Itemstack),
            "Mixed-grade bread should keep distinct Frozen pedigree units.");

        ItemStack? peeled = sink.TakeOut(1);
        Assert.NotNull(peeled);
        Assert.Equal(1, peeled!.StackSize);
        Assert.Equal(1, sink.StackSize);

        Assert.True(ItemAffixes.TryGetQuality(peeled, out ItemAffixEntry peeledGrade));
        Assert.True(ItemAffixes.TryGetQuality(sink.Itemstack, out ItemAffixEntry remainGrade));
        HashSet<string> langs = new(StringComparer.OrdinalIgnoreCase)
        {
            peeledGrade.LangKey,
            remainGrade.LangKey
        };
        Assert.Contains(niceGrade.LangKey, langs);
        Assert.Contains(superiorGrade.LangKey, langs);
        Assert.NotEqual(peeledGrade.LangKey, remainGrade.LangKey);

        HashSet<float> satiety = new()
        {
            CraftAttributeMods.GetFactor(peeled, SatietyAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(sink.Itemstack, SatietyAttributeMutator.KeyName)
        };
        HashSet<float> freshness = new()
        {
            CraftAttributeMods.GetFactor(peeled, FreshnessAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(sink.Itemstack, FreshnessAttributeMutator.KeyName)
        };
        HashSet<float> hungerDelay = new()
        {
            CraftAttributeMods.GetFactor(peeled, HungerDelayAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(sink.Itemstack, HungerDelayAttributeMutator.KeyName)
        };
        Assert.Contains(1.2f, satiety);
        Assert.Contains(1.45f, satiety);
        Assert.Contains(1.3f, freshness);
        Assert.Contains(1.4f, freshness);
        Assert.Contains(1.1f, hungerDelay);
        Assert.Contains(1.25f, hungerDelay);
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task DoughCraft_Should_PayStacksConsumed()
    {
        ITestPlayer joined = await World.JoinPlayer("CookDough");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        IInventory? raw = cook.InventoryManager.GetOwnInventory(GlobalConstants.craftingInvClassName);
        Assert.NotNull(raw);
        Assert.True(raw is InventoryCraftingGrid, $"Expected InventoryCraftingGrid, got {raw.GetType().Name}");
        InventoryCraftingGrid craft = (InventoryCraftingGrid)raw;

        Item flour = RequireItem("game:flour-spelt", "flour-spelt");
        Block bucketBlock = RequireBlock("game:woodbucket", "woodbucket");
        Item water = RequireItem("game:waterportion", "waterportion");
        ItemStack bucket = new(bucketBlock, 1);
        ((BlockLiquidContainerBase)bucketBlock).SetContent(bucket, new ItemStack(water, 100));

        craft[0].Itemstack = new ItemStack(flour, 1);
        craft[1].Itemstack = bucket;
        craft.OnItemSlotModified(craft[0]);
        craft.OnItemSlotModified(craft[1]);

        ItemSlot output = craft[craft.Count - 1];
        Assert.False(output.Empty, "Expected the dough recipe in the output slot.");
        Assert.Contains("dough", output.Itemstack?.Collectible?.Code?.Path, StringComparison.OrdinalIgnoreCase);
        ItemStack perCraft = output.Itemstack!.Clone();

        int stacksBefore = GridStacks(craft);
        float before = TotalCookingXp(cook);
        ItemSlot sink = new DummySlot();
        ItemStackMoveOperation op = new(
            World.Api.World,
            EnumMouseButton.Left,
            (EnumModifierKey)0,
            EnumMergePriority.AutoMerge,
            requestedQuantity: perCraft.StackSize);
        op.ActingPlayer = cook;
        int moved = output.TryPutInto(sink, ref op);
        Assert.True(moved >= 1, "Expected to take the dough.");

        int consumed = Math.Max(0, stacksBefore - GridStacks(craft));
        Assert.True(consumed >= 1, "The dough craft must consume at least the flour.");
        float paid = ScenarioXp.PlannedGridTake(
            World.Api.World,
            Skill,
            cook,
            perCraft,
            craftCount: 1,
            unitsPerCraft: consumed);
        float more = ScenarioXp.PlannedGridTake(
            World.Api.World,
            Skill,
            cook,
            perCraft,
            craftCount: 1,
            unitsPerCraft: consumed + 4);
        Assert.True(more > paid, "A dough craft that consumes more stacks must pay more.");
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, paid, $"{consumed} stacks consumed for dough");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task PieAssembly_Should_PayUnitsActuallyAdded_And_NotACrustCycle()
    {
        ITestPlayer joined = await World.JoinPlayer("CookPieFill");
        IPlayer cook = joined.Player;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        BlockEntityPie pie = PlacePie(cook);
        string? caller = EventFactBuilder.CodeOf(pie.Block);
        Item dough = RequireItem("game:dough-spelt", "dough-spelt");
        Item apple = RequireItem("game:fruit-redapple", "fruit-redapple");
        ItemSlot hand = cook.InventoryManager.ActiveHotbarSlot;
        hand.Itemstack = new ItemStack(dough, 8);
        hand.MarkDirty();

        float before = TotalCookingXp(cook);
        pie.OnPlaced(cook);
        Assert.Equal(6, hand.Itemstack?.StackSize);
        float two = PayForAdded(cook, hand.Itemstack!, 2, caller);
        float eight = PayForAdded(cook, hand.Itemstack!, 8, caller);
        Assert.True(eight > two, "Adding more at once must pay more than adding two.");
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, two, "bottom crust takes 2 dough");

        hand.Itemstack = new ItemStack(apple, 1);
        hand.MarkDirty();
        float settled = TotalCookingXp(cook);
        Assert.False(pie.OnInteract(cook), "One apple is not enough to fill a slot.");
        Assert.Equal(1, hand.Itemstack?.StackSize);
        Assert.Equal(settled, TotalCookingXp(cook));

        hand.Itemstack = new ItemStack(apple, 8);
        hand.MarkDirty();
        for (int i = 0; i < 4; i++)
        {
            int size = hand.Itemstack?.StackSize ?? 0;
            Assert.True(pie.OnInteract(cook), $"Expected filling {i + 1} to go in.");
            Assert.Equal(size - 2, hand.Itemstack?.StackSize ?? 0);
        }

        hand.Itemstack = new ItemStack(dough, 6);
        hand.MarkDirty();
        Assert.True(pie.OnInteract(cook), "Expected the top crust to go on.");
        Assert.Equal(4, hand.Itemstack?.StackSize);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, two * 6, "crust, four fillings, and top crust");

        float cycled = TotalCookingXp(cook);
        Assert.True(pie.OnInteract(cook), "A finished top crust cycles instead of taking dough.");
        Assert.Equal(4, hand.Itemstack?.StackSize);
        Assert.Equal(cycled, TotalCookingXp(cook));
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task PieBuild_Should_PayWhenFormedOnATable()
    {
        ITestPlayer joined = await World.JoinPlayer("CookPieTable");
        IPlayer cook = joined.Player;
        cook.WorldData.CurrentGameMode = EnumGameMode.Survival;
        GrantCookQuality(RequireProgress(cook));
        AssertServer();

        IWorldAccessor world = World.Api.World;
        BlockPos tablePos = cook.Entity.Pos.AsBlockPos.AddCopy(nextOffset, 0, 0);
        nextOffset += 3;
        EnsureFloor(tablePos);
        Block table = RequireBlock("game:table-normal", "table-normal");
        world.BlockAccessor.SetBlock(0, tablePos);
        world.BlockAccessor.SetBlock(table.BlockId, tablePos);

        Item dough = RequireItem("game:dough-spelt", "dough-spelt");
        ItemSlot hand = cook.InventoryManager.ActiveHotbarSlot;
        hand.Itemstack = new ItemStack(dough, 8);
        hand.MarkDirty();
        cook.Entity.Controls.ShiftKey = true;

        float before = TotalCookingXp(cook);
        EnumHandHandling handling = EnumHandHandling.NotHandled;
        dough.OnHeldInteractStart(
            hand,
            cook.Entity,
            new BlockSelection
            {
                Position = tablePos,
                Face = BlockFacing.UP,
                HitPosition = new Vec3d(0.5, 1, 0.5)
            },
            null,
            true,
            ref handling);

        BlockPos piePos = tablePos.UpCopy();
        Block pieBlock = world.BlockAccessor.GetBlock(piePos);
        Assert.Equal("pie-raw", pieBlock.Code?.Path);
        int taken = 8 - (hand.Itemstack?.StackSize ?? 0);
        Assert.True(taken > 0, "Forming the crust should take dough from the hotbar.");
        string? caller = EventFactBuilder.CodeOf(pieBlock);
        float crustPay = PayForAdded(cook, new ItemStack(dough, taken), taken, caller);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - before, crustPay, "table crust");

        Item apple = RequireItem("game:fruit-redapple", "fruit-redapple");
        hand.Itemstack = new ItemStack(apple, 8);
        hand.MarkDirty();
        cook.Entity.Controls.ShiftKey = false;
        int appleBefore = hand.Itemstack.StackSize;
        float filledBefore = TotalCookingXp(cook);
        bool added = pieBlock.OnBlockInteractStart(
            world,
            cook,
            new BlockSelection
            {
                Position = piePos,
                Face = BlockFacing.UP,
                HitPosition = new Vec3d(0.5, 0.5, 0.5)
            });
        Assert.True(added, "Right-clicking the pie should add a filling.");
        int appleTaken = appleBefore - (hand.Itemstack?.StackSize ?? 0);
        Assert.True(appleTaken > 0, "The filling should leave the hotbar.");
        float fillPay = PayForAdded(cook, new ItemStack(apple, appleTaken), appleTaken, caller);
        ScenarioXp.AssertPaid(TotalCookingXp(cook) - filledBefore, fillPay, "table filling");
    }

    [AtlasScenario]
    [Trait("Layer", "Xp")]
    [Trait("Kind", "CookQuality")]
    public async Task FruitPress_Should_PayNewJuice_NotTheBucket()
    {
        ITestPlayer joined = await World.JoinPlayer("CookPress");
        ITestPlayer other = await World.JoinPlayer("PressWatcher");
        IPlayer presser = joined.Player;
        GrantCookQuality(RequireProgress(presser));
        RequireProgress(other.Player);
        AssertServer();

        BlockEntityFruitPress press = PlaceFruitPress(presser);
        Item apple = RequireItem("game:fruit-redapple", "fruit-redapple");
        ItemStack mash = new(apple, 16);
        mash.Attributes.SetDouble("juiceableLitresLeft", 8);
        mash.Attributes.SetDouble("squeezeRel", 0.99);
        press.MashSlot.Itemstack = mash;
        press.MashSlot.MarkDirty();
        Block bucket = RequireBlock("game:woodbucket", "woodbucket");
        press.BucketSlot.Itemstack = new ItemStack(bucket, 1);
        press.BucketSlot.MarkDirty();
        ProsequorBlockPedigreeStation.StampSoleContributor(press, presser.PlayerUID);
        StartScrew(press);

        float before = TotalCookingXp(presser);
        float otherBefore = TotalCookingXp(other.Player);
        RewindPressTransfer(press, hoursAgo: 0.05);
        TickPress(press);
        ItemStack? juice = JuiceIn(press);
        Assert.NotNull(juice);
        int firstUnits = juice!.StackSize;
        Assert.True(firstUnits >= 1, "Expected the press to put juice in the bucket.");
        float firstPay = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            presser.PlayerUID,
            juice,
            firstUnits,
            caller: EventFactBuilder.CodeOf(press.Block));
        Assert.True(firstPay > 0.001f, "New juice must match the juice rule.");
        ScenarioXp.AssertPaid(TotalCookingXp(presser) - before, firstPay, $"{firstUnits} new juice");
        Assert.Equal(otherBefore, TotalCookingXp(other.Player));

        int beforeSecond = JuiceIn(press)!.StackSize;
        RewindPressTransfer(press, hoursAgo: 0.05);
        TickPress(press);
        ItemStack? more = JuiceIn(press);
        Assert.NotNull(more);
        int added = more!.StackSize - beforeSecond;
        Assert.True(added >= 1, "Expected a second squeeze to add juice.");
        Assert.True(added < more.StackSize, "The second squeeze must not be the whole bucket.");
        float addedPay = ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            presser.PlayerUID,
            more,
            added,
            caller: EventFactBuilder.CodeOf(press.Block));
        ScenarioXp.AssertPaid(TotalCookingXp(presser) - before, firstPay + addedPay, "second squeeze pays only the new juice");

        float settled = TotalCookingXp(presser);
        TickPress(press);
        Assert.Equal(settled, TotalCookingXp(presser));
    }

    static void LoadPorridge(BlockEntityFirepit firepit, Block pot, Item grain, params int[] portions)
    {
        firepit.inputSlot.Itemstack = new ItemStack(pot, 1);
        firepit.inputSlot.MarkDirty();
        Assert.True(
            firepit.otherCookingSlots.Length >= portions.Length,
            $"Expected at least {portions.Length} cooking slots.");
        for (int i = 0; i < firepit.otherCookingSlots.Length; i++)
        {
            firepit.otherCookingSlots[i].Itemstack = i < portions.Length ? new ItemStack(grain, portions[i]) : null;
            firepit.otherCookingSlots[i].MarkDirty();
        }
    }

    static void AssertCookQuality(ItemStack stack, string label)
    {
        Assert.True(
            ItemAffixes.TryGetQuality(stack, out _),
            $"{label} should carry a quality grade after the cook roll.");
        Assert.True(
            CraftAttributeMods.GetFactor(stack, FreshnessAttributeMutator.KeyName) > 1.0001f,
            $"{label} freshness factor should be stamped.");
        Assert.True(
            CraftAttributeMods.GetFactor(stack, SatietyAttributeMutator.KeyName) > 1.0001f,
            $"{label} satiety factor should be stamped.");
        Assert.True(
            CraftAttributeMods.GetFactor(stack, HungerDelayAttributeMutator.KeyName) > 1.0001f,
            $"{label} hungerDelay factor should be stamped.");
    }

    static void AssertNoCookQuality(ItemStack stack, string label)
    {
        Assert.False(
            ItemAffixes.TryGetQuality(stack, out _),
            $"{label} should not carry a quality grade.");
        Assert.True(
            Math.Abs(CraftAttributeMods.GetFactor(stack, FreshnessAttributeMutator.KeyName) - 1f) < 0.0001f,
            $"{label} freshness factor should be unset.");
        Assert.True(
            Math.Abs(CraftAttributeMods.GetFactor(stack, SatietyAttributeMutator.KeyName) - 1f) < 0.0001f,
            $"{label} satiety factor should be unset.");
        Assert.True(
            Math.Abs(CraftAttributeMods.GetFactor(stack, HungerDelayAttributeMutator.KeyName) - 1f) < 0.0001f,
            $"{label} hungerDelay factor should be unset.");
    }

    static void AssertQualityCopied(ItemStack pot, ItemStack meal, string label)
    {
        Assert.True(ItemAffixes.TryGetQuality(pot, out ItemAffixEntry potGrade));
        Assert.True(ItemAffixes.TryGetQuality(meal, out ItemAffixEntry mealGrade));
        Assert.Equal(potGrade.LangKey, mealGrade.LangKey);
        Assert.Equal(
            CraftAttributeMods.GetFactor(pot, FreshnessAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(meal, FreshnessAttributeMutator.KeyName));
        Assert.Equal(
            CraftAttributeMods.GetFactor(pot, SatietyAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(meal, SatietyAttributeMutator.KeyName));
        Assert.Equal(
            CraftAttributeMods.GetFactor(pot, HungerDelayAttributeMutator.KeyName),
            CraftAttributeMods.GetFactor(meal, HungerDelayAttributeMutator.KeyName));
        _ = label;
    }

    static void AssertContributorWeight(ItemStack stack, string uid, int weight)
    {
        Assert.True(ProsequorStackPedigree.TryGetPrimaryBlob(stack, out ProsequorBlob blob));
        int found = 0;
        foreach (ProsequorBlob.Share share in blob.Contributors)
        {
            if (string.Equals(share.PlayerUid, uid, StringComparison.Ordinal))
            {
                found = share.Weight;
            }
        }

        Assert.Equal(weight, found);
    }

    static void AssertPedigree(ItemStack stack, string makerUid, string label)
    {
        Assert.Equal(makerUid, CraftAttribution.TryGetMakerUid(stack));
        AssertCookQuality(stack, label);
    }

    static void EmptyPot(
        BlockCookedContainerBase container,
        ItemSlot potSlot,
        ItemSlot vesselSlot,
        IWorldAccessor world)
    {
        Block? bowl = vesselSlot.Itemstack?.Block;
        for (int i = 0; i < 8 && MealHostCredit.StillHasMeal(potSlot.Itemstack); i++)
        {
            if (bowl != null && MealHostCredit.StillHasMeal(vesselSlot.Itemstack))
            {
                vesselSlot.Itemstack = new ItemStack(bowl, 1);
            }

            if (!container.ServeIntoStack(vesselSlot, potSlot, world))
            {
                break;
            }
        }
    }

    static void StartCooking(BlockEntityFirepit firepit, IPlayer cook)
    {
        FirepitProcessStarterStation.NoteInteractor(firepit, cook);
        FirepitProcessStarterStation.ObserveProcessing(firepit, processing: false);
        FirepitProcessStarterStation.ObserveProcessing(firepit, processing: true);
        Assert.True(ProsequorBlockPedigreeStation.TryGetSoleContributor(firepit, out string? starter));
        Assert.Equal(cook.PlayerUID, starter);
    }

    static void GrantCookQuality(IPlayerProgress progress)
    {
        progress.AddUnlockPoints(20);
        progress.SetSkillLevel(Skill, 50);
        Assert.True(progress.GrantUnlock(Skill, "cooking-expertise"));
        Assert.True(progress.GrantUnlock(Skill, "cooking-expertise"));
        Assert.True(progress.GrantUnlock(Skill, "cooking-expertise"));
        Assert.True(progress.GrantUnlock(Skill, "clean-cook"));
        Assert.True(progress.GrantUnlock(Skill, "clean-cook"));
        Assert.True(progress.GrantUnlock(Skill, "very-filling"));
        Assert.True(progress.GrantUnlock(Skill, "very-filling"));
        Assert.True(progress.GrantUnlock(Skill, "nothing-wasted"));
        Assert.True(progress.GrantUnlock(Skill, "nothing-wasted"));
        // Unlocks need 50; stay under the cap so the finish deed can still accrue.
        progress.SetSkillLevel(Skill, 49);
    }

    static void StampOvenUnit(
        ItemStack stack,
        string qualityLang,
        float satiety,
        float freshness,
        float hungerDelay)
    {
        Assert.True(ItemAffixes.SetFront(stack, ItemAffixes.QualityCode, qualityLang, null));
        CraftAttributeMods.SetFactor(stack, SatietyAttributeMutator.KeyName, satiety);
        CraftAttributeMods.SetFactor(stack, FreshnessAttributeMutator.KeyName, freshness);
        CraftAttributeMods.SetFactor(stack, HungerDelayAttributeMutator.KeyName, hungerDelay);
    }

    static float TotalCookingXp(IPlayer player)
    {
        EntityBehaviorProgress? progress = player.Entity?.GetBehavior<EntityBehaviorProgress>();
        Assert.NotNull(progress);
        var skill = progress!.State.GetOrCreateSkill(Skill);
        return progress.GetSkillXp(Skill) + skill.Accrued;
    }

    static int MealServings(ItemStack stack)
    {
        if (MealHostCredit.IsMealVessel(stack))
        {
            float servings = stack.Attributes.GetFloat("quantityServings", 0f);
            if (servings > 0.001f)
            {
                return Math.Max(1, (int)(servings + 0.001f));
            }
        }

        return Math.Max(1, stack.StackSize);
    }

    static ItemStack? FindStack(BlockEntityFirepit firepit, string pathContains)
    {
        InventoryBase? inv = firepit.Inventory;
        if (inv == null)
        {
            return null;
        }

        for (int i = 0; i < inv.Count; i++)
        {
            ItemStack? stack = inv[i]?.Itemstack;
            string? path = stack?.Collectible?.Code?.Path;
            if (path != null && path.Contains(pathContains, StringComparison.OrdinalIgnoreCase))
            {
                return stack;
            }
        }

        return null;
    }

    void AssertServer() =>
        Assert.Equal(EnumAppSide.Server, World.Api.World.Side);

    static IPlayerProgress RequireProgress(IPlayer player)
    {
        IPlayerProgress? progress = ProsequorModSystem.GetProgress(player);
        Assert.NotNull(progress);
        return progress!;
    }

    Block RequireBlock(string code, string fallback)
    {
        IWorldAccessor world = World.Api.World;
        Block? block = world.GetBlock(new AssetLocation(code))
            ?? world.GetBlock(new AssetLocation(fallback));
        Assert.NotNull(block);
        return block!;
    }

    Item RequireItem(string code, string fallback)
    {
        IWorldAccessor world = World.Api.World;
        Item? item = world.GetItem(new AssetLocation(code))
            ?? world.GetItem(new AssetLocation(fallback));
        Assert.NotNull(item);
        return item!;
    }

    BlockEntityFirepit PlaceFirepit(IPlayer player)
    {
        IWorldAccessor world = World.Api.World;
        int offset = nextOffset;
        nextOffset += 3;
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(offset, 0, 0);
        EnsureFloor(pos);

        Block firepit = RequireBlock("game:firepit-cold", "firepit-cold");
        world.BlockAccessor.SetBlock(0, pos);
        world.BlockAccessor.SetBlock(firepit.BlockId, pos);
        if (world.BlockAccessor.GetBlockEntity(pos) is not BlockEntityFirepit be)
        {
            Assert.Fail($"Expected BlockEntityFirepit at {pos}.");
            throw new InvalidOperationException();
        }

        return be;
    }

    float PayForAdded(IPlayer cook, ItemStack ingredient, int units, string? caller) =>
        ScenarioXp.PlannedCrafted(
            World.Api.World,
            Skill,
            cook.PlayerUID,
            ingredient,
            quantity: 1,
            ingredients: units,
            caller: caller);

    static int GridStacks(InventoryCraftingGrid craft)
    {
        int total = 0;
        int ingredientCount = craft.Count - 1;
        for (int i = 0; i < ingredientCount; i++)
        {
            total += Math.Max(0, craft[i]?.Itemstack?.StackSize ?? 0);
        }

        return total;
    }

    BlockEntityPie PlacePie(IPlayer player)
    {
        IWorldAccessor world = World.Api.World;
        int offset = nextOffset;
        nextOffset += 3;
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(offset, 0, 0);
        EnsureFloor(pos);
        Block pie = RequireBlock("game:pie-raw", "pie-raw");
        world.BlockAccessor.SetBlock(0, pos);
        world.BlockAccessor.SetBlock(pie.BlockId, pos);
        if (world.BlockAccessor.GetBlockEntity(pos) is not BlockEntityPie be)
        {
            Assert.Fail($"Expected BlockEntityPie at {pos}.");
            throw new InvalidOperationException();
        }

        return be;
    }

    BlockEntityOven PlaceOven(IPlayer player)
    {
        IWorldAccessor world = World.Api.World;
        int offset = nextOffset;
        nextOffset += 3;
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(offset, 0, 0);
        EnsureFloor(pos);
        Block oven = RequireBlock("game:clayoven-north", "clayoven-north");
        world.BlockAccessor.SetBlock(0, pos);
        world.BlockAccessor.SetBlock(oven.BlockId, pos);
        if (world.BlockAccessor.GetBlockEntity(pos) is not BlockEntityOven be)
        {
            Assert.Fail($"Expected BlockEntityOven at {pos}.");
            throw new InvalidOperationException();
        }

        return be;
    }

    BlockEntityFruitPress PlaceFruitPress(IPlayer player)
    {
        IWorldAccessor world = World.Api.World;
        int offset = nextOffset;
        nextOffset += 3;
        BlockPos pos = player.Entity.Pos.AsBlockPos.AddCopy(offset, 0, 0);
        EnsureFloor(pos);
        Block press = RequireBlock("game:fruitpress-ns", "fruitpress-ns");
        world.BlockAccessor.SetBlock(0, pos);
        world.BlockAccessor.SetBlock(press.BlockId, pos);
        if (world.BlockAccessor.GetBlockEntity(pos) is not BlockEntityFruitPress be)
        {
            Assert.Fail($"Expected BlockEntityFruitPress at {pos}.");
            throw new InvalidOperationException();
        }

        return be;
    }

    static void StartScrew(BlockEntityFruitPress press)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        object? animUtil = typeof(BlockEntityFruitPress).GetProperty("animUtil", flags)?.GetValue(press);
        Assert.NotNull(animUtil);
        object? meta = typeof(BlockEntityFruitPress).GetField("compressAnimMeta", flags)?.GetValue(press);
        Assert.NotNull(meta);
        MethodInfo? start = animUtil!.GetType().GetMethod("StartAnimation", flags, null, [meta!.GetType()], null)
            ?? animUtil.GetType().GetMethod("StartAnimation", flags);
        Assert.NotNull(start);
        start!.Invoke(animUtil, [meta]);
        Assert.True(press.CompressAnimActive, "Expected the fruit press screw to be turning.");
    }

    static void RewindPressTransfer(BlockEntityFruitPress press, double hoursAgo)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo? field = typeof(BlockEntityFruitPress).GetField("lastLiquidTransferTotalHours", flags);
        Assert.NotNull(field);
        field!.SetValue(press, press.Api.World.Calendar.TotalHours - hoursAgo);
    }

    static void TickPress(BlockEntityFruitPress press)
    {
        MethodInfo? tick = typeof(BlockEntityFruitPress).GetMethod(
            "onTick100msServer",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(tick);
        tick!.Invoke(press, [0.1f]);
    }

    static ItemStack? JuiceIn(BlockEntityFruitPress press)
    {
        ItemStack? bucket = press.BucketSlot?.Itemstack;
        if (bucket?.Collectible is not BlockLiquidContainerBase container)
        {
            return null;
        }

        return container.GetContent(bucket);
    }

    static bool BakeUntil(BlockEntityOven oven, int slot, string pathContains)
    {
        HeatOven(oven);
        MethodInfo? bake = typeof(BlockEntityOven).GetMethod(
            "IncrementallyBake",
            BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
        Assert.NotNull(bake);
        ParameterInfo[] parameters = bake!.GetParameters();
        object?[] args = new object[parameters.Length];
        for (int i = 0; i < parameters.Length; i++)
        {
            Type type = parameters[i].ParameterType;
            if (type == typeof(int))
            {
                args[i] = slot;
            }
            else if (type == typeof(float))
            {
                args[i] = 5f;
            }
            else if (type == typeof(double))
            {
                args[i] = 5d;
            }
            else
            {
                args[i] = type.IsValueType ? Activator.CreateInstance(type) : null;
            }
        }

        for (int i = 0; i < 400; i++)
        {
            bake.Invoke(oven, args);
            string? path = oven.Inventory[slot].Itemstack?.Collectible?.Code?.Path;
            if (path != null && path.Contains(pathContains, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    static void HeatOven(BlockEntityOven oven)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        FieldInfo? dataField = typeof(BlockEntityOven).GetField("bakingData", flags);
        if (dataField?.GetValue(oven) is not Array data)
        {
            return;
        }

        for (int i = 0; i < data.Length; i++)
        {
            object? entry = data.GetValue(i);
            FieldInfo? temp = entry?.GetType().GetField("temp", flags);
            temp?.SetValue(entry, 800f);
        }
    }

    void EnsureFloor(BlockPos pos)
    {
        IWorldAccessor world = World.Api.World;
        BlockPos below = pos.DownCopy();
        Block? dirt = world.GetBlock(new AssetLocation("game:soil-low-none"))
            ?? world.GetBlock(new AssetLocation("game:dirt"));
        if (dirt != null && world.BlockAccessor.GetBlock(below).Id == 0)
        {
            world.BlockAccessor.SetBlock(dirt.BlockId, below);
        }
    }
}
