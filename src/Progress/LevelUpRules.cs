using Prosequor.Data;

namespace Prosequor.Progress;

/// <summary>
/// Pure helpers: match and apply compiled level-up rules across a player level range.
/// </summary>
public static class LevelUpRules
{
    /// <summary>
    /// For each level in (beforeLevel, afterLevel], run every matching rule in priority then
    /// source-order. Returns attribute ids that received a point (one entry per successful grant).
    /// Skill points, the specialization maximum, and attribute soft-resets come from the
    /// progression table, not these rules. Named <c>earn-attribute</c> grants remain here.
    /// </summary>
    public static IReadOnlyList<string> Apply(
        PlayerProgressState state,
        IReadOnlyList<LevelUpRuleDef> rules,
        int beforeLevel,
        int afterLevel,
        Random random,
        IReadOnlyList<string>? catalog = null,
        IReadOnlyDictionary<string, int>? attributeBaselines = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(random);

        if (afterLevel <= beforeLevel || rules.Count == 0)
        {
            return Array.Empty<string>();
        }

        List<LevelUpRuleDef> ordered = rules
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.SourceOrder)
            .ToList();

        List<string> winners = new();
        for (int level = beforeLevel + 1; level <= afterLevel; level++)
        {
            foreach (LevelUpRuleDef rule in ordered)
            {
                if (!rule.Matches(level))
                {
                    continue;
                }

                ApplyOne(state, rule, winners, catalog, attributeBaselines);
            }
        }

        return winners;
    }

    static void ApplyOne(
        PlayerProgressState state,
        LevelUpRuleDef rule,
        List<string> winners,
        IReadOnlyList<string>? catalog,
        IReadOnlyDictionary<string, int>? attributeBaselines)
    {
        if (rule.Action == LevelUpActionKind.EarnAttribute)
        {
            ApplyAttribute(state, rule, winners, catalog, attributeBaselines);
        }
    }

    static void ApplyAttribute(
        PlayerProgressState state,
        LevelUpRuleDef rule,
        List<string> winners,
        IReadOnlyList<string>? catalog,
        IReadOnlyDictionary<string, int>? attributeBaselines)
    {
        IReadOnlyList<string> ids = catalog ?? AttributeIds.All;
        if (state.Schema < PlayerProgressState.AttributeDeltaSchema)
        {
            state.Schema = PlayerProgressState.AttributeDeltaSchema;
        }

        PlayerProgressState.EnsureAttributeEntries(state, ids);

        string attrId = rule.AttributeKey!;
        string? canonical = AttributeIds.Canonicalize(attrId, ids);
        if (canonical == null)
        {
            return;
        }

        int baseline = attributeBaselines != null
            && attributeBaselines.TryGetValue(canonical, out int b)
            ? b
            : AttributeGrowth.DefaultScore;
        int delta = state.Attributes.TryGetValue(canonical, out int d) ? d : 0;
        int current = AttributeScoreMath.Effective(baseline, delta);
        int next = Math.Min(AttributeGrowth.MaxScore, current + rule.Value);
        if (next == current)
        {
            return;
        }

        state.Attributes[canonical] = AttributeScoreMath.DeltaFromEffective(baseline, next);
        for (int i = current; i < next; i++)
        {
            winners.Add(canonical);
        }
    }
}
