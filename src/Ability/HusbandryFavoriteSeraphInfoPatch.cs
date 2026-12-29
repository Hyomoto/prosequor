using HarmonyLib;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.Config;

namespace Prosequor.Ability;

/// <summary>
/// Appends friendliness and Favorite Seraph on the entity info card. Friendliness
/// uses the same muted italic chrome as Planted By / Created By, and sits above
/// Favorite Seraph when both are present.
/// </summary>
[HarmonyPatch(typeof(Entity), nameof(Entity.GetInfoText))]
public static class HusbandryFavoriteSeraphInfoPatch
{
    public const string FriendlinessLang = "prosequor:friendliness-info";
    public const string FriendlinessFriendlyLang = "prosequor:friendliness-info-friendly";

    [HarmonyPostfix]
    public static void Postfix(Entity __instance, ref string __result)
    {
        AppendFriendliness(__instance, ref __result);

        if (!HusbandryFriendliness.TryGetFavoriteSeraph(__instance, out string? uid))
        {
            return;
        }

        OwnerCredit.Append(ref __result, __instance.World, uid, OwnerCredit.FavoriteSeraphLang);
    }

    static void AppendFriendliness(Entity entity, ref string info)
    {
        if (entity?.Alive != true)
        {
            return;
        }

        int score = HusbandryFriendliness.Get(entity);
        if (score <= 0)
        {
            return;
        }

        string line;
        try
        {
            line = HusbandryFriendliness.IsFriendly(entity)
                ? Lang.Get(FriendlinessFriendlyLang, score)
                : Lang.Get(
                    FriendlinessLang,
                    score,
                    HusbandryFriendliness.FriendlyThreshold + 1);
        }
        catch
        {
            line = HusbandryFriendliness.IsFriendly(entity)
                ? "Friendliness: " + score + " (Friendly)"
                : "Friendliness: " + score + "/" + (HusbandryFriendliness.FriendlyThreshold + 1);
        }

        string styled = OwnerCredit.Style(line);
        if (!string.IsNullOrEmpty(info) && info.IndexOf(styled, StringComparison.Ordinal) >= 0)
        {
            return;
        }

        info = string.IsNullOrEmpty(info) ? styled : info + "\n" + styled;
    }
}
