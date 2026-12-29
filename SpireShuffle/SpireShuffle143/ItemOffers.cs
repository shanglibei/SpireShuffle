using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;
using RuntimeBridge;

namespace SpireShuffle;

// The original objects flow into the selection screen, purchase or pickup.
// A prebuilt reward can skip Populate entirely. Hook both paths, and never
// advance the source sequence on repeated calls with the same object.
[HarmonyPatch]
internal static class RelicOffers
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> Targets()
    {
        yield return AccessTools.Method(typeof(RelicReward), nameof(RelicReward.Populate));
        foreach (var ctor in AccessTools.GetDeclaredConstructors(typeof(RelicReward)))
            if (ctor.GetParameters().Any(p => p.ParameterType == typeof(RelicModel))) yield return ctor;
    }

    [HarmonyPostfix]
    private static void After(RelicReward __instance) =>
        ItemValues.Offer(__instance.Relic, __instance.Player, "reward");
}

[HarmonyPatch(typeof(PotionReward), nameof(PotionReward.Potion), MethodType.Setter)]
internal static class PotionOffers
{
    [HarmonyPostfix]
    private static void After(PotionReward __instance, PotionModel? __0) =>
        ItemValues.Offer(__0, __instance.Player, "reward");
}

[HarmonyPatch(typeof(MerchantRelicEntry), nameof(MerchantRelicEntry.Model), MethodType.Setter)]
internal static class ShopRelicValues
{
    [HarmonyPostfix]
    private static void After(MerchantRelicEntry __instance, RelicModel? __0) =>
        ItemValues.Offer(__0, __instance.Player, "shop");
}

[HarmonyPatch(typeof(MerchantPotionEntry), nameof(MerchantPotionEntry.Model), MethodType.Setter)]
internal static class ShopPotionValues
{
    [HarmonyPostfix]
    private static void After(MerchantPotionEntry __instance, PotionModel? __0) =>
        ItemValues.Offer(__0, __instance.Player, "shop");
}

// Native event options assign the owner before building the description.
// Direct grants, combat-created potions and purchases also pass this point.
[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.Owner), MethodType.Setter)]
internal static class ReceiveRelic
{
    [HarmonyPostfix]
    private static void After(RelicModel __instance, Player? __0) =>
        ItemValues.Offer(__instance, __0, "receive");
}

[HarmonyPatch(typeof(PotionModel), nameof(PotionModel.Owner), MethodType.Setter)]
internal static class ReceivePotion
{
    [HarmonyPostfix]
    private static void After(PotionModel __instance, Player? __0) =>
        ItemValues.Offer(__instance, __0, "receive");
}

// Voting and the shared grab bag keep canonical models. Only the display
// receives a disposable copy. The eventual winner gets the same room roll.
[HarmonyPatch]
internal static class TreasurePreview
{
    [HarmonyTargetMethod]
    private static MethodBase? Target() =>
        GameApi.Find("Nodes.Screens.TreasureRoomRelic.NTreasureRoomRelicHolder")?.GetMethod("Initialize",
            [typeof(RelicModel), typeof(IRunState)]);

    [HarmonyPrefix]
    internal static void Before(ref RelicModel __0, IRunState __1)
    {
        if (!ModEntry.RelicValuesActive || !ModEntry.Config.RandomRelicValues ||
            !__0.IsCanonical || __0.GetType().Assembly != typeof(RelicModel).Assembly) return;
        var copy = __0.ToMutable();
        ItemValues.Treasure(copy, __1);
        if (ItemValues.Seed(copy) != 0) __0 = copy;
    }
}
