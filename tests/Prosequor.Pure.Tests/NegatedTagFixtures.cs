using Newtonsoft.Json.Linq;
using Prosequor.Ability;
using Prosequor.Ability.Hooks;
using Prosequor.Data;
using Xunit;

namespace Prosequor.Pure.Tests;

/// <summary>Parse, match, bind, and fingerprint negated role tags and collections.</summary>
public static class NegatedTagFixtures
{
    public static void VerifyAll()
    {
        VerifyParse();
        VerifyMatch();
        VerifyBind();
        VerifyFingerprint();
        VerifyBareTokenStillAbsent();
    }

    static void VerifyParse()
    {
        CollectionIndex collections = Keys("frame-blocks", "crop");

        AssertParse(collections, "!input:<frame-blocks>", criterion =>
            criterion is NegatedCriterion negated
            && negated.Inner is RoleCollectionCriterion role
            && role.Role == FactRole.Input
            && role.CollectionIds.Count == 1
            && role.CollectionIds[0] == "frame-blocks");

        AssertParse(collections, "!target:game:foo", criterion =>
            criterion is NegatedCriterion negated
            && negated.Inner is RoleIdentityCriterion role
            && role.Role == FactRole.Target
            && role.Identity == "game:foo");

        AssertParse(collections, "!<crop>", criterion =>
            criterion is NegatedCriterion negated
            && negated.Inner is RoleCollectionCriterion role
            && role.Role == FactRole.Target
            && role.CollectionIds[0] == "crop");

        if (TagCriterionParser.TryParse("!input:<missing>", collections, out _, out _))
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (unknown collection should reject).");
        }
    }

    static void VerifyMatch()
    {
        CollectionIndex collections = Keys("frame-blocks");
        collections.AddCode("frame-blocks", "game:planks-oak-ud");
        if (!TagCriterionParser.TryParse("!input:<frame-blocks>", collections, out TagCriterion? criterion, out string error)
            || criterion == null)
        {
            Assert.Fail($"[prosequor] Negated tag fixture failed (match parse). {error}");
            return;
        }

        AbilityAction none = Fact();
        AbilityAction planks = Fact("game:flaxfibers");
        AbilityAction frame = Fact("game:planks-oak-ud");
        if (!criterion.Matches(none, collections)
            || !criterion.Matches(planks, collections)
            || criterion.Matches(frame, collections)
            || criterion.Matches(null, collections))
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (match).");
        }

        if (criterion.SpecificityScore != 100)
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (specificity).");
        }
    }

    static void VerifyBind()
    {
        CollectionIndex collections = Keys("frame-blocks");
        collections.AddCode("frame-blocks", "game:planks-oak-ud");
        if (!TagCriterionParser.TryParse("!input:<frame-blocks>", collections, out TagCriterion? criterion, out _)
            || criterion is not NegatedCriterion negated
            || negated.Inner is not RoleCollectionCriterion role)
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (bind parse).");
            return;
        }

        SkillRegistry skills = Compile("!input:<frame-blocks>", collections);
        TagCriterion.BindAll(skills, new AttributeStatRegistry(), collections);
        AbilityRule rule = skills.All.First().Rules[0];
        if (rule.When.Criteria[0] is not NegatedCriterion bound
            || bound.Inner is not RoleCollectionCriterion boundRole
            || boundRole.Members == null
            || !boundRole.Members.Contains("game:planks-oak-ud"))
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (bind members).");
        }

        AbilityAction frame = Fact("game:planks-oak-ud");
        if (rule.When.Criteria[0] is not NegatedCriterion boundCheck
            || boundCheck.Matches(frame, collections: null))
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (bound match without index).");
        }

        _ = role;
    }

    static void VerifyFingerprint()
    {
        CollectionIndex collections = Keys("frame-blocks", "masonry-blocks");
        SkillRegistry frame = Compile("!input:<frame-blocks>", collections);
        SkillRegistry masonry = Compile("!input:<masonry-blocks>", collections);
        SkillRegistry plain = Compile("input:<frame-blocks>", collections);

        string frameHash = ContentFingerprint.Compute(frame).Hash;
        string masonryHash = ContentFingerprint.Compute(masonry).Hash;
        string plainHash = ContentFingerprint.Compute(plain).Hash;
        if (frameHash == masonryHash || frameHash == plainHash)
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (fingerprint).");
        }

        string canonical = ContentFingerprint.BuildCanonical(frame, null, null, null, null, null);
        if (!canonical.Contains("!role:input<frame-blocks>", StringComparison.Ordinal))
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (canonical when).");
        }
    }

    static void VerifyBareTokenStillAbsent()
    {
        CollectionIndex collections = Keys("crop");
        if (!TagCriterionParser.TryParse("!is-wild", collections, out TagCriterion? criterion, out _)
            || criterion is not AbsentTokenCriterion)
        {
            Assert.Fail("[prosequor] Negated tag fixture failed (bare !token).");
        }
    }

    static void AssertParse(CollectionIndex collections, string raw, Func<TagCriterion, bool> ok)
    {
        if (!TagCriterionParser.TryParse(raw, collections, out TagCriterion? criterion, out string error)
            || criterion == null
            || !ok(criterion))
        {
            Assert.Fail($"[prosequor] Negated tag fixture failed (parse {raw}). {error}");
        }
    }

    static AbilityAction Fact(params string[] inputs) => new()
    {
        Verb = "prosequor:mutate-output",
        ActorUid = "fixture",
        Inputs = inputs
    };

    static CollectionIndex Keys(params string[] keys)
    {
        CollectionIndex collections = new();
        foreach (string key in keys)
        {
            collections.EnsureKey(key);
        }

        return collections;
    }

    static SkillRegistry Compile(string tag, CollectionIndex collections)
    {
        HookRegistry hooks = new();
        AbilityActionRegistry actions = new(hooks);
        AbilityBootstrap.RegisterBuiltIns(hooks, actions);
        int sourceOrder = 0;
        List<string> errors = new();
        List<AbilityRule>? rules = AbilityRuleCompiler.CompileEffects(
            "construction",
            nodeId: null,
            tier: null,
            [
                new AbilityEffectJson
                {
                    hook = "prosequor:crafting-interaction",
                    verb = "prosequor:mutate-output",
                    phase = "quantity",
                    action = "prosequor:number",
                    when = new AbilityWhenJson { tags = [tag] },
                    @params = new JObject { ["op"] = "scale", ["base"] = 0.1 }
                }
            ],
            hooks,
            actions,
            collections,
            errors,
            ref sourceOrder);
        Assert.True(rules != null && errors.Count == 0, string.Join("; ", errors));

        SkillRegistry registry = new();
        registry.Register(new SkillDef
        {
            Id = "construction",
            Rules = rules!
        });
        return registry;
    }
}
