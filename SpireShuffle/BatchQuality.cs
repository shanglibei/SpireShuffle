using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Relics;

namespace SpireShuffle;

// The relic uses a detached clone for the preview, but a run-owned
// instance for the actual transformation. Both clone the same template
// before upgrade/enchantment. Key that clone by the original deck slot.
[HarmonyPatch(typeof(Claws), "CreateMaulFromOriginal")]
internal static class MaulQuality
{
    [ThreadStatic] private static CardModel? source;

    [HarmonyPrefix]
    private static void Begin(CardModel __0, out CardModel? __state)
    {
        __state = source;
        source = __0;
    }

    internal static void Assign(CardModel clone)
    {
        if (source is not { IsMutable: true, Owner: { } owner } from || clone.GetType().Name != "Maul") return;
        int position = 0;
        foreach (var original in owner.Deck.Cards)
        {
            if (ReferenceEquals(original, from)) break;
            ++position;
        }
        string domain = FormattableString.Invariant($"maul/{position}/{from.Id.Entry}/{CardQuality.Of(from)?.Ticket ?? 0}");
        CardQuality.Offer(owner.RunState, owner, clone, fixedSource: domain);
    }

    [HarmonyFinalizer]
    private static void End(CardModel? __state) => source = __state;
}

// Scroll Boxes materializes all of its bundles synchronously, then waits
// for a selection. Give even a triple-Claw bundle three independent slots.
// The scope ends when the native method returns its Task, including errors.
// No ambient state may follow that Task into a later room or choice.
[HarmonyPatch(typeof(ScrollBoxes), nameof(ScrollBoxes.AfterObtained))]
internal static class BundleQuality
{
    private sealed class Batch(Player owner)
    {
        internal readonly Player Owner = owner;
        internal int Index;
    }

    [ThreadStatic] private static Batch? current;

    [HarmonyPrefix]
    private static void Begin(ScrollBoxes __instance, out Batch? __state)
    {
        __state = current;
        current = new Batch(__instance.Owner);
    }

    internal static string? Source(Player player) => current is { } batch && batch.Owner == player
        ? FormattableString.Invariant($"scroll-boxes/{batch.Index++}") : null;

    [HarmonyFinalizer]
    private static void End(Batch? __state) => current = __state;
}
