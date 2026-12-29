using HarmonyLib;
using System.Runtime.CompilerServices;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Potions;
using MegaCrit.Sts2.Core.Factories;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.CardPools;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

[HarmonyPatch(typeof(RewardsSet), nameof(RewardsSet.WithRewardsFromRoom))]
internal static class BattleLoot
{
    [HarmonyPostfix]
    private static void After(RewardsSet __instance, AbstractRoom __0)
    {
        if (__0 is not CombatRoom room || !MapBattle.TryGet(room, out _) ||
            !room.Encounter.ShouldGiveRewards || room.ParentEventId != null) return;

        var player = __instance.Player;
        var run = player.RunState;
        if (room.RoomType == RoomType.Boss && run.CurrentActIndex == run.Acts.Count - 1) return;
        var rewards = __instance.Rewards;
        room.ExtraRewards.TryGetValue(player, out var extras);
        bool Ordinary(Reward r) => r.ParentRewardSet == null && extras?.Contains(r) != true;
        // Keep special campaigns' reward suppression, stolen-gold returns and
        // preconfigured event/quest items. Use the regular claim/sync path.
        if (!rewards.Any(Ordinary)) return;

        var config = ModEntry.Config;
        int slot = run.GetPlayerSlotIndex(player);
        if (config.RandomGold)
        {
            var gold = rewards.OfType<GoldReward>().FirstOrDefault(r => !r.IsPopulated && Ordinary(r));
            if (gold != null) BattleGold.Mark(gold, run, slot);
        }
        if (!config.ShuffleRelics || !ApiVariants.HasPreset) return;
        if (!rewards.OfType<RelicReward>().Any(Ordinary) &&
            Streams.Room(run, FormattableString.Invariant($"drop/{slot}")).NextInt(100) < config.BonusRelicPercent)
            rewards.Add(new RelicReward(player));
        FillRandomSlots(player, rewards, room);
    }

    internal static void FillRandomSlots(Player player, List<Reward> rewards, CombatRoom room)
    {
        var run = player.RunState;
        int slot = run.GetPlayerSlotIndex(player);
        var taken = rewards.OfType<RelicReward>().Where(r => r.Relic != null).Select(r => r.Relic!.Id).ToHashSet();
        room.ExtraRewards.TryGetValue(player, out var extras);
        int ordinal = 0;
        for (int i = 0; i < rewards.Count; i++)
        {
            if (rewards[i] is not RelicReward relic) continue;
            ++ordinal;
            if (relic.IsPopulated || relic.ParentRewardSet != null || extras?.Contains(relic) == true) continue;
            var rng = Streams.Room(run, FormattableString.Invariant($"relic/{slot}/{ordinal}"));
            var item = Relics.Roll(player, rng, taken);
            if (item == null) continue;
            rewards[i] = ClaimGuard.Offer(item, player, rewards, ordinal);
            taken.Add(item.Id);
        }
    }
}

// Let the game roll its own room-specific amount first, including the native
// reward RNG advance. Only ordinary, unpopulated map-combat gold is marked.
[HarmonyPatch(typeof(GoldReward), nameof(GoldReward.Populate))]
internal static class BattleGold
{
    private sealed record Factor(int Rate);
    private static readonly ConditionalWeakTable<GoldReward, Factor> rates = new();
    private static readonly Action<GoldReward, int>? setAmount = AccessTools
        .PropertySetter(typeof(GoldReward), nameof(GoldReward.Amount))?.CreateDelegate<Action<GoldReward, int>>();

    internal static void Mark(GoldReward gold, IRunState run, int slot)
    {
        string key = RunHealth.Vary(run, FormattableString.Invariant($"gold/{slot}"));
        rates.AddOrUpdate(gold, new Factor(RunValues.Percent(Streams.Room(run, key))));
    }

    [HarmonyPostfix]
    private static void After(GoldReward __instance)
    {
        if (setAmount == null || __instance.Amount <= 0 || !rates.TryGetValue(__instance, out var factor)) return;
        var config = ModEntry.Config;
        setAmount(__instance, Math.Clamp(RunValues.Scale(__instance.Amount, factor.Rate),
            config.MinGold, config.MaxGold));
    }
}

// Additional random slots from Black Star etc. are added after Populate.
// Predetermined slots and non-room offers are deliberately left alone.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyRewards))]
internal static class ExtraLoot
{
    [HarmonyPostfix]
    private static void After(Player __1, List<Reward> __2, AbstractRoom? __3)
    {
        if (ApiVariants.HasPreset && ModEntry.Config.ShuffleRelics && __3 is CombatRoom room && MapBattle.TryGet(room, out _) &&
            __2.OfType<RelicReward>().Any(r => !r.IsPopulated))
            BattleLoot.FillRandomSlots(__1, __2, room);
    }
}

// The tutorial supplies a prebuilt reward tray for the first Ironclad
// battles. Use normal generation when the player enabled mixed rewards.
[HarmonyPatch(typeof(RewardsSet), "TryGenerateTutorialRewards")]
internal static class FirstRunLoot
{
    [HarmonyPrefix]
    private static bool Before(AbstractRoom __1, ref bool __result)
    {
        if (!ModEntry.Config.MixedCards || __1 is not CombatRoom room || !MapBattle.TryGet(room, out _)) return true;
        __result = false;
        return false;
    }
}

[HarmonyPatch(typeof(CardCreationOptions), nameof(CardCreationOptions.ForRoom))]
internal static class MixedCards
{
    internal static IEnumerable<CardPoolModel> Pools =>
        ModelDb.AllCharacterCardPools.Append(ModelDb.CardPool<ColorlessCardPool>()).DistinctBy(p => p.Id);

    internal static bool Standard(CardModel c) => c.Rarity is CardRarity.Common or CardRarity.Uncommon or CardRarity.Rare;

    [HarmonyPostfix]
    private static void After(Player __0, RoomType __1, CardCreationOptions __result)
    {
        if (!ModEntry.Config.MixedCards || __1 is not (RoomType.Monster or RoomType.Elite or RoomType.Boss)) return;
        __result.WithCardPools(Pools);
        // The Hunt and other Blitz variants select their own rarities.
        if (ApiVariants.Blitz(__0.RunState)) return;
        // Preserve the player's explicit rare-only elite modifier.
        if (__1 != RoomType.Elite || !__0.RunState.Modifiers.Any(m => m is MegaCrit.Sts2.Core.Models.Modifiers.BigGameHunter))
            __result.WithRarityOdds(CardRarityOddsType.Uniform);
    }
}

// Blitz uses its own fixed-rarity rewards and merchant deals. Honor those
// promises while expanding the relevant class pool.
[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyCardRewardCreationOptions))]
internal static class BlitzCards
{
    [HarmonyPrefix]
    private static void Before(IRunState __0, Player __1, CardCreationOptions __2)
    {
        if (!ApiVariants.Blitz(__0) || !ModEntry.Config.MixedCards ||
            __2.CardPools.Count != 1 || __2.CardPools.First().Id != __1.Character.CardPool.Id ||
            (__2.Flags & CardCreationFlags.NoCardPoolModifications) != 0) return;
        bool battle = (__2.Flags & CardCreationFlags.IsFromCombat) != 0;
        bool shop = ModEntry.Config.ShuffleShops && __0.CurrentRoom is MerchantRoom &&
                    (__2.RarityOdds.ToString() == "Blitz" || __2.RngOverride == __1.PlayerRng.Shops ||
                     (__2.Flags & CardCreationFlags.NoRarityModification) != 0);
        if (battle || shop) __2.WithCardPools(MixedCards.Pools);
    }
}

// Storing a delegate in CardPoolFilter prevents the game from serializing
// extra rewards. Filter the enumeration instead, also after a reload.
[HarmonyPatch(typeof(CardCreationOptions), nameof(CardCreationOptions.GetPossibleCards))]
internal static class MixedCandidates
{
    [HarmonyPostfix]
    private static void After(CardCreationOptions __instance, ref IEnumerable<CardModel> __result)
    {
        if (!ModEntry.Config.MixedCards || __instance.Source != CardCreationSource.Encounter ||
            __instance.RarityOdds != CardRarityOddsType.Uniform || __instance.CardPools.Count < 2) return;
        __result = __result.Where(MixedCards.Standard).DistinctBy(c => c.Id);
    }
}

[HarmonyPatch(typeof(PotionFactory), nameof(PotionFactory.GetPotionOptions))]
internal static class MixedPotions
{
    [HarmonyPostfix]
    private static void After(Player __0, ref IEnumerable<PotionModel> __result)
    {
        if (!ModEntry.Config.MixedPotions || PotionSource.KeepShopPool) return;
        var additional = ModelDb.AllCharacterPotionPools.SelectMany(pool => pool.GetUnlockedPotions(__0.UnlockState))
            .Where(p => p.Rarity is PotionRarity.Common or PotionRarity.Uncommon or PotionRarity.Rare)
            .Where(p => p is not MegaCrit.Sts2.Core.Models.Potions.EssenceOfDarkness || __0.BaseOrbSlotCount > 0);
        __result = __result.Concat(additional).DistinctBy(p => p.Id).OrderBy(p => p.Id.Entry, StringComparer.Ordinal).ToArray();
    }
}
