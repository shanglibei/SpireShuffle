using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

internal static class Streams
{
    // Domain-separated, local RNGs: reopening a room or inspecting an item
    // cannot advance a shared counter or reroll another player's combat.
    public static Rng Room(IRunState state, string domain, MapCoord? preview = null)
    {
        MapCoord loc = preview ?? state.CurrentMapCoord ?? new MapCoord(-1, -1);
        return new Rng(state.Rng.Seed,
            FormattableString.Invariant($"SpireShuffle.v1/{state.CurrentActIndex}/{loc.col}/{loc.row}/{domain}"));
    }

    public static T Pick<T>(this Rng rng, IReadOnlyList<T> source) => source[rng.NextInt(source.Count)];
}

internal static class Encounters
{
    // Whole encounters preserve slot names, shared phases, minions, death
    // triggers and the correct assets. Do not spawn stand-alone boss parts.
    private static readonly Lazy<Dictionary<RoomType, EncounterModel[]>> pools = new(() =>
        ModelDb.Acts.SelectMany(a => a.AllEncounters)
            .Where(e => e.GetType().Assembly == typeof(EncounterModel).Assembly &&
                e.RoomType is RoomType.Monster or RoomType.Elite or RoomType.Boss && e.ShouldGiveRewards)
            .DistinctBy(e => e.Id).OrderBy(e => e.Id.Entry, StringComparer.Ordinal)
            .GroupBy(e => e.RoomType).ToDictionary(g => g.Key, g => g.ToArray()));

    internal static EncounterModel[] Pool(RoomType type) => pools.Value.GetValueOrDefault(type, []);

    internal static EncounterModel? Choose(IRunState run, Options options)
    {
        var rng = Streams.Room(run, "encounter");
        int roll = rng.NextInt(100);
        RoomType tier = roll < options.BossPercent ? RoomType.Boss :
            roll < options.BossPercent + options.ElitePercent ? RoomType.Elite : RoomType.Monster;
        var candidates = Pool(tier);
        // In Dread, seeing the act's designated boss removes its dominion.
        // Reserve those exact encounters for the actual boss node.
        if (ApiVariants.Dread(run) && tier == RoomType.Boss)
            candidates = candidates.Where(e => e.Id != run.Act.BossEncounter.Id &&
                e.Id != run.Act.SecondBossEncounter?.Id).ToArray();
        return candidates.Length == 0 ? null : rng.Pick(candidates);
    }

    // The original map category controls where the boss range applies.
    // Within that room, the encounter's roster identifies eligible monsters.
    // These two opening minions receive MinionPower only AFTER CreateCreature.
    internal static bool IsActBoss(RoomType kind, EncounterModel? encounter, string monster) =>
        kind == RoomType.Boss && encounter?.RoomType == RoomType.Boss &&
        monster is not ("KIN_FOLLOWER" or "TORCH_HEAD_AMALGAM") &&
        encounter.AllPossibleMonsters.Any(m => m.Id.Entry == monster);

    internal static int Hp(IRunState run, string monster, uint combatId, Options options,
        EncounterModel? encounter, RoomType kind = RoomType.Monster, string phase = "")
    {
        int act = run.CurrentActIndex;
        bool boss = IsActBoss(kind, encounter, monster);
        int max = boss ? options.BossMaxHp : options.HpCap(act);
        if (!boss)
        {
            // The default caps correspond to three 20-HP turns or three 9-damage hits.
            max = monster switch
            {
                "SKULKING_COLONY" => Math.Min(max, options.SkulkingColonyMaxHp),
                "EXOSKELETON" => Math.Min(max, options.ExoskeletonMaxHp),
                _ => max
            };
        }
        int min = boss ? Math.Max(options.MinHp, options.BossHpFloor(act)) : options.MinHp;
        min = Math.Min(min, max);

        // Keep the demo at 20 HP whenever it fits the configured bounds.
        if (RunHealth.IsDemo(run, monster, combatId))
            return Math.Clamp(20, min, max);
        // Suffixes distinguish phases in the RNG stream only. A revived boss
        // is still the same monster for the purposes of its health floor.
        var rng = Streams.Room(run, RunHealth.Domain(run, monster + phase, combatId, options));
        return RollHealth(rng, act, options.WeightedHp, min, max, boss);
    }

    private static readonly int[] Edges = [1, 31, 81, 151, 301, 501, 1000];
    private static readonly int[][] Weights =
    [
        [30, 40, 20, 7, 2, 1],
        [15, 25, 20, 20, 7, 3],
        [5, 15, 25, 30, 15, 10]
    ];
    private const int HighBossHealth = 1000;
    private static readonly int[][] BossWeights =
    [
        [50, 45, 5],
        [45, 45, 10],
        [40, 45, 15]
    ];

    internal static int RollHealth(Rng rng, int act, bool weighted, int min, int max, bool boss = false)
    {
        if (min == max) return min;
        if (!weighted) return rng.NextInt(min, max + 1);
        int index = Math.Clamp(act, 0, Weights.Length - 1);
        if (!boss) return RollWeightedHealth(rng, min, max, Edges, Weights[index]);

        // The first boss band extends 150 HP above the effective floor.
        ReadOnlySpan<int> edges = [1, Math.Min(min + 151, HighBossHealth), HighBossHealth, int.MaxValue];
        return RollWeightedHealth(rng, min, max, edges, BossWeights[index]);
    }

    // When a configured range cuts across bands, renormalize the reachable weights.
    private static int RollWeightedHealth(Rng rng, int min, int max, ReadOnlySpan<int> edges, ReadOnlySpan<int> weights)
    {
        Span<int> reachable = stackalloc int[weights.Length];
        int total = 0;
        for (int i = 0; i < weights.Length; ++i)
        {
            reachable[i] = Math.Max(min, edges[i]) < Math.Min(max + 1, edges[i + 1]) ? weights[i] : 0;
            total += reachable[i];
        }
        int roll = rng.NextInt(total);
        int band = 0;
        while (roll >= reachable[band]) roll -= reachable[band++];
        return rng.NextInt(Math.Max(min, edges[band]), Math.Min(max + 1, edges[band + 1]));
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.GenerateRooms))]
internal static class EndBosses
{
    [HarmonyPostfix]
    private static void Apply(RunManager __instance)
    {
        if (!ModEntry.Config.ShuffleActBosses || __instance.DebugOnlyGetState() is not { } state) return;
        var bosses = Encounters.Pool(RoomType.Boss);
        if (ApiVariants.Dread(state)) bosses = bosses.Where(ApiVariants.HasDominion).ToArray();
        if (bosses.Length < 2) return;

        var rng = new Rng(state.Rng.Seed, "SpireShuffle.v1/bosses");
        var remaining = bosses.ToList();
        EncounterModel Next()
        {
            if (remaining.Count == 0) remaining.AddRange(bosses);
            int index = rng.NextInt(remaining.Count);
            var pick = remaining[index];
            remaining.RemoveAt(index);
            return pick;
        }

        foreach (var act in state.Acts)
        {
            var boss = Next();
            act.SetBossEncounter(boss);
            if (!act.HasSecondBoss) continue;
            var second = Next();
            if (second.Id == boss.Id) second = rng.Pick(bosses.Where(b => b.Id != boss.Id).ToArray());
            act.SetSecondBossEncounter(second);
        }
    }
}

// Keep the actual encounter model intact. Only the room carries the original
// map category used by act counters, rewards, double bosses and progression.
internal sealed record MapBattle(RoomType Kind)
{
    private static readonly ConditionalWeakTable<CombatState, MapBattle> battles = new();
    internal static void Register(CombatRoom room, RoomType kind) => battles.GetValue(room.CombatState, _ => new MapBattle(kind));
    internal static bool Contains(ICombatState state) => KindOf(state) != null;
    internal static RoomType? KindOf(ICombatState state) => state is CombatState combat && battles.TryGetValue(combat, out var battle)
        ? battle.Kind : null;
    internal static bool TryGet(CombatRoom room, out MapBattle? battle) => battles.TryGetValue(room.CombatState, out battle);
}

[HarmonyPatch(typeof(RunManager), "CreateRoom")]
internal static class ChooseBattle
{
    [HarmonyPrefix]
    private static void Before(RunManager __instance, RoomType __0, MapPointType __1,
        ref AbstractModel? __2, out bool __state)
    {
        __state = __2 == null && __1 != MapPointType.Unassigned &&
            __0 is RoomType.Monster or RoomType.Elite or RoomType.Boss;
        if (!__state || __instance.DebugOnlyGetState() is not { } run) return;

        try
        {
            var challenge = Challenges.For(run);
            if (challenge != Challenge.None)
                __2 = Challenges.Select(challenge, run, __0)?.ToMutable();
            else if (__0 != RoomType.Boss && ModEntry.Config.ShuffleEncounters)
                __2 = Encounters.Choose(run, ModEntry.Config)?.ToMutable();
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpireShuffle] Keeping original encounter. {ex.Message}");
        }
    }

    [HarmonyPostfix]
    private static void After(bool __state, RoomType __0, AbstractRoom __result)
    {
        if (__state && __result is CombatRoom room) MapBattle.Register(room, __0);
    }
}

[HarmonyPatch(typeof(CombatRoom), nameof(CombatRoom.RoomType), MethodType.Getter)]
internal static class RoomCategory
{
    [HarmonyPostfix]
    private static void Apply(CombatRoom __instance, ref RoomType __result)
    {
        if (MapBattle.TryGet(__instance, out var battle)) __result = battle!.Kind;
    }
}

[HarmonyPatch(typeof(CombatRoom), nameof(CombatRoom.FromSerializable))]
internal static class RestoreBattle
{
    [HarmonyPostfix]
    private static void Apply(SerializableRoom __0, IRunState? __1, CombatRoom __result)
    {
        if (__0.ParentEventId != null || __1 is null ||
            __0.RoomType is not (RoomType.Monster or RoomType.Elite or RoomType.Boss)) return;
        // Only restore rooms from the map. Event-specific combats own their
        // own rules and configured rewards, even when they are nested.
        if (__1.CurrentMapPointHistoryEntry?.Rooms.FirstOrDefault()?.RoomType == RoomType.Event) return;
        MapBattle.Register(__result, __0.RoomType);
    }
}

[HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCreature))]
internal static class EnemyHealth
{
    [HarmonyPostfix]
    private static void Apply(CombatState __instance, MonsterModel __0, Creature __result)
    {
        var options = ModEntry.Config;
        if (!options.RandomHp || MapBattle.KindOf(__instance) is not RoomType kind || !__result.IsEnemy || __result.CombatId is not uint id ||
            __instance.RunState is not RunState run || run.CurrentMapCoord == null) return;
        int hp = Encounters.Hp(run, __0.Id.Entry, id, options, __instance.Encounter, kind);
        __result.SetMaxHpInternal(hp);
        __result.SetCurrentHpInternal(__result.MaxHp);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.ModifyNextEvent))]
internal static class EventSelection
{
    // Before other modifiers so quest-forced events retain priority. The
    // original caller still records the chosen event ID and creates the room.
    [HarmonyPrefix]
    private static void Before(IRunState __0, ref EventModel __1)
    {
        if (__0 is not RunState run || __1 is AncientEventModel) return;
        bool challenge = Challenges.For(run) != Challenge.None;
        if (!ModEntry.Config.ShuffleEvents && (!challenge || !Challenges.IsScriptedBattle(__1))) return;
        var candidates = ModelDb.AllEvents
            .Where(e => e.GetType().Assembly == typeof(EventModel).Assembly && e is not AncientEventModel &&
                        (!challenge || !Challenges.IsScriptedBattle(e)) && !run.VisitedEventIds.Contains(e.Id) && e.IsAllowed(run))
            .OrderBy(e => e.Id.Entry, StringComparer.Ordinal).ToArray();
        if (candidates.Length > 0) __1 = Streams.Room(run, "event").Pick(candidates);
    }
}
