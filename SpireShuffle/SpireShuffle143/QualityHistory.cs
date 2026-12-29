using System.Reflection;
using HarmonyLib;
using MegaCrit.Sts2.Core.Nodes.Screens.RunHistoryScreen;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

// Vanilla history merges every card of the same kind, upgrade and
// enchantment. Restrict the new grouping key to this UI method. Global
// SerializableCard equality also serves non-UI consumers and must not change.
[HarmonyPatch(typeof(NDeckHistory), "PopulateCards")]
internal sealed class QualityHistory : IEqualityComparer<SerializableCard>
{
    private static readonly QualityHistory Comparer = new();

    private static (int Ticket, int Factor, int OldFactor) Roll(SerializableCard card) =>
        (card.Props?.ints?.FirstOrDefault(p => p.name == CardQuality.Key).value ?? 0,
         card.Props?.ints?.FirstOrDefault(p => p.name == CardQuality.ValueKey).value ?? 0,
         card.Props?.ints?.FirstOrDefault(p => p.name == CardQuality.LegacyValueKey).value ?? 0);

    public bool Equals(SerializableCard? x, SerializableCard? y) => ReferenceEquals(x, y) ||
        (x != null && y != null && x.Equals(y) && Roll(x) == Roll(y));
    public int GetHashCode(SerializableCard value) => HashCode.Combine(value.GetHashCode(), Roll(value));

    internal static IEnumerable<IGrouping<SerializableCard, SerializableCard>> GroupCards(
        IEnumerable<SerializableCard> cards, Func<SerializableCard, SerializableCard> key) =>
        cards.GroupBy(key, Comparer);

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> IncludeQuality(IEnumerable<CodeInstruction> source)
    {
        var list = source.ToList();
        var grouping = list.SingleOrDefault(i => i.operand is MethodInfo m && m.DeclaringType == typeof(Enumerable) &&
            m.Name == nameof(Enumerable.GroupBy) && m.GetParameters().Length == 2 &&
            m.GetGenericArguments().SequenceEqual([typeof(SerializableCard), typeof(SerializableCard)]));
        if (grouping == null) throw new MissingMethodException("No native deck-history card grouping.");
        grouping.operand = AccessTools.Method(typeof(QualityHistory), nameof(GroupCards));
        return list;
    }
}

[HarmonyPatch(typeof(NDeckHistoryEntry), "Reload")]
internal static class HistoryCaption
{
    [HarmonyPostfix]
    private static void After(NDeckHistoryEntry __instance)
    {
        if (__instance.Card is { } card && CardQuality.Of(card) is { } roll)
            QualityColor.Decorate(__instance.GetNodeOrNull<MegaCrit.Sts2.addons.mega_text.MegaLabel>("%Label"), roll, card.Title);
    }
}
