using System.Globalization;
using HarmonyLib;
using MegaCrit.Sts2.Core.Multiplayer;

namespace SpireShuffle;

// Extend only our advertised multiplayer version. A different settings
// file can otherwise create different monsters or a different reward count.
// Preserve all native version checks, peer fields and the packet format.
[HarmonyPatch(typeof(PeerVersionInfo), nameof(PeerVersionInfo.LocalDefault))]
internal static class LobbySettings
{
    internal static string Label(Options c)
    {
        bool[] flags = [c.ShuffleEncounters, c.ShuffleActBosses, c.RandomHp, c.FreshHpEachRun, c.ShuffleRelics, c.RandomGold,
            c.ShuffleStartingDeck, c.FreshDeckEachRun, c.MixedCards, c.MixedPotions, c.ShuffleShops, c.ShuffleChests, c.ShuffleEvents,
            c.CardQuality, c.RandomEnergy, c.ShowNextEnergy, c.WeightedHp, c.RandomEnemyAttack, c.QualityOnPickup,
            c.RandomCardValues, c.StatusEffects, c.RandomRelicValues, c.RandomPotionValues];
        int bits = flags.Aggregate(0, (value, enabled) => (value << 1) | (enabled ? 1 : 0));
        int[] values = [bits, c.BossPercent, c.ElitePercent, c.MinHp, c.Act1MaxHp, c.Act2MaxHp,
            c.Act3MaxHp, c.BonusRelicPercent, c.MinGold, c.MaxGold, c.SkulkingColonyMaxHp,
            c.ExoskeletonMaxHp, c.Act1BossMinHp, c.Act2BossMinHp, c.Act3BossMinHp, c.BossMaxHp];
        string label = "+cfg7." + string.Join(".", values.Select(n => n.ToString("X", CultureInfo.InvariantCulture)));
        return ModEntry.DisabledGroups.Length == 0 ? label : label + ".off." + ModEntry.DisabledGroups;
    }

    [HarmonyPostfix]
    internal static void After(ref PeerVersionInfo __result)
    {
        if (__result.gameplayAffectingMods is not { } names) return;
        int index = names.FindIndex(n => n.StartsWith(ModEntry.Id + "-", StringComparison.Ordinal));
        if (index < 0) return;
        names[index] += Label(ModEntry.Config);
    }
}
