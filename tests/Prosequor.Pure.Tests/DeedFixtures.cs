using Prosequor.Ability;
using Prosequor.Ability.Hooks;
using Prosequor.Data;
using Prosequor.Xp;
using Prosequor.Xp.Activity;
using Prosequor.Xp.Adapters;
using Vintagestory.API.Common;
using Xunit;

namespace Prosequor.Pure.Tests;

/// <summary>Pure fixtures for deed Emit planning, tokens, tables, and tagless warn.</summary>
public static class DeedFixtures
{
    public static void VerifyAll()
    {
        VerifyDeedTokenTags();
        VerifyCallerReservedParseAndMatch();
        VerifyOmitCallerNormalizesToHand();
        VerifyMultiSkillPlanPays();
        VerifyBombCallerPaysMining();
        VerifyAmountTableMetric();
        VerifyLifetimePay();
        VerifyFlatIgnoresQuantity();
        VerifyCraftingVoxelFlatProgress();
        VerifyMissingResistanceUsesTableZero();
        VerifyMissingLifetimeUsesTableZeroOverStages();
        VerifyPayCompileRejects();
        VerifyQuantityExclude();
        VerifyQuantityInclude();
        VerifyDomesticatedHarvestQuantity();
        VerifyPayeeResolution();
        VerifyFedAnimalDeed();
        VerifyOfflineMailboxFromPlan();
        VerifyTaglessDeedWarns();
        VerifyTailoringClothLeatherAndHidePays();
        VerifyPanningCompletePays();
        VerifyQuenchAndTemperPayOne();
    }

    static void VerifyPanningCompletePays()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("pan");
        collections.AddCode("pan", "game:pan-wooden");

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "prosequor:panning-complete",
                    amount = new Newtonsoft.Json.Linq.JValue(0.1),
                    pay = new Newtonsoft.Json.Linq.JValue("quantity"),
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["harvested", "caller:<pan>"]
                    }
                },
                "panning",
                1,
                collections,
                out XpRule rule,
                out string compileError))
        {
            Assert.Fail(string.Format(
                "[prosequor] panning complete compile failed: {0}",
                compileError));
            return;
        }

        FixedAmountRules rules = new(rule);
        const string nugget = "game:nugget-nativecopper";

        IReadOnlyList<Deed.PlannedPay> one = PlanPanning(rules, collections, "game:pan-wooden", nugget, 1);
        if (one.Count != 1 || Math.Abs(one[0].Amount - 0.1f) > 0.0001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] panning complete should pay 0.1 for one item, got count={0} amount={1}",
                one.Count,
                one.Count > 0 ? one[0].Amount : 0f));
        }

        IReadOnlyList<Deed.PlannedPay> two = PlanPanning(rules, collections, "game:pan-wooden", nugget, 2);
        if (two.Count != 1 || Math.Abs(two[0].Amount - 0.2f) > 0.0001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] panning complete should pay 0.2 for two items, got count={0} amount={1}",
                two.Count,
                two.Count > 0 ? two[0].Amount : 0f));
        }

        IReadOnlyList<Deed.PlannedPay> wrongCaller = PlanPanning(
            rules,
            collections,
            "game:shovel-copper",
            nugget,
            1);
        if (wrongCaller.Count != 0)
        {
            Assert.Fail("[prosequor] panning complete should not pay a non-pan caller.");
        }
    }

    static void VerifyQuenchAndTemperPayOne()
    {
        CollectionIndex collections = new();
        XpRule quench = AmountRule(
            "prosequor:quench",
            "metalworking",
            1f,
            order: 1,
            collections,
            tags: ["quenched"]);
        XpRule temper = AmountRule(
            "prosequor:temper",
            "metalworking",
            1f,
            order: 2,
            collections,
            tags: ["tempered"]);
        FixedAmountRules rules = new(quench, temper);

        IReadOnlyList<Deed.PlannedPay> quenched = PlanHeatTreat(rules, collections, DeedTokenTags.Quenched);
        if (quenched.Count != 1
            || quenched[0].SkillId != "metalworking"
            || Math.Abs(quenched[0].Amount - 1f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Quench must pay 1 metalworking XP.");
        }

        IReadOnlyList<Deed.PlannedPay> tempered = PlanHeatTreat(rules, collections, DeedTokenTags.Tempered);
        if (tempered.Count != 1
            || tempered[0].SkillId != "metalworking"
            || Math.Abs(tempered[0].Amount - 1f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Temper must pay 1 metalworking XP.");
        }

        IReadOnlyList<Deed.PlannedPay> other = PlanHeatTreat(rules, collections, DeedTokenTags.Crafted);
        if (other.Count != 0)
        {
            Assert.Fail("[prosequor] Heat-treat rules must not match a crafted deed.");
        }
    }

    static IReadOnlyList<Deed.PlannedPay> PlanHeatTreat(
        FixedAmountRules rules,
        CollectionIndex collections,
        string token) =>
        Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { token },
            caller: CallerIdentities.Hand,
            target: "game:pickaxe-copper",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 1,
            craftCount: 1);

    static IReadOnlyList<Deed.PlannedPay> PlanPanning(
        FixedAmountRules rules,
        CollectionIndex collections,
        string caller,
        string dropCode,
        int quantity) =>
        Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Harvested },
            caller: caller,
            target: "game:gravel-granite",
            mount: null,
            ground: null,
            lastCraft: null,
            new Deed.Channels(
                Resistance: 0f,
                ResistanceMin: 0f,
                ResistanceMax: 0f,
                HasResistance: false,
                Voxels: 0f,
                VoxelsMin: 0f,
                VoxelsMax: 0f,
                HasVoxels: false,
                Quantity: quantity,
                Ingredients: 0,
                QuantityUnits: [new Deed.QuantityUnit(dropCode, quantity)]));

    static void VerifyDeedTokenTags()
    {
        if (DeedToken.BlockBroken.ToTag() != DeedTokenTags.BlockBroken
            || DeedToken.Crafted.ToTag() != DeedTokenTags.Crafted
            || DeedToken.Crafting.ToTag() != DeedTokenTags.VoxelWork
            || DeedToken.VoxelFinished.ToTag() != DeedTokenTags.VoxelFinished
            || !DeedTokenTags.TryParse("voxel-finished", out DeedToken voxelFinished)
            || voxelFinished != DeedToken.VoxelFinished
            || DeedToken.KilnFired.ToTag() != DeedTokenTags.KilnFired
            || DeedToken.Grown.ToTag() != DeedTokenTags.Grown
            || !DeedTokenTags.TryParse("fishing-catch", out DeedToken t)
            || t != DeedToken.FishingCatch
            || !DeedTokenTags.TryParse("saddle-break", out DeedToken s)
            || s != DeedToken.SaddleBreak
            || !DeedTokenTags.TryParse("grown", out DeedToken g)
            || g != DeedToken.Grown
            || !DeedTokenTags.TryParse("crop-grown", out DeedToken legacy)
            || legacy != DeedToken.Grown
            || DeedToken.TillSoil.ToTag() != DeedTokenTags.TillSoil
            || !DeedTokenTags.TryParse("till-soil", out DeedToken till)
            || till != DeedToken.TillSoil
            || DeedToken.Butchered.ToTag() != DeedTokenTags.Butchered
            || !DeedTokenTags.TryParse("butchered", out DeedToken butcher)
            || butcher != DeedToken.Butchered
            || DeedToken.Hunted.ToTag() != DeedTokenTags.Hunted
            || !DeedTokenTags.TryParse("hunted", out DeedToken hunted)
            || hunted != DeedToken.Hunted
            || DeedToken.Trapped.ToTag() != DeedTokenTags.Trapped
            || !DeedTokenTags.TryParse("trapped", out DeedToken trapped)
            || trapped != DeedToken.Trapped
            || DeedToken.FertilizerAbsorbed.ToTag() != DeedTokenTags.FertilizerAbsorbed
            || !DeedTokenTags.TryParse("fertilizer-absorbed", out DeedToken fert)
            || fert != DeedToken.FertilizerAbsorbed
            || DeedToken.FedAnimal.ToTag() != DeedTokenTags.FedAnimal
            || !DeedTokenTags.TryParse("fed-animal", out DeedToken fed)
            || fed != DeedToken.FedAnimal
            || !DeedTokenTags.TryParse("trough-eaten", out DeedToken troughAlias)
            || troughAlias != DeedToken.FedAnimal
            || DeedTokenTags.Canonical("trough-eaten") != DeedTokenTags.FedAnimal
            || DeedToken.Panned.ToTag() != DeedTokenTags.Panned
            || !DeedTokenTags.TryParse("panned", out DeedToken panned)
            || panned != DeedToken.Panned
            || DeedToken.Quenched.ToTag() != DeedTokenTags.Quenched
            || !DeedTokenTags.TryParse("quenched", out DeedToken quenched)
            || quenched != DeedToken.Quenched
            || DeedToken.Tempered.ToTag() != DeedTokenTags.Tempered
            || !DeedTokenTags.TryParse("tempered", out DeedToken tempered)
            || tempered != DeedToken.Tempered
            || DeedToken.HammerSlag.ToTag() != DeedTokenTags.HammerSlag
            || !DeedTokenTags.TryParse("hammer-slag", out DeedToken slag)
            || slag != DeedToken.HammerSlag
            || DeedToken.HammerSplit.ToTag() != DeedTokenTags.HammerSplit
            || !DeedTokenTags.TryParse("hammer-split", out DeedToken split)
            || split != DeedToken.HammerSplit
            || Deed.Activity != "prosequor:deed")
        {
            Assert.Fail("[prosequor] DeedToken tag map failed.");
        }
    }

    static void VerifyCallerReservedParseAndMatch()
    {
        if (EventFactBuilder.CallerOrHand((IPlayer?)null) != CallerIdentities.Hand
            || EventFactBuilder.CallerOrHand((ItemStack?)null) != CallerIdentities.Hand)
        {
            Assert.Fail("[prosequor] empty harvest caller should be @hand.");
        }

        CollectionIndex collections = new();
        collections.EnsureKey("shovel");
        collections.AddCode("shovel", "game:shovel-copper");
        collections.EnsureKey("knife");
        collections.AddCode("knife", "game:knife-generic-flint");

        if (!TagCriterionParser.TryParse("caller:@hand", collections, out TagCriterion? hand, out _)
            || hand is not RoleIdentityCriterion handId
            || handId.Role != FactRole.Caller
            || handId.Identity != CallerIdentities.Hand)
        {
            Assert.Fail("[prosequor] caller:@hand should parse as reserved identity.");
        }

        if (!TagCriterionParser.TryParse("caller:@grid", collections, out TagCriterion? grid, out _)
            || grid is not RoleIdentityCriterion)
        {
            Assert.Fail("[prosequor] caller:@grid should parse.");
        }

        if (!TagCriterionParser.TryParse("caller:@trough", collections, out TagCriterion? trough, out _)
            || trough is not RoleIdentityCriterion troughId
            || troughId.Identity != CallerIdentities.Trough
            || !TagCriterionParser.TryParse("caller:@crop", collections, out TagCriterion? crop, out _)
            || crop is not RoleIdentityCriterion cropId
            || cropId.Identity != CallerIdentities.Crop
            || !TagCriterionParser.TryParse("caller:@loose", collections, out TagCriterion? loose, out _)
            || loose is not RoleIdentityCriterion looseId
            || looseId.Identity != CallerIdentities.Loose
            || !TagCriterionParser.TryParse("caller:@handfed", collections, out TagCriterion? handFed, out _)
            || handFed is not RoleIdentityCriterion handFedId
            || handFedId.Identity != CallerIdentities.HandFed)
        {
            Assert.Fail("[prosequor] feed callers @trough / @crop / @loose / @handfed should parse.");
        }

        if (!TagCriterionParser.TryParse("held:<shovel>", collections, out TagCriterion? heldAlias, out _)
            || heldAlias is not RoleCollectionCriterion heldCol
            || heldCol.Role != FactRole.Caller)
        {
            Assert.Fail("[prosequor] held:<shovel> alias should compile to caller collection.");
        }

        if (TagCriterionParser.TryParse("caller:@foo", collections, out _, out string bogusError)
            || string.IsNullOrWhiteSpace(bogusError)
            || !bogusError.Contains("@foo", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail("[prosequor] caller:@foo should reject unknown reserved identity.");
        }

        if (TagCriterionParser.TryParse("target:@hand", collections, out _, out _))
        {
            Assert.Fail("[prosequor] @hand must not be valid on target.");
        }

        AbilityAction handFact = new()
        {
            Verb = Deed.Activity,
            ActorUid = "p",
            Caller = CallerIdentities.Hand
        };
        AbilityAction shovelFact = new()
        {
            Verb = Deed.Activity,
            ActorUid = "p",
            Caller = "game:shovel-copper"
        };

        if (!hand.Matches(handFact, collections) || hand.Matches(shovelFact, collections))
        {
            Assert.Fail("[prosequor] caller:@hand match failed.");
        }

        if (!TagCriterionParser.TryParse("caller:<knife>", collections, out TagCriterion? knife, out _)
            || knife is not RoleCollectionCriterion knifeCol
            || knifeCol.Role != FactRole.Caller)
        {
            Assert.Fail("[prosequor] caller:<knife> should compile to a caller collection.");
        }

        AbilityAction knifeFact = new()
        {
            Verb = Deed.Activity,
            ActorUid = "p",
            Caller = "game:knife-generic-flint"
        };
        if (!knife.Matches(knifeFact, collections)
            || knife.Matches(handFact, collections)
            || hand.Matches(knifeFact, collections))
        {
            Assert.Fail("[prosequor] caller:<knife> vs caller:@hand must be distinguishable.");
        }

        if (!heldAlias.Matches(shovelFact, collections) || heldAlias.Matches(handFact, collections))
        {
            Assert.Fail("[prosequor] held:<shovel> alias match failed.");
        }
    }

    static void VerifyOmitCallerNormalizesToHand()
    {
        CollectionIndex collections = new();
        XpRule handOnly = AmountRule(
            "hand-only",
            "digging",
            2f,
            order: 1,
            collections,
            tags: ["caller:@hand"]);

        FixedAmountRules rules = new(handOnly);
        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            rules,
            collections,
            "player-1",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase),
            caller: null,
            target: "game:soil-low-none",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        if (pays.Count != 1
            || pays[0].Fact.Caller != CallerIdentities.Hand)
        {
            Assert.Fail("[prosequor] Deed omit caller should normalize to @hand.");
        }
    }

    static void VerifyMultiSkillPlanPays()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("soil");
        collections.EnsureKey("shovel");
        collections.EnsureKey("wood");
        collections.EnsureKey("axe");
        collections.AddCode("soil", "game:soil-low-none");
        collections.AddCode("shovel", "game:shovel-copper");
        collections.AddCode("wood", "game:log-oak");
        collections.AddCode("axe", "game:axe-copper");

        XpRule dig = AmountRule(
            "dig",
            "digging",
            3f,
            order: 1,
            collections,
            tags: ["block-broken", "target:<soil>", "caller:<shovel>"]);
        XpRule alsoDig = AmountRule(
            "also-dig",
            "mining",
            9f,
            order: 2,
            collections,
            tags: ["block-broken", "target:<soil>", "caller:<shovel>"]);
        XpRule miss = AmountRule(
            "miss",
            "forestry",
            100f,
            order: 3,
            collections,
            tags: ["block-broken", "target:<wood>", "caller:<axe>"]);

        FixedAmountRules rules = new(dig, alsoDig, miss);
        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            rules,
            collections,
            "player-1",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: "game:shovel-copper",
            target: "game:soil-low-none",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        if (pays.Count != 2
            || pays.All(p => p.SkillId != "digging")
            || pays.All(p => p.SkillId != "mining")
            || pays.Any(p => p.SkillId == "forestry"))
        {
            Assert.Fail("[prosequor] Deed PlanPays should pay every matching skill.");
        }
    }

    static void VerifyBombCallerPaysMining()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("natural-stone");
        collections.EnsureKey("rock");
        collections.EnsureKey("ore");
        collections.EnsureKey("gemstone");
        collections.EnsureKey("pickaxe");
        collections.EnsureKey("bombs");
        collections.AddCode("ore", "game:ore-bituminouscoal-rich-granite");
        collections.AddCode("pickaxe", "game:pickaxe-copper");
        collections.AddCode("bombs", "game:bomb-ore");

        XpRule mine = AmountRule(
            "mine-mining",
            "mining",
            3f,
            order: 1,
            collections,
            tags: ["block-broken", "target:<rock,ore,gemstone>", "caller:<pickaxe,bombs>"]);

        FixedAmountRules rules = new(mine);
        IReadOnlyList<Deed.PlannedPay> bomb = Deed.PlanPays(
            rules,
            collections,
            "player-1",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: "game:bomb-ore",
            target: "game:ore-bituminouscoal-rich-granite",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);
        IReadOnlyList<Deed.PlannedPay> pickaxe = Deed.PlanPays(
            rules,
            collections,
            "player-1",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: "game:pickaxe-copper",
            target: "game:ore-bituminouscoal-rich-granite",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);
        IReadOnlyList<Deed.PlannedPay> hand = Deed.PlanPays(
            rules,
            collections,
            "player-1",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: CallerIdentities.Hand,
            target: "game:ore-bituminouscoal-rich-granite",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        if (bomb.Count != 1
            || bomb[0].SkillId != "mining"
            || pickaxe.Count != 1
            || pickaxe[0].SkillId != "mining"
            || hand.Count != 0)
        {
            Assert.Fail("[prosequor] Mining block-broken should pay pickaxe and bombs, not @hand.");
        }
    }

    static void VerifyAmountTableMetric()
    {
        CollectionIndex collections = new();
        List<TagCriterion> brokenCriteria = [new TokenCriterion { Token = DeedTokenTags.BlockBroken }];
        XpRule tableRule = new()
        {
            Id = "table",
            Activity = Deed.Activity,
            SkillId = "mining",
            Amount = 0f,
            AmountTable = [1f, 5f, 10f],
            Rate = 0f,
            Pay = XpPayChannel.Resistance,
            Criteria = brokenCriteria,
            Priority = 0,
            SourceOrder = 1,
            MatchScore = XpRuleMatcher.Score(brokenCriteria, 0, 1)
        };

        FixedAmountRules rules = new(tableRule);
        IReadOnlyList<Deed.PlannedPay> low = Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: CallerIdentities.Hand,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 1f,
            metricMin: 1f,
            metricMax: 10f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: BlockBreakHardnessCatalog.DomainMine);
        IReadOnlyList<Deed.PlannedPay> high = Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: CallerIdentities.Hand,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 10f,
            metricMin: 1f,
            metricMax: 10f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: BlockBreakHardnessCatalog.DomainMine);

        if (low.Count != 1 || low[0].Amount != 1f || high.Count != 1 || high[0].Amount != 10f)
        {
            Assert.Fail("[prosequor] Deed amount table metric mapping failed.");
        }
    }

    static void VerifyLifetimePay()
    {
        CollectionIndex collections = new();
        List<TagCriterion> grownCriteria =
        [
            new TokenCriterion { Token = DeedTokenTags.Grown },
            new AbsentTokenCriterion { Token = DeedTokenTags.IsWild }
        ];
        XpRule lifetimeRule = new()
        {
            Id = "crop-life",
            Activity = Deed.Activity,
            SkillId = "farming",
            Amount = 0f,
            AmountTable = [2f, 7f, 20f],
            Rate = 0f,
            Pay = XpPayChannel.Lifetime,
            Criteria = grownCriteria,
            Priority = 0,
            SourceOrder = 1,
            MatchScore = XpRuleMatcher.Score(grownCriteria, 0, 1)
        };

        FixedAmountRules rules = new(lifetimeRule);
        HashSet<string> tokens = new(StringComparer.OrdinalIgnoreCase)
        {
            DeedTokenTags.Grown
        };

        // Min knot 2 / 5 stages = 0.4
        IReadOnlyList<Deed.PlannedPay> low = Deed.PlanPays(
            rules,
            collections,
            "p",
            tokens,
            caller: CallerIdentities.Hand,
            target: "game:crop-turnip-2",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 9f,
            metricMin: 9f,
            metricMax: 30f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: Deed.MetricDomainCropLifetime,
            growthStages: 5);
        // Mid of [9,30] → knot 7 / 5 = 1.4
        IReadOnlyList<Deed.PlannedPay> mid = Deed.PlanPays(
            rules,
            collections,
            "p",
            tokens,
            caller: CallerIdentities.Hand,
            target: "game:crop-carrot-2",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 19.5f,
            metricMin: 9f,
            metricMax: 30f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: Deed.MetricDomainCropLifetime,
            growthStages: 5);
        // Max knot 20 / 5 = 4
        IReadOnlyList<Deed.PlannedPay> high = Deed.PlanPays(
            rules,
            collections,
            "p",
            tokens,
            caller: CallerIdentities.Hand,
            target: "game:crop-pineapple-2",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 30f,
            metricMin: 9f,
            metricMax: 30f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: Deed.MetricDomainCropLifetime,
            growthStages: 5);
        // Scalar lifetime 10 / 5 stages = 2 (table path with constant via ResolveAmount)
        XpRule scalarLife = new()
        {
            Id = "crop-life-scalar",
            Activity = Deed.Activity,
            SkillId = "farming",
            Amount = 10f,
            AmountTable = null,
            Rate = 0f,
            Pay = XpPayChannel.Lifetime,
            Criteria = grownCriteria,
            Priority = 0,
            SourceOrder = 1,
            MatchScore = XpRuleMatcher.Score(grownCriteria, 0, 1)
        };
        IReadOnlyList<Deed.PlannedPay> split = Deed.PlanPays(
            new FixedAmountRules(scalarLife),
            collections,
            "p",
            tokens,
            caller: CallerIdentities.Hand,
            target: "game:crop-carrot-2",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 15f,
            metricMin: 9f,
            metricMax: 30f,
            totalUnits: 0,
            craftCount: 1,
            metricDomain: Deed.MetricDomainCropLifetime,
            growthStages: 5);

        if (low.Count != 1
            || Math.Abs(low[0].Amount - 0.4f) > 0.0001f
            || mid.Count != 1
            || Math.Abs(mid[0].Amount - 1.4f) > 0.0001f
            || high.Count != 1
            || Math.Abs(high[0].Amount - 4f) > 0.0001f
            || split.Count != 1
            || Math.Abs(split[0].Amount - 2f) > 0.0001f)
        {
            Assert.Fail(
                $"[prosequor] Lifetime pay failed: low={Fmt(low)} mid={Fmt(mid)} high={Fmt(high)} split={Fmt(split)}.");
        }

        static string Fmt(IReadOnlyList<Deed.PlannedPay> pays) =>
            pays.Count == 0 ? "none" : pays[0].Amount.ToString("0.###");
    }

    static void VerifyMissingLifetimeUsesTableZeroOverStages()
    {
        CollectionIndex collections = new();
        List<TagCriterion> grownCriteria = [new TokenCriterion { Token = DeedTokenTags.Grown }];
        XpRule tableRule = new()
        {
            Id = "life-miss",
            Activity = Deed.Activity,
            SkillId = "farming",
            Amount = 0f,
            AmountTable = [2f, 7f, 20f],
            Rate = 0f,
            Pay = XpPayChannel.Lifetime,
            Criteria = grownCriteria,
            Priority = 0,
            SourceOrder = 1,
            MatchScore = XpRuleMatcher.Score(grownCriteria, 0, 1)
        };

        // No lifetime channel — amount[0]=2 / 5 stages = 0.4
        Deed.Channels emptyLife = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 1,
            Ingredients: 0,
            GrowthStages: 5);

        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            new FixedAmountRules(tableRule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Grown },
            caller: CallerIdentities.Hand,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            emptyLife);

        if (pays.Count != 1 || Math.Abs(pays[0].Amount - 0.4f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Missing lifetime should fall back to amount[0] / stages.");
        }
    }

    static void VerifyFlatIgnoresQuantity()
    {
        CollectionIndex collections = new();
        XpRule flat = AmountRule(
            "flat-fish",
            "fishing",
            5f,
            order: 1,
            collections,
            tags: ["fishing-catch"]);

        FixedAmountRules rules = new(flat);
        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.FishingCatch },
            caller: CallerIdentities.Hand,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 9f,
            metricMin: 1f,
            metricMax: 10f,
            totalUnits: 12,
            craftCount: 7);

        if (pays.Count != 1 || Math.Abs(pays[0].Amount - 5f) > 0.001f)
        {
            Assert.Fail("[prosequor] Omitted pay (flat) must ignore quantity/ingredients/metrics.");
        }

        if (flat.Pay != XpPayChannel.Flat)
        {
            Assert.Fail("[prosequor] AmountRule helper should default Pay to flat.");
        }
    }

    /// <summary>
    /// Clay-form / smith-work style: flat 0.01 per crafting emit; N novel voxels → N × 0.01.
    /// </summary>
    static void VerifyCraftingVoxelFlatProgress()
    {
        CollectionIndex collections = new();
        collections.AddCode("clay-formed", "game:bowl-blue");
        collections.AddCode("smithing-formed", "game:ingot-copper");
        collections.AddCode("clayform", "game:clayform");
        collections.AddCode("anvil", "game:anvil-copper");

        XpRule clayVoxel = AmountRule(
            "prosequor:clay-form-voxel",
            "clayforming",
            0.01f,
            order: 1,
            collections,
            tags: ["voxel-work", "caller:<clayform>", "target:<clay-formed>"]);
        XpRule smithWork = AmountRule(
            "prosequor:smith-work",
            "metalworking",
            0.01f,
            order: 1,
            collections,
            tags: ["voxel-work", "caller:<anvil>", "target:<smithing-formed>"]);

        FixedAmountRules clayRules = new(clayVoxel);
        IReadOnlyList<Deed.PlannedPay> oneClay = Deed.PlanPays(
            clayRules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.VoxelWork },
            caller: "game:clayform",
            target: "game:bowl-blue",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        if (oneClay.Count != 1 || Math.Abs(oneClay[0].Amount - 0.01f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Clay-form voxel rule must pay flat 0.01 per emit.");
        }

        // Quantity on a single emit must not scale flat crafting progress.
        IReadOnlyList<Deed.PlannedPay> withQuantity = Deed.PlanPays(
            clayRules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.VoxelWork },
            caller: "game:clayform",
            target: "game:bowl-blue",
            mount: null,
            ground: null,
            lastCraft: null,
            Deed.BuildChannels(
                metric: 0f,
                metricMin: 0f,
                metricMax: 0f,
                metricDomain: null,
                totalUnits: 0,
                craftCount: 10,
                quantityUnits: [new Deed.QuantityUnit("game:bowl-blue", 10)]));

        if (withQuantity.Count != 1 || Math.Abs(withQuantity[0].Amount - 0.01f) > 0.0001f)
        {
            Assert.Fail(
                "[prosequor] Flat clay-form must ignore quantity; N voxels are N separate emits.");
        }

        const int novelVoxels = 10;
        if (Math.Abs(oneClay[0].Amount * novelVoxels - 0.1f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Ten clay voxel emits should total 0.1 XP.");
        }

        FixedAmountRules smithRules = new(smithWork);
        IReadOnlyList<Deed.PlannedPay> oneSmith = Deed.PlanPays(
            smithRules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.VoxelWork },
            caller: "game:anvil-copper",
            target: "game:ingot-copper",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        if (oneSmith.Count != 1 || Math.Abs(oneSmith[0].Amount - 0.01f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Smith-work rule must pay flat 0.01 per emit.");
        }

        if (Math.Abs(oneSmith[0].Amount * novelVoxels - 0.1f) > 0.0001f)
        {
            Assert.Fail("[prosequor] Ten smith voxel emits should total 0.1 XP.");
        }
    }

    static void VerifyMissingResistanceUsesTableZero()
    {
        CollectionIndex collections = new();
        List<TagCriterion> brokenCriteria = [new TokenCriterion { Token = DeedTokenTags.BlockBroken }];
        XpRule tableRule = new()
        {
            Id = "table-miss",
            Activity = Deed.Activity,
            SkillId = "digging",
            Amount = 0f,
            AmountTable = [1f, 5f, 10f],
            Rate = 0f,
            Pay = XpPayChannel.Resistance,
            Criteria = brokenCriteria,
            Priority = 0,
            SourceOrder = 1,
            MatchScore = XpRuleMatcher.Score(brokenCriteria, 0, 1)
        };

        // Craft emit: no resistance channel published.
        Deed.Channels craftOnly = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 3,
            Ingredients: 0);

        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            new FixedAmountRules(tableRule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.BlockBroken },
            caller: CallerIdentities.Hand,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            craftOnly);

        if (pays.Count != 1 || pays[0].Amount != 1f)
        {
            Assert.Fail("[prosequor] Missing resistance should fall back to amount[0].");
        }
    }

    static void VerifyPayCompileRejects()
    {
        CollectionIndex collections = new();

        if (XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "pay-array",
                    amount = new Newtonsoft.Json.Linq.JValue(1),
                    pay = new Newtonsoft.Json.Linq.JArray("ingredients", "quantity"),
                    when = new XpRuleWhenJson { activity = Deed.Activity }
                },
                "fixture",
                1,
                collections,
                out _,
                out string payArrayError)
            || !payArrayError.Contains("single", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(string.Format(
                "[prosequor] pay array should reject: {0}",
                payArrayError));
        }

        if (XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "unknown-pay",
                    amount = new Newtonsoft.Json.Linq.JValue(1),
                    pay = new Newtonsoft.Json.Linq.JValue("drop"),
                    when = new XpRuleWhenJson { activity = Deed.Activity }
                },
                "fixture",
                2,
                collections,
                out _,
                out string unknownError)
            || !unknownError.Contains("unknown", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(string.Format(
                "[prosequor] unknown pay channel should reject: {0}",
                unknownError));
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "omit-pay",
                    amount = new Newtonsoft.Json.Linq.JValue(7),
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["fishing-catch"]
                    }
                },
                "fixture",
                3,
                collections,
                out XpRule omitted,
                out string omitError)
            || omitted.Pay != XpPayChannel.Flat)
        {
            Assert.Fail(string.Format(
                "[prosequor] omitted pay should default to flat: {0}",
                omitError));
        }

        if (XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "exclude-no-quantity",
                    amount = new Newtonsoft.Json.Linq.JValue(1),
                    exclude = ["game:stick"],
                    when = new XpRuleWhenJson { activity = Deed.Activity }
                },
                "fixture",
                4,
                collections,
                out _,
                out string excludeError)
            || !excludeError.Contains("quantity", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(string.Format(
                "[prosequor] exclude without quantity should reject: {0}",
                excludeError));
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "lifetime-table",
                    amount = new Newtonsoft.Json.Linq.JArray(2, 7, 20),
                    pay = new Newtonsoft.Json.Linq.JValue("lifetime"),
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["grown", "!is-wild"]
                    }
                },
                "farming",
                5,
                collections,
                out XpRule lifetime,
                out string lifeError)
            || lifetime.Pay != XpPayChannel.Lifetime
            || lifetime.AmountTable == null
            || lifetime.AmountTable.Count != 3)
        {
            Assert.Fail(string.Format(
                "[prosequor] pay lifetime with amount table should compile: {0}",
                lifeError));
        }
    }

    static void VerifyQuantityExclude()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("stick");
        collections.AddCode("stick", "game:stick");

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "harvest-filtered",
                    amount = new Newtonsoft.Json.Linq.JValue(2),
                    pay = new Newtonsoft.Json.Linq.JValue("quantity"),
                    exclude = ["<stick>", "game:drygrass"],
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["harvested"]
                    }
                },
                "farming",
                1,
                collections,
                out XpRule rule,
                out string compileError)
            || rule.Exclude.IsEmpty)
        {
            Assert.Fail(string.Format(
                "[prosequor] quantity exclude compile failed: {0}",
                compileError));
            return;
        }

        Deed.Channels parts = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 5,
            Ingredients: 0,
            QuantityUnits:
            [
                new Deed.QuantityUnit("game:grain-spelt", 3),
                new Deed.QuantityUnit("game:stick", 1),
                new Deed.QuantityUnit("game:drygrass", 1)
            ]);

        IReadOnlyList<Deed.PlannedPay> filtered = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Harvested },
            caller: CallerIdentities.Hand,
            target: "game:crop-spelt",
            mount: null,
            ground: null,
            lastCraft: null,
            parts);

        // 3 grain × 2 XP = 6
        if (filtered.Count != 1 || Math.Abs(filtered[0].Amount - 6f) > 0.001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] quantity exclude units filter failed, amount={0}",
                filtered.Count == 0 ? "none" : filtered[0].Amount.ToString()));
        }

        Deed.Channels targetGate = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 4,
            Ingredients: 0);

        IReadOnlyList<Deed.PlannedPay> gated = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Harvested },
            caller: CallerIdentities.Hand,
            target: "game:stick",
            mount: null,
            ground: null,
            lastCraft: null,
            targetGate);

        if (gated.Count != 0)
        {
            Assert.Fail("[prosequor] exclude should zero quantity when target matches and no units list.");
        }
    }

    static void VerifyQuantityInclude()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("meat");
        collections.EnsureKey("fat");
        collections.EnsureKey("hide");
        collections.AddCode("meat", "game:redmeat-raw");
        collections.AddCode("fat", "game:fat");
        collections.AddCode("hide", "game:hide-raw-small");

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "butcher-meat-fat",
                    amount = new Newtonsoft.Json.Linq.JValue(0.1),
                    pay = new Newtonsoft.Json.Linq.JValue("quantity"),
                    include = ["<meat>", "<fat>"],
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["butchered"]
                    }
                },
                "cooking",
                1,
                collections,
                out XpRule qtyRule,
                out string qtyError)
            || qtyRule.Include.IsEmpty)
        {
            Assert.Fail(string.Format(
                "[prosequor] quantity include compile failed: {0}",
                qtyError));
            return;
        }

        if (XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "include-no-channel",
                    amount = new Newtonsoft.Json.Linq.JValue(1),
                    include = ["<meat>"],
                    when = new XpRuleWhenJson { activity = Deed.Activity }
                },
                "fixture",
                2,
                collections,
                out _,
                out string includeError)
            || (!includeError.Contains("quantity", StringComparison.OrdinalIgnoreCase)
                && !includeError.Contains("ingredients", StringComparison.OrdinalIgnoreCase)))
        {
            Assert.Fail(string.Format(
                "[prosequor] include without quantity/ingredients should reject: {0}",
                includeError));
        }

        Deed.Channels parts = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 10,
            Ingredients: 0,
            QuantityUnits:
            [
                new Deed.QuantityUnit("game:redmeat-raw", 4),
                new Deed.QuantityUnit("game:fat", 2),
                new Deed.QuantityUnit("game:hide-raw-small", 1)
            ]);

        IReadOnlyList<Deed.PlannedPay> filtered = Deed.PlanPays(
            new FixedAmountRules(qtyRule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Butchered },
            caller: CallerIdentities.Hand,
            target: "game:pig-adult",
            mount: null,
            ground: null,
            lastCraft: null,
            parts);

        // (4 meat + 2 fat) × 0.1 = 0.6
        if (filtered.Count != 1 || Math.Abs(filtered[0].Amount - 0.6f) > 0.001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] quantity include units filter failed, amount={0}",
                filtered.Count == 0 ? "none" : filtered[0].Amount.ToString()));
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "meal-ingredients",
                    amount = new Newtonsoft.Json.Linq.JArray(0.1, 12),
                    pay = new Newtonsoft.Json.Linq.JValue("ingredients"),
                    include = ["<meat>"],
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["crafted"]
                    }
                },
                "cooking",
                3,
                collections,
                out XpRule ingRule,
                out string ingError)
            || ingRule.Include.IsEmpty)
        {
            Assert.Fail(string.Format(
                "[prosequor] ingredients include compile failed: {0}",
                ingError));
            return;
        }

        Deed.Channels meal = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 1,
            Ingredients: 8,
            HasIngredients: true,
            IngredientUnits:
            [
                new Deed.QuantityUnit("game:redmeat-raw", 3),
                new Deed.QuantityUnit("game:vegetable-carrot", 5)
            ]);

        IReadOnlyList<Deed.PlannedPay> mealPays = Deed.PlanPays(
            new FixedAmountRules(ingRule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Crafted },
            caller: CallerIdentities.Grid,
            target: "game:meal-meatystew",
            mount: null,
            ground: null,
            lastCraft: null,
            meal);

        float expected = AmountTableMath.ResolveAmount(
            ingRule.Amount,
            ingRule.AmountTable,
            3f,
            AmountTableMath.IngredientsMin,
            AmountTableMath.IngredientsMax);
        if (mealPays.Count != 1 || Math.Abs(mealPays[0].Amount - expected) > 0.001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] ingredients include filter failed, amount={0} expected={1}",
                mealPays.Count == 0 ? "none" : mealPays[0].Amount.ToString(),
                expected));
        }
    }

    static void VerifyDomesticatedHarvestQuantity()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("seed");
        collections.EnsureKey("crop");
        collections.EnsureKey("berry-bush");
        collections.EnsureKey("fruit-tree");
        collections.AddCode("seed", "game:seeds-carrot");
        collections.AddCode("crop", "game:crop-carrot-9");
        collections.AddCode("berry-bush", "game:fruitingbush-blueberry-ripe");

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "harvest-domesticated",
                    amount = new Newtonsoft.Json.Linq.JValue(0.01),
                    pay = new Newtonsoft.Json.Linq.JValue("quantity"),
                    exclude = ["<seed>"],
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["harvested", "!is-wild", "target:<crop, berry-bush, fruit-tree>"]
                    }
                },
                "farming",
                1,
                collections,
                out XpRule rule,
                out string compileError))
        {
            Assert.Fail(string.Format(
                "[prosequor] planted harvest compile failed: {0}",
                compileError));
            return;
        }

        Deed.Channels parts = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 1,
            Ingredients: 0,
            QuantityUnits:
            [
                new Deed.QuantityUnit("game:carrot", 4),
                new Deed.QuantityUnit("game:seeds-carrot", 2)
            ]);

        IReadOnlyList<Deed.PlannedPay> withDomesticated = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                DeedTokenTags.Harvested
            },
            caller: CallerIdentities.Hand,
            target: "game:crop-carrot-9",
            mount: null,
            ground: null,
            lastCraft: null,
            parts);

        if (withDomesticated.Count != 1 || Math.Abs(withDomesticated[0].Amount - 0.04f) > 0.0001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] planted harvest should pay 0.04, got count={0} amount={1}",
                withDomesticated.Count,
                withDomesticated.Count > 0 ? withDomesticated[0].Amount : 0f));
        }

        IReadOnlyList<Deed.PlannedPay> wild = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            {
                DeedTokenTags.Harvested,
                DeedTokenTags.IsWild
            },
            caller: CallerIdentities.Hand,
            target: "game:crop-carrot-9",
            mount: null,
            ground: null,
            lastCraft: null,
            parts);

        if (wild.Count != 0)
        {
            Assert.Fail("[prosequor] harvest with is-wild should not match.");
        }
    }

    static void VerifyPayeeResolution()
    {
        CollectionIndex collections = new();

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "omit-payee",
                    amount = new Newtonsoft.Json.Linq.JValue(5),
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["fishing-catch"]
                    }
                },
                "fishing",
                1,
                collections,
                out XpRule userRule,
                out string omitError)
            || userRule.Payee != XpPayee.User)
        {
            Assert.Fail(string.Format(
                "[prosequor] omitted payee should default to user: {0}",
                omitError));
            return;
        }

        if (XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "bad-payee-rate",
                    rate = 0.01f,
                    payee = "contributor",
                    when = new XpRuleWhenJson { activity = "prosequor:effort" }
                },
                "fishing",
                2,
                collections,
                out _,
                out string ratePayeeError)
            || !ratePayeeError.Contains("payee", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail(string.Format(
                "[prosequor] payee on rate rule should reject: {0}",
                ratePayeeError));
            return;
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "selected-contributor",
                    amount = new Newtonsoft.Json.Linq.JValue(10),
                    payee = "contributor",
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["trough-eaten"]
                    }
                },
                "husbandry",
                3,
                collections,
                out XpRule contributorRule,
                out string contribError)
            || contributorRule.Payee != XpPayee.Contributor)
        {
            Assert.Fail(string.Format(
                "[prosequor] contributor payee compile failed: {0}",
                contribError));
            return;
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "maker-payee",
                    amount = new Newtonsoft.Json.Linq.JValue(7),
                    payee = "maker",
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["grown", "!is-wild"]
                    }
                },
                "farming",
                5,
                collections,
                out XpRule makerRule,
                out string makerError)
            || makerRule.Payee != XpPayee.Maker)
        {
            Assert.Fail(string.Format(
                "[prosequor] maker payee compile failed: {0}",
                makerError));
            return;
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "all-contributors",
                    amount = new Newtonsoft.Json.Linq.JValue(10),
                    payee = "contributors",
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["trough-eaten"]
                    }
                },
                "husbandry",
                4,
                collections,
                out XpRule contributorsRule,
                out string allError)
            || contributorsRule.Payee != XpPayee.Contributors)
        {
            Assert.Fail(string.Format(
                "[prosequor] contributors payee compile failed: {0}",
                allError));
            return;
        }

        Deed.Channels emptyShares = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 1,
            Ingredients: 0);

        Deed.Channels withShares = emptyShares with
        {
            Contributors =
            [
                new Deed.ContributorShare("a", 3f),
                new Deed.ContributorShare("b", 1f),
                new Deed.ContributorShare("c", 1f)
            ],
            SelectedContributorUid = "b",
            MakerUid = "planter"
        };

        HashSet<string> tokens = new(StringComparer.OrdinalIgnoreCase) { "trough-eaten" };

        IReadOnlyList<Deed.PlannedPay> selectedOnly = Deed.PlanPays(
            new FixedAmountRules(contributorRule),
            collections,
            playerUid: "",
            tokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            withShares);

        if (selectedOnly.Count != 1
            || selectedOnly[0].Fact.ActorUid != "b"
            || Math.Abs(selectedOnly[0].Amount - 10f) > 0.001f)
        {
            Assert.Fail(string.Format(
                "[prosequor] payee contributor should pay selected uid full grant, got count={0} uid={1} amt={2}",
                selectedOnly.Count,
                selectedOnly.Count > 0 ? selectedOnly[0].Fact.ActorUid : "-",
                selectedOnly.Count > 0 ? selectedOnly[0].Amount : 0f));
        }

        IReadOnlyList<Deed.PlannedPay> missingSelected = Deed.PlanPays(
            new FixedAmountRules(contributorRule),
            collections,
            playerUid: "actor",
            tokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            emptyShares with { Contributors = withShares.Contributors });

        if (missingSelected.Count != 0)
        {
            Assert.Fail("[prosequor] payee contributor without selectedContributorUid should pay nobody.");
        }

        HashSet<string> grownTokens = new(StringComparer.OrdinalIgnoreCase)
        {
            "grown"
        };

        IReadOnlyList<Deed.PlannedPay> makerPays = Deed.PlanPays(
            new FixedAmountRules(makerRule),
            collections,
            playerUid: "",
            grownTokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            withShares);

        if (makerPays.Count != 1
            || makerPays[0].Fact.ActorUid != "planter"
            || Math.Abs(makerPays[0].Amount - 7f) > 0.001f)
        {
            Assert.Fail("[prosequor] payee maker should pay emit makerUid.");
        }

        IReadOnlyList<Deed.PlannedPay> missingMaker = Deed.PlanPays(
            new FixedAmountRules(makerRule),
            collections,
            playerUid: "actor",
            grownTokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            emptyShares);

        if (missingMaker.Count != 0)
        {
            Assert.Fail("[prosequor] payee maker without makerUid should pay nobody.");
        }

        IReadOnlyList<Deed.PlannedPay> weighted = Deed.PlanPays(
            new FixedAmountRules(contributorsRule),
            collections,
            playerUid: "",
            tokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            withShares);

        if (weighted.Count != 3
            || Math.Abs(weighted.First(p => p.Fact.ActorUid == "a").Amount - 6f) > 0.001f
            || Math.Abs(weighted.First(p => p.Fact.ActorUid == "b").Amount - 2f) > 0.001f
            || Math.Abs(weighted.First(p => p.Fact.ActorUid == "c").Amount - 2f) > 0.001f)
        {
            Assert.Fail("[prosequor] payee contributors should split 3/1/1 → 6/2/2.");
        }

        IReadOnlyList<Deed.PlannedPay> emptyContrib = Deed.PlanPays(
            new FixedAmountRules(contributorsRule),
            collections,
            playerUid: "actor",
            tokens,
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            emptyShares);

        if (emptyContrib.Count != 0)
        {
            Assert.Fail("[prosequor] payee contributors with empty shares should pay nobody.");
        }

        IReadOnlyList<Deed.PlannedPay> blankUser = Deed.PlanPays(
            new FixedAmountRules(userRule),
            collections,
            playerUid: "",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.FishingCatch },
            caller: null,
            target: null,
            mount: null,
            ground: null,
            lastCraft: null,
            withShares);

        if (blankUser.Count != 0)
        {
            Assert.Fail("[prosequor] blank actor + payee user should skip.");
        }

        IReadOnlyList<(string PlayerUid, float Amount)> slices = Deed.ResolvePayees(
            XpPayee.Contributors,
            actorUid: null,
            makerUid: null,
            selectedContributorUid: null,
            contributors:
            [
                new Deed.ContributorShare("a", 3f),
                new Deed.ContributorShare("b", 1f),
                new Deed.ContributorShare("c", 1f)
            ],
            grant: 10f);

        if (slices.Count != 3
            || Math.Abs(slices[0].Amount - 6f) > 0.001f
            || Math.Abs(slices[1].Amount - 2f) > 0.001f
            || Math.Abs(slices[2].Amount - 2f) > 0.001f)
        {
            Assert.Fail("[prosequor] ResolvePayees weighted split failed.");
        }
    }

    static void VerifyFedAnimalDeed()
    {
        CollectionIndex collections = new();
        if (!TagCriterionParser.TryParse("trough-eaten", collections, out TagCriterion? alias, out string aliasError)
            || alias is not TokenCriterion aliasToken
            || aliasToken.Token != DeedTokenTags.FedAnimal)
        {
            Assert.Fail($"[prosequor] trough-eaten should compile as fed-animal: {aliasError}");
        }

        if (!TagCriterionParser.TryParse("caller:@loose", collections, out TagCriterion? loose, out _)
            || loose is not RoleIdentityCriterion looseId
            || looseId.Identity != CallerIdentities.Loose)
        {
            Assert.Fail("[prosequor] caller:@loose should parse.");
        }

        if (!AnimalFeedXp.IsRealPlayer("dropper")
            || AnimalFeedXp.IsRealPlayer(null)
            || AnimalFeedXp.IsRealPlayer("  ")
            || AnimalFeedXp.IsRealPlayer(HusbandryFriendliness.AnonContributorUid))
        {
            Assert.Fail("[prosequor] feed payer should reject blank and sentinel uids.");
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "feed",
                    amount = new Newtonsoft.Json.Linq.JValue(0.1),
                    payee = "contributor",
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["fed-animal", "friendly", "caller:@loose", "input:game:grain"]
                    }
                },
                "husbandry",
                1,
                collections,
                out XpRule rule,
                out string compileError)
            || rule.Payee != XpPayee.Contributor)
        {
            Assert.Fail($"[prosequor] fed-animal rule should compile: {compileError}");
            return;
        }

        Deed.Channels channels = new(
            Resistance: 0f,
            ResistanceMin: 0f,
            ResistanceMax: 0f,
            HasResistance: false,
            Voxels: 0f,
            VoxelsMin: 0f,
            VoxelsMax: 0f,
            HasVoxels: false,
            Quantity: 1,
            Ingredients: 0,
            SelectedContributorUid: "dropper");

        HashSet<string> tokens = new(StringComparer.OrdinalIgnoreCase)
        {
            DeedTokenTags.FedAnimal,
            DeedTokenTags.Friendly
        };

        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            playerUid: "",
            tokens,
            caller: CallerIdentities.Loose,
            target: "game:hare-female",
            mount: null,
            ground: null,
            lastCraft: null,
            channels,
            inputs: ["game:grain"]);

        if (pays.Count != 1
            || pays[0].Fact.ActorUid != "dropper"
            || Math.Abs(pays[0].Amount - 0.1f) > 0.001f
            || pays[0].Fact.Caller != CallerIdentities.Loose
            || pays[0].Fact.Inputs.Count != 1)
        {
            Assert.Fail("[prosequor] fed-animal should pay the dropper when caller and input match.");
        }

        IReadOnlyList<Deed.PlannedPay> wrongCaller = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            playerUid: "",
            tokens,
            caller: CallerIdentities.Trough,
            target: "game:hare-female",
            mount: null,
            ground: null,
            lastCraft: null,
            channels,
            inputs: ["game:grain"]);
        if (wrongCaller.Count != 0)
        {
            Assert.Fail("[prosequor] fed-animal caller filter should reject a trough meal.");
        }

        IReadOnlyList<Deed.PlannedPay> wrongFood = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            playerUid: "",
            tokens,
            caller: CallerIdentities.Loose,
            target: "game:hare-female",
            mount: null,
            ground: null,
            lastCraft: null,
            channels,
            inputs: ["game:cabbage"]);
        if (wrongFood.Count != 0)
        {
            Assert.Fail("[prosequor] fed-animal input filter should reject a different food.");
        }

        IReadOnlyList<Deed.PlannedPay> handFedOnLooseRule = Deed.PlanPays(
            new FixedAmountRules(rule),
            collections,
            playerUid: "",
            tokens,
            caller: CallerIdentities.HandFed,
            target: "game:hare-female",
            mount: null,
            ground: null,
            lastCraft: null,
            channels,
            inputs: ["game:grain"]);
        if (handFedOnLooseRule.Count != 0)
        {
            Assert.Fail("[prosequor] fed-animal caller:@loose should reject a hand feed.");
        }

        if (!XpRuleCompiler.TryCompile(
                new XpRuleJson
                {
                    id = "feed-any",
                    amount = new Newtonsoft.Json.Linq.JValue(0.1),
                    payee = "contributor",
                    when = new XpRuleWhenJson
                    {
                        activity = Deed.Activity,
                        tags = ["fed-animal", "friendly"]
                    }
                },
                "husbandry",
                1,
                collections,
                out XpRule anyFeedRule,
                out string anyFeedError))
        {
            Assert.Fail($"[prosequor] caller-agnostic fed-animal rule should compile: {anyFeedError}");
            return;
        }

        Deed.Channels feederChannels = channels with { SelectedContributorUid = "feeder" };
        IReadOnlyList<Deed.PlannedPay> handFed = Deed.PlanPays(
            new FixedAmountRules(anyFeedRule),
            collections,
            playerUid: "",
            tokens,
            caller: CallerIdentities.HandFed,
            target: "game:hare-female",
            mount: null,
            ground: null,
            lastCraft: null,
            feederChannels,
            inputs: ["game:grain"]);
        if (handFed.Count != 1
            || handFed[0].Fact.ActorUid != "feeder"
            || handFed[0].Fact.Caller != CallerIdentities.HandFed)
        {
            Assert.Fail("[prosequor] caller-agnostic fed-animal should pay the hand feeder.");
        }
    }

    static void VerifyOfflineMailboxFromPlan()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("kiln");
        collections.AddCode("kiln", DeedTokenTags.PitKiln);
        collections.AddCode("kiln", DeedTokenTags.BeehiveKiln);
        XpRule fired = AmountRule(
            "fired",
            "clayforming",
            4f,
            order: 1,
            collections,
            tags: ["crafted", "caller:<kiln>"]);

        FixedAmountRules rules = new(fired);
        IReadOnlyList<Deed.PlannedPay> pays = Deed.PlanPays(
            rules,
            collections,
            "offline-maker",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Crafted },
            caller: DeedTokenTags.PitKiln,
            target: "game:bowl-blue",
            mount: null,
            ground: null,
            lastCraft: null,
            metric: 0f,
            metricMin: 0f,
            metricMax: 0f,
            totalUnits: 0,
            craftCount: 1);

        FatherXpMailbox mailbox = new();
        foreach (Deed.PlannedPay pay in pays)
        {
            mailbox.Enqueue(pay.Fact.ActorUid, pay.SkillId, pay.Amount);
        }

        if (!mailbox.TryTake("offline-maker", out IReadOnlyList<FatherXpGrant> grants)
            || grants.Count != 1
            || grants[0].SkillId != "clayforming"
            || Math.Abs(grants[0].Amount - 4f) > 0.001f)
        {
            Assert.Fail("[prosequor] Deed plan → mailbox offline path failed.");
        }
    }

    static void VerifyTaglessDeedWarns()
    {
        CollectionIndex collections = new();
        int order = 0;
        List<string> warnings = new();
        _ = XpRuleCompiler.CompileAll(
            [
                new XpRuleJson
                {
                    id = "warn-deed",
                    amount = new Newtonsoft.Json.Linq.JValue(1),
                    when = new XpRuleWhenJson { activity = Deed.Activity }
                }
            ],
            "fixture",
            collections,
            ref order,
            warnings.Add);

        if (warnings.Count == 0
            || warnings.TrueForAll(w => !w.Contains("no when.tags", StringComparison.Ordinal)))
        {
            Assert.Fail("[prosequor] Tagless deed amount rule should warn.");
        }
    }

    static void VerifyTailoringClothLeatherAndHidePays()
    {
        CollectionIndex collections = new();
        collections.EnsureKey("cloth");
        collections.EnsureKey("leather");
        collections.EnsureKey("hide");
        collections.AddCode("cloth", "game:linen-normal-down");
        collections.AddCode("cloth", "game:cloth-plain");
        collections.AddCode("leather", "game:leather-normal-plain");
        collections.AddCode("leather", "game:leather-sturdy-plain");
        collections.AddCode("hide", "game:hide-soaked-large");
        collections.AddCode("hide", "game:hide-scraped-large");
        collections.AddCode("hide", "game:hide-prepared-large");

        collections.AddCode("barrel", "game:barrel");
        collections.AddCode("knife", "game:knife-generic-flint");

        bool compiled = TryCompileTailoringCraft(
                "prosequor:craft-cloth-tailoring",
                0.3f,
                CallerIdentities.Grid,
                "cloth",
                1,
                collections,
                out XpRule cloth,
                out string clothError)
            & TryCompileTailoringCraft(
                "prosequor:craft-cloth-barrel-tailoring",
                0.3f,
                "game:barrel",
                "cloth",
                2,
                collections,
                out XpRule dyedCloth,
                out string dyedError)
            & TryCompileTailoringCraft(
                "prosequor:craft-leather-tailoring",
                0.5f,
                "game:barrel",
                "leather",
                3,
                collections,
                out XpRule leather,
                out string leatherError)
            & TryCompileTailoringCraft(
                "prosequor:craft-hide-tailoring",
                0.2f,
                CallerIdentities.Grid,
                "hide",
                4,
                collections,
                out XpRule hide,
                out string hideError)
            & TryCompileTailoringCraft(
                "prosequor:craft-hide-knife-tailoring",
                0.2f,
                "game:knife-generic-flint",
                "hide",
                5,
                collections,
                out XpRule hideKnife,
                out string knifeError)
            & TryCompileTailoringCraft(
                "prosequor:craft-hide-barrel-tailoring",
                0.2f,
                "game:barrel",
                "hide",
                6,
                collections,
                out XpRule hideBarrel,
                out string barrelHideError);
        if (!compiled)
        {
            Assert.Fail(
                "[prosequor] tailoring craft compile failed: "
                + $"{clothError} {dyedError} {leatherError} {hideError} {knifeError} {barrelHideError}");
            return;
        }

        FixedAmountRules rules = new(cloth, dyedCloth, leather, hide, hideKnife, hideBarrel);
        IReadOnlyList<Deed.PlannedPay> linen = PayCraft(
            rules, collections, CallerIdentities.Grid, "game:linen-normal-down", 1);
        IReadOnlyList<Deed.PlannedPay> clothPlain = PayCraft(
            rules, collections, CallerIdentities.Grid, "game:cloth-plain", 2);
        IReadOnlyList<Deed.PlannedPay> dyed = PayCraft(
            rules, collections, "game:barrel", "game:cloth-plain", 2);
        IReadOnlyList<Deed.PlannedPay> gridLeather = PayCraft(
            rules, collections, CallerIdentities.Grid, "game:leather-normal-plain", 3);
        IReadOnlyList<Deed.PlannedPay> tanned = PayCraft(
            rules, collections, "game:barrel", "game:leather-normal-plain", 3);
        IReadOnlyList<Deed.PlannedPay> soaked = PayCraft(
            rules, collections, CallerIdentities.Grid, "game:hide-soaked-large", 1);
        IReadOnlyList<Deed.PlannedPay> scraped = PayCraft(
            rules, collections, "game:knife-generic-flint", "game:hide-scraped-large", 1);
        IReadOnlyList<Deed.PlannedPay> prepared = PayCraft(
            rules, collections, "game:barrel", "game:hide-prepared-large", 1);
        IReadOnlyList<Deed.PlannedPay> raw = PayCraft(
            rules, collections, CallerIdentities.Grid, "game:hide-raw-large", 1);

        if (linen.Count != 1 || Math.Abs(linen[0].Amount - 0.3f) > 0.001f
            || clothPlain.Count != 1 || Math.Abs(clothPlain[0].Amount - 0.6f) > 0.001f
            || dyed.Count != 1 || Math.Abs(dyed[0].Amount - 0.6f) > 0.001f
            || gridLeather.Count != 0
            || tanned.Count != 1 || Math.Abs(tanned[0].Amount - 1.5f) > 0.001f
            || soaked.Count != 1 || Math.Abs(soaked[0].Amount - 0.2f) > 0.001f
            || scraped.Count != 1 || Math.Abs(scraped[0].Amount - 0.2f) > 0.001f
            || prepared.Count != 1 || Math.Abs(prepared[0].Amount - 0.2f) > 0.001f
            || raw.Count != 0)
        {
            Assert.Fail("[prosequor] tailoring cloth/leather/hide craft XP match failed.");
        }
    }

    static bool TryCompileTailoringCraft(
        string id,
        float amount,
        string caller,
        string collection,
        int order,
        CollectionIndex collections,
        out XpRule rule,
        out string error) =>
        XpRuleCompiler.TryCompile(
            new XpRuleJson
            {
                id = id,
                amount = new Newtonsoft.Json.Linq.JValue(amount),
                pay = new Newtonsoft.Json.Linq.JValue("quantity"),
                when = new XpRuleWhenJson
                {
                    activity = "prosequor:deed",
                    tags = ["crafted", caller.StartsWith('@') ? "caller:" + caller : "caller:<" + CallerCollection(caller) + ">", $"target:<{collection}>"]
                }
            },
            "tailoring",
            order,
            collections,
            out rule,
            out error);

    static string CallerCollection(string caller) => caller switch
    {
        "game:barrel" => "barrel",
        "game:knife-generic-flint" => "knife",
        _ => caller
    };

    static IReadOnlyList<Deed.PlannedPay> PayCraft(
        FixedAmountRules rules,
        CollectionIndex collections,
        string caller,
        string target,
        int quantity) =>
        Deed.PlanPays(
            rules,
            collections,
            "p",
            new HashSet<string>(StringComparer.OrdinalIgnoreCase) { DeedTokenTags.Crafted },
            caller: caller,
            target: target,
            mount: null,
            ground: null,
            lastCraft: null,
            new Deed.Channels(
                0, 0, 0, false, 0, 0, 0, false,
                Quantity: quantity,
                Ingredients: 0,
                QuantityUnits: [new Deed.QuantityUnit(target, quantity)]));

    static XpRule AmountRule(
        string id,
        string skill,
        float amount,
        int order,
        CollectionIndex collections,
        string[] tags)
    {
        List<TagCriterion> criteria = new();
        foreach (string raw in tags)
        {
            if (!TagCriterionParser.TryParse(raw, collections, out TagCriterion? criterion, out string error)
                || criterion == null)
            {
                Assert.Fail($"[prosequor] Deed fixture tag parse failed: {raw} ({error})");
            }

            criteria.Add(criterion);
        }

        return new XpRule
        {
            Id = id,
            Activity = Deed.Activity,
            SkillId = skill,
            Amount = amount,
            Rate = 0f,
            Pay = XpPayChannel.Flat,
            Payee = XpPayee.User,
            Criteria = criteria,
            Priority = 0,
            SourceOrder = order,
            MatchScore = XpRuleMatcher.Score(criteria, 0, order)
        };
    }

    sealed class FixedAmountRules : IXpRuleRegistry
    {
        readonly List<XpRule> rules;

        public FixedAmountRules(params XpRule[] rules) => this.rules = [.. rules];

        public IReadOnlyList<XpRule> All => rules;

        public IReadOnlyList<XpRule> ByActivity(string activity) =>
            string.Equals(activity, Deed.Activity, StringComparison.OrdinalIgnoreCase)
                ? rules
                : Array.Empty<XpRule>();

        public IReadOnlyList<XpRule> ByActivityRate(string activity) => Array.Empty<XpRule>();

        public IReadOnlyList<XpRule> ByActivityAmount(string activity) =>
            string.Equals(activity, Deed.Activity, StringComparison.OrdinalIgnoreCase)
                ? rules
                : Array.Empty<XpRule>();
    }
}
