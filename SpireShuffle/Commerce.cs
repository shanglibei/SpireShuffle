using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyMerchantCardPool))]
internal static class ShopCards
{
    // Mix the input of both class and colorless slots. Leave prices,
    // discounts, blacklist and restocking to the native merchant.
    [HarmonyPrefix]
    private static void Before(IRunState __0, Player __1, ref IEnumerable<CardModel> __2)
    {
        if (!ModEntry.Config.ShuffleShops || !ModEntry.Config.MixedCards) return;
        __2 = MixedCards.Pools.SelectMany(p => p.GetUnlockedCards(__1.UnlockState, __0.CardMultiplayerConstraint))
            .Where(MixedCards.Standard).DistinctBy(c => c.Id).ToArray();
    }
}

// All normal shop potion rolls (including restocks) use the shop RNG.
// Limit the scope to this synchronous factory call and restore it on errors.
[HarmonyPatch(typeof(PotionFactory), nameof(PotionFactory.CreateRandomPotionsOutOfCombat))]
internal static class PotionSource
{
    [ThreadStatic] internal static bool KeepShopPool;

    [HarmonyPrefix]
    private static void Enter(Player __0, MegaCrit.Sts2.Core.Random.Rng __2, out bool __state)
    {
        __state = KeepShopPool;
        KeepShopPool = !ModEntry.Config.ShuffleShops && ReferenceEquals(__0.PlayerRng.Shops, __2);
    }

    [HarmonyFinalizer]
    private static void Exit(bool __state) => KeepShopPool = __state;
}

[HarmonyPatch(typeof(MerchantInventory), "GetDefaultRelicEntries")]
internal static class ShopRelics
{
    internal static List<RelicModel> Pool(Player player)
    {
        // The game's default prices for starter/ancient/event relics are
        // 999,999,999. Keep those in loot/chests, never display a bogus price.
        return Relics.All.Where(r => r.Rarity is RelicRarity.Common or RelicRarity.Uncommon or
                RelicRarity.Rare or RelicRarity.Shop)
            .Where(r => r.IsAllowedInShops && Relics.Eligible(r, player) && r.MerchantCost is > 0 and < 10000)
            .ToList();
    }

    internal static RelicModel Take(Player player, List<RelicModel> pool)
    {
        int index = player.PlayerRng.Shops.NextInt(pool.Count);
        var choice = pool[index];
        pool.RemoveAt(index);
        player.RelicGrabBag.Remove(choice);
        player.RunState.SharedRelicGrabBag.Remove(choice);
        return choice;
    }

    [HarmonyPrefix]
    private static bool Before(Player __0, ref List<MerchantRelicEntry> __result)
    {
        if (!ModEntry.Config.ShuffleShops) return true;
        return Create(__0, ref __result);
    }

    internal static bool Create(Player __0, ref List<MerchantRelicEntry> __result)
    {
        var list = Pool(__0);
        if (list.Count < 3) return true;
        __result = new List<MerchantRelicEntry>(3);
        for (int i = 0; i < 3; i++)
            __result.Add(new MerchantRelicEntry(Take(__0, list).ToMutable(), __0));
        return false;
    }
}

// Older inventories fill a private list rather than returning a new list.
[HarmonyPatch(typeof(MerchantInventory), "PopulateRelicEntries")]
internal static class LegacyShopRelics
{
    [HarmonyPrefix]
    private static bool Before(MerchantInventory __instance, List<MerchantRelicEntry> ____relicEntries)
    {
        if (!ModEntry.Config.ShuffleShops || ____relicEntries.Count != 0) return true;
        var entries = new List<MerchantRelicEntry>();
        if (ShopRelics.Create(__instance.Player, ref entries)) return true;
        ____relicEntries.AddRange(entries);
        return false;
    }
}

[HarmonyPatch(typeof(RelicFactory), nameof(RelicFactory.PullNextRelicFromBack),
    [typeof(Player), typeof(RelicRarity), typeof(Func<RelicModel, bool>)])]
internal static class ShopRefill
{
    [HarmonyPrefix]
    private static bool Before(Player __0, Func<RelicModel, bool>? __2, ref RelicModel __result)
    {
        if (!ModEntry.Config.ShuffleShops) return true;
        var list = ShopRelics.Pool(__0);
        if (__2 != null) list = list.Where(__2).ToList();
        if (list.Count == 0) return true;
        __result = ShopRelics.Take(__0, list);
        return false;
    }
}

[HarmonyPatch(typeof(TreasureRoomRelicSynchronizer), nameof(TreasureRoomRelicSynchronizer.BeginRelicPicking))]
internal static class OpenChest
{
    [ThreadStatic] internal static TreasureRoomRelicSynchronizer? Active;

    [HarmonyPrefix]
    private static void Enter(TreasureRoomRelicSynchronizer __instance, out TreasureRoomRelicSynchronizer? __state)
    {
        __state = Active;
        Active = __instance;
    }

    [HarmonyFinalizer]
    private static void Exit(TreasureRoomRelicSynchronizer? __state) => Active = __state;
}

[HarmonyPatch(typeof(RelicGrabBag), nameof(RelicGrabBag.PullFromFront), [typeof(RelicRarity), typeof(IRunState)])]
internal static class ChestRelic
{
    [HarmonyPrefix]
    private static bool Before(RelicGrabBag __instance, IRunState __1, ref RelicModel? __result)
    {
        if (!ModEntry.Config.ShuffleChests || !ReferenceEquals(__instance, __1.SharedRelicGrabBag) ||
            OpenChest.Active?.CurrentRelics is not { } current) return true;

        // The winner is not known until after the vote. Every possible winner
        // must be able to claim the same canonical relic.
        var offered = current.Select(r => r.Id).ToHashSet();
        var choices = Relics.All.Where(r => !offered.Contains(r.Id) &&
            __1.Players.All(p => Relics.Eligible(r, p, shared: true))).ToArray();
        if (choices.Length == 0) return true;
        var rng = Streams.Room(__1, FormattableString.Invariant($"chest/{current.Count}"));
        __result = rng.Pick(choices);
        __instance.Remove(__result);
        return false;
    }
}
