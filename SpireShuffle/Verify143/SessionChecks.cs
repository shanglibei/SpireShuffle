using System.Text.Json;
using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Migrations;
using MegaCrit.Sts2.Core.Saves.Test;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

internal static class SessionChecks
{
    private static string Deck(Player p) => string.Join(",", p.Deck.Cards.Select(QualityChecks.Fingerprint));

    private static void CheckDeck(Player p, RunState run)
    {
        var cards = p.Deck.Cards;
        Check(cards.Count == p.Character.StartingDeck.Count() &&
            cards.DistinctBy(c => c.Id).Count() == cards.Count, "wrong starting size or repeats");
        Check(cards.Where(CardQuality.Supported).All(c => CardQuality.Of(c) != null), "ungraded starting card");
        Check(cards.Any(OpeningDeck.DirectAttack) && cards.Any(OpeningDeck.DirectBlock), "missing direct card");
        Check(cards.All(c => c.Owner == p && run.ContainsCard(c) && c.FloorAddedToDeck == 1 &&
            c.IsMutable && MixedCards.Standard(c)), "starting owner or card metadata");
    }

    internal static MockGodotFileIo UseMemoryStore()
    {
        var store = new MockGodotFileIo("teststorage");
        // Bypass registration of the unrelated, native controller settings
        // migrations. These are same-build JSON round trips (schema 21).
        var migrations = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MigrationManager));
        AccessTools.Field(typeof(MigrationManager), "_latestVersions").SetValue(migrations,
            new Dictionary<Type, int> { [typeof(SerializableRun)] = 21 });
        AccessTools.Field(typeof(SaveManager), "_saveStore").SetValue(SaveManager.Instance, store);
        AccessTools.Field(typeof(SaveManager), "_migrationManager").SetValue(SaveManager.Instance, migrations);
        return store;
    }

    public static async Task RoundTrip()
    {
        var mgr = RunManager.Instance;
        var store = UseMemoryStore();
        int checks = 0;
        var codec = JsonSerializationUtility.GetTypeInfo<SerializableRun>();
        foreach (var character in ModelDb.AllCharacters)
        foreach (string seed in new[] { "ALLBOSS", "ALLELITE", "QUQUQU", "QUQUQU2", "SAMESEED" })
        {
            var player = Player.CreateForNewRun(character, UnlockState.all, 1);
            var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToArray(),
                [], GameMode.Standard, true, 0, SeedHelper.CanonicalizeSeed(seed));
            var before = player.Deck.Cards.ToArray();
            mgr.SetUpNewSingleplayer(run, false);
            mgr.Launch();
            await mgr.GenerateMap();
            CheckDeck(player, run);
            Check(before.All(c => !run.ContainsCard(c)), "old starters still registered");
            var point = run.Map.GetPointsInRow(1).First();
            run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, run.Act.Ancient.Id);
            run.AddVisitedMapCoord(point.coord);
            var save = mgr.ToSave(null);
            var data = JsonSerializer.Deserialize(JsonSerializer.Serialize(save, codec), codec)!;
            Check(save.StartTime > 0 && save.StartTime == data.StartTime, "saved session start");
            var room = BattleChecks.CreateRoom(RoomType.Monster, MapPointType.Monster);
            int[] hp = BattleChecks.Spawn(room, run).Select(a => a.CurrentHp).ToArray();
            var deck = Deck(player);
            Check(RunHealth.Vary(run, "proof") == "proof/run/" + save.StartTime, "new run salt");
            mgr.CleanUp();

            var restored = RunState.FromSerializable(data);
            await mgr.SetUpSavedSingleplayer(restored, data);
            mgr.Launch();
            await mgr.GenerateMap();
            Check(restored.Map.GetRowCount() == run.Map.GetRowCount() && restored.Act.BossEncounter.Id == run.Act.BossEncounter.Id,
                "map changed on load");
            CheckDeck(restored.Players[0], restored);
            Check(Deck(restored.Players[0]) == deck && RunHealth.Vary(restored, "proof") == "proof/run/" + save.StartTime, "deck or timestamp after load");
            var copy = BattleChecks.CreateRoom(RoomType.Monster, MapPointType.Monster);
            var savedHp = BattleChecks.Spawn(copy, restored).Select(a => a.CurrentHp).ToArray();
            Check(room.Encounter.Id == copy.Encounter.Id && savedHp.SequenceEqual(hp), "reloaded fight changed");
            ++checks;
            Console.WriteLine($"RESTORE {character.Id.Entry} {seed} deck={player.Deck.Cards.Count} hp={string.Join('+', hp)}");
            mgr.CleanUp();
        }
        int high = 0;
        foreach (var character in ModelDb.AllCharacters)
        {
            var player = Player.CreateForNewRun(character, UnlockState.all, 1);
            var starters = player.Relics.Select(r => r.Id).ToArray();
            var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToArray(),
                [], GameMode.Standard, true, 10, "A10CARDS");
            mgr.SetUpNewSingleplayer(run, false);
            mgr.Launch();
            var deck = player.Deck.Cards;
            Check(deck.Count == character.StartingDeck.Count() + 1 &&
                deck.OfType<MegaCrit.Sts2.Core.Models.Cards.AscendersBane>().Count() == 1 &&
                deck.Any(OpeningDeck.DirectAttack) && deck.Any(OpeningDeck.DirectBlock) &&
                starters.SequenceEqual(player.Relics.Select(r => r.Id)), "ascension curse or starting relic");
            mgr.CleanUp();
            ++high;
        }
        int custom = 0;
        foreach (var mod in ModelDb.All.OfType<ModifierModel>().Where(m => m.ClearsPlayerDeck))
        {
            var player = Player.CreateForNewRun<MegaCrit.Sts2.Core.Models.Characters.Ironclad>(UnlockState.all, 1);
            var run = RunState.CreateForTest([player], modifiers: [mod.ToMutable()], seed:"DRAFTTEST");
            var old = player.Deck.Cards.ToArray();
            OpeningDeck.Apply(run);
            Check(old.SequenceEqual(player.Deck.Cards), "overrode custom deck");
            ++custom;
        }
        Check(custom >= 3, "missing custom deck tests");
        Console.WriteLine($"SAVE PASS completeRuns={checks} ascension10={high} customDeckModes={custom} storageWrites={store.Calls.Count(c => c.Method == "WriteFile")}");
    }

    public static void RangeAndDecks()
    {
        var settings = Options.Parse(["WeightedHp=false"]);
        var locked = Options.Parse(["FreshHpEachRun=false"]);
        var sample = NewRun("ALLB0SS");
        var many = NewRun("ALLEL1TE", 2);
        sample.AddVisitedMapCoord(new MapCoord(2, 1));
        many.AddVisitedMapCoord(new MapCoord(2, 1));
        const string ordinary = "WRIGGLER";
        int frozen = Encounters.Hp(sample, ordinary, 1, locked, null);
        int multi = Encounters.Hp(many, "TEST", 7, settings, null);
        var observed = new HashSet<int>();
        var deckPools = new HashSet<ModelId>();
        var tests = 0;
        for (int i = 0; i < 16000; ++i)
        {
            RunHealth.Remember(sample, 1750000000L + i);
            RunHealth.Remember(many, 1750000000L + i);
            var value = Encounters.Hp(sample, ordinary, 1, settings, null);
            Check(value is >= 1 and <= 999 && value == Encounters.Hp(sample, ordinary, 1, settings, null), "bad hp roll");
            Check(Encounters.Hp(sample, ordinary, 1, locked, null) == frozen &&
                  Encounters.Hp(many, "TEST", 7, settings, null) == multi, "fixed seed mismatch");
            observed.Add(value);
        }
        Check(observed.Count == 999, "not every HP value is reachable");
        var rng = new MegaCrit.Sts2.Core.Random.Rng(110UL, "health-check");
        int[][] expected = [[30,40,20,7,2,1], [15,25,20,20,7,3], [5,15,25,30,15,10]];
        var weighted = new Options();
        var clipped = Options.Parse(["MinHp=29", "Act1MaxHp=31", "Act2MaxHp=29", "Act3MaxHp=999"]);
        for (int act = 0; act < 3; ++act)
        {
            var counts = new int[6];
            const int n = 120000;
            for (int i = 0; i < n; ++i)
            {
                int value = Encounters.RollHealth(rng, act, weighted.WeightedHp, weighted.MinHp, weighted.HpCap(act));
                Check(value is >= 1 and <= 999, "weighted hp range");
                ++counts[value switch { <= 30 => 0, <= 80 => 1, <= 150 => 2, <= 300 => 3, <= 500 => 4, _ => 5 }];
            }
            for (int j = 0; j < counts.Length; ++j)
                Check(Math.Abs((double)counts[j] / n - (double)expected[act][j] / expected[act].Sum()) < .006,
                    "hp distribution " + string.Join(",", counts));
            var reachable = Enumerable.Range(0, 1000).Select(_ =>
                Encounters.RollHealth(rng, act, clipped.WeightedHp, clipped.MinHp, clipped.HpCap(act))).ToHashSet();
            Check(act switch { 0 => reachable.SetEquals([29, 30, 31]), 1 => reachable.SetEquals([29]),
                _ => reachable.All(x => x is >= 29 and <= 999) }, "hp clipping");
            Console.WriteLine($"WEIGHTED HP PASS act={act+1} n={n} buckets={string.Join(",",counts)}");
        }
        foreach (var character in ModelDb.AllCharacters)
        {
            var draws = new HashSet<string>();
            for (int i = 0; i < 32; ++i)
            {
                var player = Player.CreateForNewRun(character, i % 2 == 0 ? UnlockState.all : UnlockState.none, 1);
                var run = RunState.CreateForTest([player], seed:"ALLB0SS");
                RunHealth.Remember(run, 1750000000L + i);
                var specific = new RelicModel[] {
                    ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.NeowsTalisman>(),
                    ModelDb.Relic<MegaCrit.Sts2.Core.Models.Relics.LeafyPoultice>()
                };
                Check(specific.All(r => r.IsAllowedAtNeow(player)), "basic deck option suppressed");
                OpeningDeck.Apply(run);
                Check(specific.All(r => !r.IsAllowedAtNeow(player) && !Relics.Eligible(r, player)), "empty Neow effect offered");
                CheckDeck(player, run);
                draws.Add(Deck(player));
                foreach (var c in player.Deck.Cards) deckPools.Add(c.Pool.Id);
                ++tests;
            }
            Check(draws.Count == 32, "opening deck failed to vary " + character.Id);
        }
        Check(deckPools.Count == 7, "missing deck pools");
        Console.WriteLine($"RANGE PASS sampled=16000 distinct={observed.Count} min={observed.Min()} max={observed.Max()} decks={tests} pools={deckPools.Count}");
    }
}
