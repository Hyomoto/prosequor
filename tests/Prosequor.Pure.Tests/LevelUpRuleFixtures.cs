using Prosequor.Data;
using Xunit;

namespace Prosequor.Progress;

/// <summary>Compiled level-up rule matching and named attribute grants.</summary>
public static class LevelUpRuleFixtures
{
    public static void VerifyAll()
    {
        VerifyRetiredGrantsDoNotPay();
        VerifyRetiredBucketsDoNotPay();
        VerifyNamedAttributeGrant();
        VerifyContributionDisableReplaceAdd();
        VerifyInvalidRowsRejected();
    }

    static PlayerProgressState FreshState()
    {
        PlayerProgressState state = new();
        PlayerProgressState.EnsureAttributeEntries(state);
        return state;
    }

    static void VerifyRetiredGrantsDoNotPay()
    {
        Dictionary<string, LevelUpRuleJson> drafts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["prosequor:earn-skill-point"] = new LevelUpRuleJson
            {
                id = "prosequor:earn-skill-point",
                every = 1,
                action = "prosequor:earn-skill-point"
            },
            ["prosequor:earn-specialization-point"] = new LevelUpRuleJson
            {
                id = "prosequor:earn-specialization-point",
                every = 10,
                action = "prosequor:earn-specialization-point"
            }
        };
        List<string> warnings = new();
        IReadOnlyList<LevelUpRuleDef> rules = LevelUpRegistry.CompileDrafts(
            drafts,
            _ => { },
            warnings.Add);
        PlayerProgressState state = FreshState();
        LevelUpRules.Apply(state, rules, beforeLevel: 1, afterLevel: 50, new Random(1));
        if (rules.Count != 0 || warnings.Count != 2 || state.UnlockPoints != 0)
        {
            Assert.Fail(
                $"[prosequor] Level-up fixture failed (retired grants; rules={rules.Count} warnings={warnings.Count} points={state.UnlockPoints}).");
        }
    }

    static void VerifyRetiredBucketsDoNotPay()
    {
        LevelUpRuleJson row = new()
        {
            id = "test:buckets",
            levels = [10],
            action = "prosequor:earn-attribute",
            @params = new Newtonsoft.Json.Linq.JObject
            {
                ["key"] = "buckets",
                ["value"] = 1
            }
        };
        List<string> warnings = new();
        IReadOnlyList<LevelUpRuleDef> rules = LevelUpRegistry.CompileDrafts(
            new Dictionary<string, LevelUpRuleJson>(StringComparer.OrdinalIgnoreCase) { [row.id!] = row },
            _ => { },
            warnings.Add);
        PlayerProgressState state = FreshState();
        state.AttributeBuckets[AttributeIds.Perception] = 12f;
        IReadOnlyList<string> winners = LevelUpRules.Apply(
            state,
            rules,
            beforeLevel: 9,
            afterLevel: 10,
            new Random(1));
        if (rules.Count != 0
            || warnings.Count != 1
            || winners.Count != 0
            || state.AttributeBuckets[AttributeIds.Perception] != 12f)
        {
            Assert.Fail(
                $"[prosequor] Level-up fixture failed (retired buckets; rules={rules.Count} warnings={warnings.Count} winners={winners.Count}).");
        }
    }

    static void VerifyNamedAttributeGrant()
    {
        LevelUpRuleJson row = new()
        {
            id = "test:str",
            levels = [5],
            action = "prosequor:earn-attribute",
            @params = new Newtonsoft.Json.Linq.JObject
            {
                ["key"] = "strength",
                ["value"] = 2
            }
        };
        Dictionary<string, LevelUpRuleJson> drafts = new(StringComparer.OrdinalIgnoreCase)
        {
            [row.id!] = row
        };
        IReadOnlyList<LevelUpRuleDef> rules = LevelUpRegistry.CompileDrafts(drafts, _ => { });
        PlayerProgressState state = FreshState();
        LevelUpRules.Apply(state, rules, beforeLevel: 4, afterLevel: 5, new Random(1));
        if (state.Attributes[AttributeIds.Strength] != 2
            || state.AttributeBuckets[AttributeIds.Strength] != 0f)
        {
            Assert.Fail("[prosequor] Level-up fixture failed (named attribute grant).");
        }
    }

    static void VerifyContributionDisableReplaceAdd()
    {
        Dictionary<string, LevelUpRuleJson> drafts = new(StringComparer.OrdinalIgnoreCase)
        {
            ["prosequor:earn-skill-point"] = new LevelUpRuleJson
            {
                id = "prosequor:earn-skill-point",
                every = 1,
                action = "prosequor:earn-skill-point"
            },
            ["prosequor:earn-specialization-point"] = new LevelUpRuleJson
            {
                id = "prosequor:earn-specialization-point",
                every = 10,
                action = "prosequor:earn-specialization-point"
            }
        };

        drafts.Remove("prosequor:earn-specialization-point");
        drafts["prosequor:earn-skill-point"] = new LevelUpRuleJson
        {
            id = "prosequor:earn-skill-point",
            every = 2,
            action = "prosequor:earn-skill-point",
            @params = new Newtonsoft.Json.Linq.JObject { ["value"] = 2 }
        };
        drafts["mymod:strength-at-5"] = new LevelUpRuleJson
        {
            id = "mymod:strength-at-5",
            levels = [5],
            action = "prosequor:earn-attribute",
            @params = new Newtonsoft.Json.Linq.JObject
            {
                ["key"] = "strength",
                ["value"] = 1
            }
        };

        List<string> warnings = new();
        IReadOnlyList<LevelUpRuleDef> rules = LevelUpRegistry.CompileDrafts(drafts, _ => { }, warnings.Add);
        if (rules.Count != 1 || warnings.Count != 1)
        {
            Assert.Fail(
                $"[prosequor] Level-up fixture failed (retired skill-point rule; rules={rules.Count} warnings={warnings.Count}).");
        }

        PlayerProgressState state = FreshState();
        LevelUpRules.Apply(state, rules, beforeLevel: 1, afterLevel: 5, new Random(1));
        if (state.UnlockPoints != 0
            || state.Attributes[AttributeIds.Strength] != 1)
        {
            Assert.Fail(string.Format(
                "[prosequor] Level-up fixture failed (contrib replace/add; points={0} strength={1}).",
                state.UnlockPoints,
                state.Attributes[AttributeIds.Strength]));
        }
    }

    static void VerifyInvalidRowsRejected()
    {
        List<string> errors = new();
        int order = 0;
        LevelUpRuleDef? both = LevelUpRuleCompiler.Compile(
            new LevelUpRuleJson
            {
                id = "bad:both",
                every = 1,
                levels = [10],
                action = "prosequor:earn-skill-point"
            },
            ref order,
            errors);
        if (both != null || errors.Count == 0)
        {
            Assert.Fail("[prosequor] Level-up fixture failed (every+levels should reject).");
        }

        errors.Clear();
        order = 0;
        LevelUpRuleDef? noKey = LevelUpRuleCompiler.Compile(
            new LevelUpRuleJson
            {
                id = "bad:attr",
                levels = [10],
                action = "prosequor:earn-attribute"
            },
            ref order,
            errors);
        if (noKey != null || errors.Count == 0)
        {
            Assert.Fail("[prosequor] Level-up fixture failed (earn-attribute without key should reject).");
        }

        errors.Clear();
        order = 0;
        LevelUpRuleDef? badAttr = LevelUpRuleCompiler.Compile(
            new LevelUpRuleJson
            {
                id = "bad:attr2",
                levels = [10],
                action = "prosequor:earn-attribute",
                @params = new Newtonsoft.Json.Linq.JObject { ["key"] = "luck" }
            },
            ref order,
            errors);
        if (badAttr != null || errors.Count == 0)
        {
            Assert.Fail("[prosequor] Level-up fixture failed (unknown attribute key should reject).");
        }

        errors.Clear();
        order = 0;
        LevelUpRuleDef? buckets = LevelUpRuleCompiler.Compile(
            new LevelUpRuleJson
            {
                id = "bad:buckets",
                levels = [10],
                action = "prosequor:earn-attribute",
                @params = new Newtonsoft.Json.Linq.JObject { ["key"] = "buckets" }
            },
            ref order,
            errors);
        if (buckets != null || errors.Count == 0)
        {
            Assert.Fail("[prosequor] Level-up fixture failed (buckets key should reject).");
        }
    }
}
