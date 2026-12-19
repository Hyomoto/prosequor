using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Datastructures;
using Vintagestory.GameContent;

namespace Prosequor.Ability;

/// <summary>
/// Shared transpiler and helper patches that route behavioral animal-generation reads
/// through <see cref="AnimalGeneration.Effective"/>.
/// </summary>
public static class AnimalGenerationPatches
{
    static readonly FieldInfo WatchedAttributesField =
        AccessTools.Field(typeof(Entity), nameof(Entity.WatchedAttributes))
        ?? throw new InvalidOperationException("[prosequor] Entity.WatchedAttributes field missing.");

    static readonly MethodInfo? WatchedAttributesGetter =
        AccessTools.PropertyGetter(typeof(Entity), nameof(Entity.WatchedAttributes));

    static readonly MethodInfo EffectiveMethod =
        AccessTools.Method(typeof(AnimalGeneration), nameof(AnimalGeneration.Effective))
        ?? throw new InvalidOperationException("[prosequor] AnimalGeneration.Effective missing.");

    static readonly FieldInfo MeleeAttackRFullyTamedField =
        AccessTools.Field(typeof(AiTaskMeleeAttackR), "fullyTamed")
        ?? throw new InvalidOperationException("[prosequor] AiTaskMeleeAttackR.fullyTamed missing.");

    static readonly MethodInfo AiTaskBaseRGetOwnGenerationMethod =
        AccessTools.Method(typeof(AiTaskBaseR), "GetOwnGeneration")
        ?? throw new InvalidOperationException("[prosequor] AiTaskBaseR.GetOwnGeneration missing.");

    static readonly MethodInfo MeleeAttackRConfigGetter =
        AccessTools.PropertyGetter(typeof(AiTaskMeleeAttackR), "Config")
        ?? throw new InvalidOperationException("[prosequor] AiTaskMeleeAttackR.Config getter missing.");

    static readonly FieldInfo TargetableConfigTamingGenerationsField =
        AccessTools.Field(typeof(AiTaskBaseTargetableConfig), nameof(AiTaskBaseTargetableConfig.TamingGenerations))
        ?? throw new InvalidOperationException("[prosequor] AiTaskBaseTargetableConfig.TamingGenerations missing.");

    static readonly MethodInfo IsAtLeastMethod =
        AccessTools.Method(typeof(AnimalGenerationPatches), nameof(IsAtLeast))
        ?? throw new InvalidOperationException("[prosequor] AnimalGenerationPatches.IsAtLeast missing.");

    /// <summary>
    /// Rewrites <c>entity.WatchedAttributes.GetInt("generation", 0)</c> to
    /// <c>AnimalGeneration.Effective(entity)</c>, leaving the entity reference on the stack.
    /// </summary>
    public static IEnumerable<CodeInstruction> TranspileWatchedGenerationGetInt(
        IEnumerable<CodeInstruction> instructions,
        string label,
        int wantHits)
    {
        List<CodeInstruction> original = [.. instructions];
        List<CodeInstruction> patched = new(original.Count);
        int hits = 0;

        for (int i = 0; i < original.Count; i++)
        {
            CodeInstruction code = original[i];

            if (i + 3 < original.Count
                && IsWatchedAttributesLoad(code)
                && IsGenerationStringLoad(original[i + 1])
                && original[i + 2].opcode == OpCodes.Ldc_I4_0
                && IsGetIntStringIntCall(original[i + 3]))
            {
                hits++;
                patched.Add(
                    new CodeInstruction(OpCodes.Call, EffectiveMethod)
                        .WithLabels(code.labels)
                        .WithBlocks(code.blocks));
                i += 3;
                continue;
            }

            patched.Add(code);
        }

        if (hits == wantHits)
        {
            return patched;
        }

        throw new InvalidOperationException(
            $"[prosequor] AnimalGeneration transpiler failed ({label}). hits={hits} (want {wantHits}).");
    }

    /// <summary>
    /// Rewrites <c>this.fullyTamed</c> in <see cref="AiTaskMeleeAttackR"/> into a live
    /// <c>GetOwnGeneration() &gt;= Config.TamingGenerations</c> check.
    /// </summary>
    public static IEnumerable<CodeInstruction> TranspileMeleeAttackRFullyTamed(
        IEnumerable<CodeInstruction> instructions)
    {
        List<CodeInstruction> original = [.. instructions];
        List<CodeInstruction> patched = new(original.Count + 6);
        int hits = 0;

        for (int i = 0; i < original.Count; i++)
        {
            CodeInstruction code = original[i];

            if (i + 1 < original.Count
                && code.opcode == OpCodes.Ldarg_0
                && original[i + 1].opcode == OpCodes.Ldfld
                && Equals(original[i + 1].operand, MeleeAttackRFullyTamedField))
            {
                hits++;
                patched.Add(new CodeInstruction(OpCodes.Ldarg_0).WithLabels(code.labels).WithBlocks(code.blocks));
                patched.Add(new CodeInstruction(OpCodes.Callvirt, AiTaskBaseRGetOwnGenerationMethod));
                patched.Add(new CodeInstruction(OpCodes.Ldarg_0));
                patched.Add(new CodeInstruction(OpCodes.Call, MeleeAttackRConfigGetter));
                patched.Add(new CodeInstruction(OpCodes.Ldfld, TargetableConfigTamingGenerationsField));
                patched.Add(new CodeInstruction(OpCodes.Call, IsAtLeastMethod));
                i++;
                continue;
            }

            patched.Add(code);
        }

        if (hits == 1)
        {
            return patched;
        }

        throw new InvalidOperationException(
            $"[prosequor] AiTaskMeleeAttackR.fullyTamed transpiler failed. hits={hits} (want 1).");
    }

    public static bool IsAtLeast(int ownGeneration, float tamingGenerations) =>
        ownGeneration >= tamingGenerations;

    static bool IsWatchedAttributesLoad(CodeInstruction code) =>
        (code.opcode == OpCodes.Ldfld && Equals(code.operand, WatchedAttributesField))
        || (WatchedAttributesGetter != null
            && (code.opcode == OpCodes.Callvirt || code.opcode == OpCodes.Call)
            && Equals(code.operand, WatchedAttributesGetter));

    static bool IsGenerationStringLoad(CodeInstruction code) =>
        code.opcode == OpCodes.Ldstr
        && code.operand is string s
        && s == AnimalGeneration.AttrKey;

    static bool IsGetIntStringIntCall(CodeInstruction code)
    {
        if (code.opcode != OpCodes.Callvirt && code.opcode != OpCodes.Call)
        {
            return false;
        }

        if (code.operand is not MethodInfo method || method.Name != nameof(ITreeAttribute.GetInt))
        {
            return false;
        }

        ParameterInfo[] parameters = method.GetParameters();
        return parameters.Length == 2
            && parameters[0].ParameterType == typeof(string)
            && parameters[1].ParameterType == typeof(int);
    }
}

[HarmonyPatch(typeof(AiTaskBaseTargetable), nameof(AiTaskBaseTargetable.GetOwnGeneration))]
public static class AnimalGenerationTargetableGetOwnPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "AiTaskBaseTargetable.GetOwnGeneration",
            wantHits: 1);
}

[HarmonyPatch(typeof(AiTaskBaseR), "GetOwnGeneration")]
public static class AnimalGenerationBaseRGetOwnPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "AiTaskBaseR.GetOwnGeneration",
            wantHits: 1);
}

[HarmonyPatch(typeof(AiTaskBase), "PreconditionsSatisfied")]
public static class AnimalGenerationAiTaskBasePreconditionsPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "AiTaskBase.PreconditionsSatisfied",
            wantHits: 2);
}

[HarmonyPatch(typeof(AiTaskBaseR), "PreconditionsSatisficed")]
public static class AnimalGenerationAiTaskBaseRPreconditionsPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "AiTaskBaseR.PreconditionsSatisficed",
            wantHits: 2);
}

[HarmonyPatch(typeof(AiTaskFollowLeadHolder), nameof(AiTaskFollowLeadHolder.ShouldExecute))]
public static class AnimalGenerationFollowLeadHolderPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "AiTaskFollowLeadHolder.ShouldExecute",
            wantHits: 1);
}

[HarmonyPatch(typeof(EntityBehaviorRopeTieable), nameof(EntityBehaviorRopeTieable.CanAttach))]
public static class AnimalGenerationRopeTieablePatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "EntityBehaviorRopeTieable.CanAttach",
            wantHits: 1);
}

[HarmonyPatch(typeof(EntityRideableSeat), nameof(EntityRideableSeat.CanMount))]
public static class AnimalGenerationRideableSeatPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "EntityRideableSeat.CanMount",
            wantHits: 1);
}

[HarmonyPatch(typeof(ItemCleaver), "Bhaa_OnBeginHitEntity")]
public static class AnimalGenerationItemCleaverPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "ItemCleaver.Bhaa_OnBeginHitEntity",
            wantHits: 1);
}

[HarmonyPatch(typeof(EntityBehaviorMilkable), nameof(EntityBehaviorMilkable.TryBeginMilking))]
public static class AnimalGenerationMilkableTryBeginPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "EntityBehaviorMilkable.TryBeginMilking",
            wantHits: 1);
}

[HarmonyPatch(typeof(EntityBehaviorMilkable), nameof(EntityBehaviorMilkable.GetInfoText))]
public static class AnimalGenerationMilkableInfoTextPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "EntityBehaviorMilkable.GetInfoText",
            wantHits: 1);
}

[HarmonyPatch(typeof(EntityBehaviorEmotionStates), "tryActivateState")]
public static class AnimalGenerationEmotionStatesPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileWatchedGenerationGetInt(
            instructions,
            "EntityBehaviorEmotionStates.tryActivateState",
            wantHits: 1);
}

[HarmonyPatch(typeof(BlockBehaviorCreatureContainer), "IsCatchableAtThisGeneration")]
public static class AnimalGenerationCreatureContainerPatch
{
    [HarmonyPrefix]
    public static bool Prefix(Entity entity, ref bool __result)
    {
        if (entity == null)
        {
            __result = false;
            return false;
        }

        JsonObject? attributes = entity.Properties?.Attributes;
        int minGeneration = attributes?["trapPickupGeneration"].AsInt(5) ?? 5;
        __result = AnimalGeneration.Effective(entity) >= minGeneration;
        return false;
    }
}

[HarmonyPatch(typeof(AiTaskMeleeAttackR), "IsTargetableEntity")]
public static class AnimalGenerationMeleeAttackRFullyTamedPatch
{
    [HarmonyTranspiler]
    public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions) =>
        AnimalGenerationPatches.TranspileMeleeAttackRFullyTamed(instructions);
}
