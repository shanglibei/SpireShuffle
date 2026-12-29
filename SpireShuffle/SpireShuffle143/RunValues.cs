using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

// A single root seed for the run. Host start time survives a rejoin or save.
// This stream never consumes game RNG, and opening a card view cannot advance it.
internal static class RunValues
{
    internal const int Min = 10, Max = 1000;
    internal static int Percent(Rng rng) => rng.NextInt(Min, Max + 1);

    // Draw percentages uniformly, including both endpoints. Round once at
    // the boundary where the game expects an integer. Keep real zeros free.
    internal static int Scale(decimal amount, int percent) => amount == 0 ? 0 :
        Math.Sign(amount) * (int)Math.Clamp(decimal.Round(Math.Abs(amount) * percent / 100m,
            0, MidpointRounding.AwayFromZero), 1m, int.MaxValue);

    internal static int Rate(int seed, string key, bool legacy = false)
    {
        if (seed <= 1) return 100;
        var rng = new Rng((uint)seed, "number/" + key);
        return legacy ? rng.NextInt(50, 201) : Percent(rng);
    }
    private sealed record RunSeed(int Seed);
    private sealed class Counts
    {
        internal readonly Dictionary<string,int> ByKind = new(StringComparer.Ordinal);
        internal int Take(string key)
        {
            int index = ByKind.GetValueOrDefault(key);
            ByKind[key] = index + 1;
            return index;
        }
    }

    private static readonly ConditionalWeakTable<IRunState,RunSeed> seeds = new();
    private static readonly ConditionalWeakTable<Player,Counts> generated = new();
    private static readonly ConditionalWeakTable<CombatState,Counts> inCombat = new();

    internal static void Start(IRunState run) => seeds.AddOrUpdate(run, Generate(run));
    private static RunSeed Generate(IRunState run) =>
        new(new Rng(run.Rng.Seed, RunHealth.Vary(run, "SpireShuffle.v2/card-values")).NextInt(2, QualityRoll.Maximum + 1));

    internal static int For(IRunState run) => seeds.GetValue(run, Generate).Seed;

    internal static int New(IRunState run, Player player, CardModel card, string? source = null, CombatState? combat = null)
    {
        if (!ModEntry.Config.RandomCardValues) return 1;
        int slot = run.GetPlayerSlotIndex(player);
        string owner = FormattableString.Invariant($"{slot}/{player.Character.Id.Entry}/{card.Id.Entry}");
        // A stable slot identifies a starting card or an explicitly paired
        // preview. Other arrivals need independent numbers even for like cards
        // created in a single call. Scope counters to player, room and kind.
        if (source == null)
        {
            var key = combat != null ? "combat/" + owner : "offer/" + owner;
            if (combat == null)
            {
                var rng = player.PlayerRng;
                key += FormattableString.Invariant($"/{rng.Rewards.ToSerializable().counter}/{rng.Shops.ToSerializable().counter}/{rng.Transformations.ToSerializable().counter}");
            }
            var counts = combat == null ? generated.GetOrCreateValue(player) : inCombat.GetOrCreateValue(combat);
            string kind = FormattableString.Invariant($"{run.CurrentActIndex}/{run.CurrentMapCoord?.col}/{run.CurrentMapCoord?.row}/{run.CurrentRoomCount}/{key}");
            source = FormattableString.Invariant($"{kind}/{counts.Take(kind)}");
        }
        else
            source = FormattableString.Invariant($"pinned/{run.CurrentActIndex}/{run.CurrentMapCoord?.col}/{run.CurrentMapCoord?.row}/{owner}/{source}");
        return new Rng((uint)For(run), source).NextInt(2, QualityRoll.Maximum + 1);
    }
}

[HarmonyPatch(typeof(CombatState), nameof(CombatState.CreateCard), [typeof(CardModel), typeof(Player)])]
internal static class CombatValues
{
    [HarmonyPostfix]
    private static void After(CombatState __instance, Player __1, CardModel __result)
    {
        if (__instance.RunState is RunState run && run.CurrentMapCoord != null)
            CardQuality.Preview(run, __1, __result, combat: __instance);
    }
}
