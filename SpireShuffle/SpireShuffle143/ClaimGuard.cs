using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rewards;

namespace SpireShuffle;

// A second item, a sub-reward, or sacrificing a card can change the deck or
// inventory between offering a relic and actually clicking it. Validate our
// own slots before the game writes inventory and history.
[HarmonyPatch(typeof(RelicReward), "OnSelect")]
internal static class ClaimGuard
{
    private sealed record Slot(List<Reward> Tray, int Ordinal);
    private static readonly ConditionalWeakTable<RelicReward, Slot> rolled = new();

    internal static RelicReward Offer(RelicModel item, Player player, List<Reward> tray, int ordinal)
    {
        ItemValues.Offer(item, player, "drop", ordinal);
        var reward = ApiVariants.Reward(item, player);
        rolled.Add(reward, new Slot(tray, ordinal));
        if (!item.IsStackable)
        {
            // Prevent a nested vanilla roll (e.g. Calling Bell) from giving
            // the player an item still waiting in this tray.
            player.RelicGrabBag.Remove(item);
            player.RunState.SharedRelicGrabBag.Remove(item);
        }
        return reward;
    }

    private static bool Ready(RelicModel item, Player player)
    {
        if (!Relics.Eligible(item.CanonicalInstance, player)) return false;
        if (item is TouchOfOrobas touch)
            return player.Relics.FirstOrDefault(r => r.Rarity == RelicRarity.Starter)?.Id == touch.StarterRelic &&
                   touch.UpgradedRelic != null && player.GetRelicById(touch.UpgradedRelic) == null;
        if (item is ArchaicTooth tooth)
            return player.Deck.Cards.Any(c => c.Id == tooth.StarterCard?.Id);
        return true;
    }

    [HarmonyPrefix]
    private static bool Before(RelicReward __instance, ref RelicModel? ____relic, ref Task<bool> __result)
    {
        if (!rolled.TryGetValue(__instance, out var slot) || ____relic == null) return true;
        if (__instance.SuccessfullySelected)
        {
            __result = Task.FromResult(false);
            return false;
        }
        var player = __instance.Player;
        if (Ready(____relic, player)) return true;

        var offered = slot.Tray.OfType<RelicReward>().Where(r => r.Relic != null)
            .Select(r => r.Relic!.Id).ToHashSet();
        var choices = Relics.All.Where(r => !offered.Contains(r.Id) &&
            r.Rarity is RelicRarity.Common or RelicRarity.Uncommon or RelicRarity.Rare &&
            Relics.Eligible(r, player, shared: true)).ToArray();
        if (choices.Length == 0)
        {
            __result = Task.FromResult(false);
            return false;
        }
        int seat = player.RunState.GetPlayerSlotIndex(player);
        var rng = Streams.Room(player.RunState, FormattableString.Invariant($"replacement/{seat}/{slot.Ordinal}"));
        var replacement = rng.Pick(choices).ToMutable();
        Log.Info($"[SpireShuffle] {____relic.Id.Entry} no longer valid. Substituting {replacement.Id.Entry}.");
        ____relic = replacement;
        return true;
    }
}
