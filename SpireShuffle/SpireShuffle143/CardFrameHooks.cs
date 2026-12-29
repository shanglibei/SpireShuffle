using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace SpireShuffle;

// NCard nodes are pooled. The game discards signal connections on return.
// Refresh from the actual model reload and keep all nodes inside CardContainer.
[HarmonyPatch(typeof(NCard), "Reload")]
internal static class CardFrameHooks
{
    private static readonly ConditionalWeakTable<NCard, FrameCanvas> views = new();
    private static readonly HashSet<int> failed = [];
    // Only the disposable centre-stage card supplies its own fire effect.
    // Gameplay cards with the same model keep their normal, looping frame.
    internal const string OwnLight = "SpireShuffleRevealLight";

    internal static void Reset(NCard card)
    {
        if (views.TryGetValue(card, out var view)) view.Clear();
    }

    [HarmonyPostfix]
    private static void After(NCard __instance)
    {
        var n = __instance;
        if (!ModEntry.Config.CardEffects || n.Visibility != ModelVisibility.Visible || n.Model == null ||
            CardQuality.Of(n.Model) is not { } roll || !FrameCanvas.HasFrame(roll.Rank) || failed.Contains(roll.Rank) ||
            (roll.Rank >= 4 && n.HasMeta(OwnLight)))
        {
            Reset(n);
            return;
        }
        try
        {
            if (!n.IsNodeReady() || n.Body is not { } body) { Reset(n); return; }
            var frame = n.GetNodeOrNull<Control>("%Frame");
            if (frame?.Visible != true) frame = n.GetNodeOrNull<Control>("%AncientBorder");
            if (frame?.Visible != true || frame.GetParent() != body) { Reset(n); return; }
            var view = views.GetValue(n, static _ => new FrameCanvas());
            view.Show(body, frame, roll.Rank, ModEntry.Config.AnimateCardEffects, roll.Ticket);
        }
        catch (Exception error)
        {
            Reset(n);
            if (failed.Add(roll.Rank))
                Log.Warn($"[SpireShuffle] Skipped frame rank {roll.Rank}. {error.GetBaseException().Message}");
        }
    }
}

[HarmonyPatch(typeof(NCard), nameof(NCard.OnFreedToPool))]
internal static class ReleaseFrame
{
    [HarmonyPrefix]
    private static void Before(NCard __instance) => CardFrameHooks.Reset(__instance);
}

[HarmonyPatch(typeof(NCard), nameof(NCard.OnReturnedFromPool))]
internal static class ReuseFrame
{
    [HarmonyPostfix]
    private static void After(NCard __instance) => CardFrameHooks.Reset(__instance);
}
