using System.Reflection;
using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

internal static class ItemValues
{
    private sealed record Roll(int Seed);
    private static readonly ConditionalWeakTable<AbstractModel, Roll> rolls = new();
    private static readonly ConditionalWeakTable<Player, Dictionary<string, int>> counts = new();
    private static readonly FieldInfo? potionVars = PotionStorage();
    private static FieldInfo? PotionStorage()
    {
        var fields = AccessTools.GetDeclaredFields(typeof(PotionModel))
            .Where(f => !f.IsStatic && f.FieldType == typeof(DynamicVarSet)).ToArray();
        return fields.Length == 1 ? fields[0] : fields.FirstOrDefault(f => f.Name == "_dynamicVars");
    }
    internal static bool SupportsPotionCopies => potionVars != null;
    internal static int Seed(AbstractModel? item) =>
        item != null && rolls.TryGetValue(item, out var roll) ? roll.Seed : 0;

    private static bool Enabled(AbstractModel item) => item switch
    {
        RelicModel => ModEntry.RelicValuesActive && ModEntry.Config.RandomRelicValues,
        PotionModel => ModEntry.PotionValuesActive && ModEntry.Config.RandomPotionValues,
        _ => false
    };

    // The room and item ID are stable across peers. A pinned position is used
    // for initial items, shuffled drops and shared chest choices. Other offers
    // count new objects only, never tooltip reads, copies or repeated draws.
    internal static void Offer(AbstractModel? item, Player? player, string source, int? position = null)
    {
        if (item is not { IsMutable: true } || !Enabled(item) || rolls.TryGetValue(item, out _) ||
            player?.RunState is not RunState run || item.GetType().Assembly != typeof(RelicModel).Assembly) return;
        if (source == "receive" && item is RelicModel relic && run.CurrentRoom is TreasureRoom)
        {
            Treasure(relic, run);
            return;
        }
        // Hungry for Mushrooms creates a fresh instance of the chosen relic
        // after displaying both options. Each choice is unique in that room.
        if (source == "receive" && item is RelicModel && run.CurrentRoom is EventRoom &&
            item.GetType().Name is ("BigMushroom" or "FragrantMushroom"))
            position = 0;
        int owner = run.GetPlayerSlotIndex(player);
        if (owner < 0) return;
        string domain = FormattableString.Invariant(
            $"item/{owner}/{run.CurrentActIndex}/{run.CurrentMapCoord?.col}/{run.CurrentMapCoord?.row}/{run.CurrentRoomCount}/{source}/{item.Id}");
        if (position == null)
        {
            var seen = counts.GetOrCreateValue(player);
            position = seen.GetValueOrDefault(domain);
            seen[domain] = position.Value + 1;
        }
        Assign(item, run, FormattableString.Invariant($"{domain}/{position}"));
    }

    // Every player votes on exactly the same treasure. The awarded copy is
    // constructed by the game from the canonical relic after voting ends.
    internal static void Treasure(RelicModel item, IRunState run)
    {
        if (!Enabled(item) || !item.IsMutable || rolls.TryGetValue(item, out _)) return;
        Assign(item, run, FormattableString.Invariant(
            $"chest/{run.CurrentActIndex}/{run.CurrentMapCoord?.col}/{run.CurrentMapCoord?.row}/{item.Id.Entry}"));
    }

    private static void Assign(AbstractModel item, IRunState run, string key) =>
        Restore(item, new Rng((uint)RunValues.For(run), key).NextInt(2, QualityRoll.Maximum + 1));

    // A zero stamp marks an item from a save without item randomization.
    // Only a freshly generated item draws a seed. On restore replay the
    // stored seed even when future rolls were disabled in the config.
    internal static void Restore(AbstractModel item, int seed)
    {
        if (!item.IsMutable || item.GetType().Assembly != typeof(RelicModel).Assembly ||
            rolls.TryGetValue(item, out _)) return;
        if (seed is < 2 or > QualityRoll.Maximum)
        {
            rolls.Add(item, new Roll(0));
            return;
        }
        DynamicVarSet fields;
        if (item is PotionModel potion)
        {
            if (potionVars == null) return;
            // Some game builds copy the already-cached prototype by reference.
            // Mutating it would also change the compendium and later bottles.
            fields = potion.DynamicVars.Clone(potion);
            potionVars.SetValue(potion, fields);
        }
        else if (item is RelicModel relic) fields = relic.DynamicVars;
        else return;
        bool changed = false;
        foreach (var (name, field) in fields)
        {
            if (!ItemFields.CanRoll(item, name, field)) continue;
            field.BaseValue = RunValues.Scale(field.BaseValue, RunValues.Rate(seed, name));
            changed = true;
        }
        if (changed && item.GetType().Name == "TheBoot" && fields.TryGetValue("DamageMinimum", out var minimum)
            && fields.TryGetValue("DamageThreshold", out var threshold))
            threshold.BaseValue = minimum.BaseValue - 1;
        rolls.Add(item, new Roll(changed ? seed : 0));
    }

    internal static void Copy(AbstractModel source, AbstractModel copy)
    {
        if (!rolls.TryGetValue(source, out var roll) || !copy.IsMutable) return;
        if (copy is PotionModel potion && potionVars != null)
            potionVars.SetValue(potion, potion.DynamicVars.Clone(potion));
        rolls.AddOrUpdate(copy, roll);
    }

    internal static void Start(IRunState run)
    {
        foreach (var player in run.Players)
        {
            for (int i = 0; i < player.Relics.Count; ++i)
                Offer(player.Relics[i], player, "starting", i);
            for (int i = 0; i < player.PotionSlots.Count; ++i)
                Offer(player.PotionSlots[i], player, "starting", i);
        }
    }
}

[HarmonyPatch(typeof(AbstractModel), nameof(AbstractModel.MutableClone))]
internal static class CopyItemValues
{
    [HarmonyPostfix]
    private static void After(AbstractModel __instance, AbstractModel __result)
    {
        if (__instance is (PotionModel or RelicModel) && __instance.IsMutable)
            ItemValues.Copy(__instance, __result);
    }
}

[HarmonyPatch(typeof(RunManager), "InitializeNewRun")]
internal static class StartingItemValues
{
    [HarmonyPrefix]
    private static void Before(RunManager __instance)
    {
        if (__instance.DebugOnlyGetState() is { } run) ItemValues.Start(run);
    }
}

[HarmonyPatch]
internal static class RelicPersistence
{
    private const string Key = nameof(Slot.SpireShuffleRelicV1);
    private sealed class Slot
    {
        [SavedProperty] public int SpireShuffleRelicV1 { get; set; }
    }

    [HarmonyPatch(typeof(ModelIdSerializationCache), nameof(ModelIdSerializationCache.Init)), HarmonyPrefix]
    private static void Register() => ModelIdSerializationCache.CacheSavedPropertiesForTypeDebug(typeof(Slot));

    [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.ToSerializable)), HarmonyPostfix]
    private static void Save(RelicModel __instance, SerializableRelic __result)
    {
        int seed = ItemValues.Seed(__instance);
        if (seed == 0) return;
        var props = __result.Props ??= new SavedProperties();
        var entries = props.ints ??= [];
        if (!entries.Any(e => e.name == Key)) entries.Add(new SavedProperties.SavedProperty<int>(Key, seed));
    }

    [HarmonyPatch(typeof(RelicModel), nameof(RelicModel.FromSerializable)), HarmonyPostfix]
    private static void Load(SerializableRelic __0, RelicModel __result) =>
        ItemValues.Restore(__result, __0.Props?.ints?.FirstOrDefault(p => p.name == Key).value ?? 0);
}
