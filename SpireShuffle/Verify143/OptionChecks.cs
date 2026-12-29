using HarmonyLib;
using StrikeIronclad = MegaCrit.Sts2.Core.Models.Cards.StrikeIronclad;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

internal static class OptionChecks
{
    private sealed class StorageFixture
    {
        public static StorageFixture For(string id) => id == "SpireShuffle" ? new() : throw new ArgumentException();
        public bool ModFolderFileExists(string path) => path == "SpireShuffle.cfg";
        public string ReadModFolderText(string path) => path == "SpireShuffle.cfg" ?
            "\uFEFFBossPercent=66\r\nFreshDeckEachRun=false\r\n# ignored" : throw new ArgumentException();
    }

    public static void Test()
    {
        Check(Options.LoadFromStorage(null) == null &&
            Options.LoadFromStorage(typeof(StorageFixture)) is { BossPercent: 66, FreshDeckEachRun: false },
            "optional ModStorage config");
        var defaults = new Options();
        Check(Options.Parse(File.ReadLines(Path.Combine(Path.GetDirectoryName(typeof(SpireShuffle.ModEntry).Assembly.Location)!, "SpireShuffle.cfg"))) == defaults,
            "distributed cfg disagrees with built-in settings");
        string main = LobbySettings.Label(defaults);
        foreach (var setting in new[] { "CardEffects", "AnimateCardEffects", "ShowQualityReveal", "RevealSounds" })
        {
            var local = Options.Parse([setting + "=false"]);
            Check(new[] { local.CardEffects, local.AnimateCardEffects, local.ShowQualityReveal, local.RevealSounds }.Count(x => !x) == 1 &&
                LobbySettings.Label(local) == main,
                "local frame settings affect lobby");
        }
        var quiet = Options.Parse(["RevealSounds=false"]);
        var half = Options.Parse(["RevealVolume=50"]);
        Check(Options.Parse(["RevealVolume=-1"]).RevealVolume == 0 &&
            Options.Parse(["RevealVolume=999"]).RevealVolume == 100 && LobbySettings.Label(half) == main,
            "reveal volume range or lobby");
        Check(RevealAudio.Gain(defaults, .5f, .5f) == .0625f && RevealAudio.Gain(half, 1, 1) == .5f &&
            RevealAudio.Gain(quiet, 1, 1) == 0 && RevealAudio.Gain(defaults, 0, 1) == 0 &&
            RevealAudio.Gain(defaults, 1, 0) == 0 && RevealAudio.Gain(defaults, 1, float.NaN) == 0 &&
            RevealAudio.Gain(Options.Parse(["RevealVolume=0"]), 1, 1) == 0 &&
            QualityReveal.Enabled(quiet), "reveal gain or muted animation");
        var options = typeof(Options).GetProperties();
        foreach (var property in options)
        {
            string setting = property.GetValue(defaults) is int value ? (value > 1 ? value - 1 : value + 1).ToString() : "false";
            var other = Options.Parse([$"{property.Name}={setting}"]);
            Check(main != LobbySettings.Label(other), "ignored network option " + property.Name);
        }
        Check(Options.Parse(["BossPercent=no", "# test", "MixEDCards=bad", "sHuFfleShops = true # inline"]) == defaults, "bad settings defaults");
        var clamped = Options.Parse(["BossPercent = 98", "ElitePercent=90", "MinHp=12000", "MinGold=-3", "MaxGold=0"]);
        Check(clamped.ElitePercent == 2 && clamped.MinHp == 999 && clamped.Act1MaxHp == 999 &&
            clamped.MinGold == 1 && clamped.MaxGold == 1, "clamp settings");
        var bossHp = Options.Parse(["BossMaxHp=9000", "Act1BossMinHp=9000", "Act2BossMinHp=0", "Act3BossMinHp=1234"]);
        Check(bossHp is { BossMaxHp: 1500, Act1BossMinHp: 1500, Act2BossMinHp: 1, Act3BossMinHp: 1234 } &&
            Options.Parse(["BossMaxHp=0"]).BossMaxHp == 1, "clamp boss health settings");

        var advertised = new PeerVersionInfo { version = Program.GameVersion, idDatabaseHash = 123,
            gameplayAffectingMods = ["SpireShuffle-1.4.3"] };
        LobbySettings.After(ref advertised);
        var writer = new PacketWriter();
        advertised.Serialize(writer);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        var net = new PeerVersionInfo();
        Check(net.TryDeserialize(reader) && net.idDatabaseHash == 123 && net.version == advertised.version &&
            net.gameplayAffectingMods!.SequenceEqual(["SpireShuffle-1.4.3" + main]) &&
            reader.BitPosition == writer.BitPosition, "version packet");
        var set = AccessTools.PropertySetter(typeof(SpireShuffle.ModEntry), "Config");
        var previous = SpireShuffle.ModEntry.Config;
        try
        {
            var fixedRolls = Options.Parse(["BossPercent=100", "MinHp=20", "Act1MaxHp=20", "Act1BossMinHp=1500",
                "BonusRelicPercent=0", "MinGold=72", "MaxGold=72"]);
            set.Invoke(null, [fixedRolls]);
            var (p, room) = ClaimChecks.Start("FIXED");
            Check(room.Encounter.RoomType == RoomType.Boss, "100 percent bosses");
            var run = (RunState)p.RunState;
            Check(BattleChecks.Spawn(room, run).All(e => e.MaxHp == 20), "boss rolled on the route ignored ordinary HP limits");
            var rewards = LootChecks.Generate(p, room);
            Check(!rewards.Rewards.OfType<RelicReward>().Any() &&
                  rewards.Rewards.OfType<GoldReward>().Single().Amount == 72, "cash and drop caps");
            var segments = new CombatRoom(ModelDb.Encounter<DecimillipedeElite>().ToMutable(), run);
            MapBattle.Register(segments, RoomType.Monster);
            var actors = BattleChecks.Spawn(segments, run);
            foreach (var e in actors)
            {
                e.Monster!.AfterAddedToRoom().GetAwaiter().GetResult();
                Check(e.MaxHp == 20 && e.CurrentHp == 20, "segment lost HP roll");
            }
            var hatchling = segments.CombatState.CreateCreature(ModelDb.Monster<ToughEgg>().ToMutable(), CombatSide.Enemy, null);
            CreatureCmd.SetMaxAndCurrentHp(hatchling, 47m).GetAwaiter().GetResult();
            Check(hatchling.CurrentHp == 20 && hatchling.MaxHp == 20, "hatch HP lost");
            var script = new CombatRoom(ModelDb.Encounter<BattlewornDummyEventV1Encounter>().ToMutable(), run);
            var dummy = script.CombatState.CreateCreature(ModelDb.Monster<BattleFriendV1>().ToMutable(), CombatSide.Enemy, null);
            Check(dummy.CurrentHp == ModelDb.Monster<BattleFriendV1>().MinInitialHp, "event target health corrupted");

            set.Invoke(null, [Options.Parse(["MixedCards=false", "ShuffleEncounters=false", "RandomHp=false",
                "CardQuality=false", "WeightedHp=false", "RandomEnergy=false", "RandomEnemyAttack=false",
                "ShuffleActBosses=false", "ShuffleStartingDeck=false", "ShuffleShops=false", "MixedPotions=false", "ShuffleRelics=false"])]);
            var (plain, original) = ClaimChecks.Start("DISABLED");
            Check(original.Encounter.RoomType == RoomType.Monster, "disabled battles");
            var plainDeck = plain.Deck.Cards.ToList();
            OpeningDeck.Apply((RunState)plain.RunState);
            Check(plainDeck.SequenceEqual(plain.Deck.Cards) && plainDeck.All(c => CardQuality.Of(c) == null), "disabled starting deck changed");
            set.Invoke(null, [Options.Parse(["FreshDeckEachRun=false"])]);
            (string TypesAndTickets, string WithValues, string Seeds) FixedDeck(long start)
            {
                var same = NewRun("SAMEFROZEN");
                RunHealth.Remember(same, start);
                OpeningDeck.Apply(same);
                var cards = same.Players[0].Deck.Cards;
                return (string.Join(",", cards.Select(c => $"{c.Id}:{CardQuality.Of(c)?.Ticket}")),
                    string.Join(",", cards.Select(QualityChecks.Fingerprint)),
                    string.Join(",", cards.Select(c => CardQuality.State(c)?.ValueSeed)));
            }
            var first = FixedDeck(1750000000);
            var second = FixedDeck(1750000888);
            Check(first.TypesAndTickets == second.TypesAndTickets && first.Seeds != second.Seeds &&
                  first.WithValues != second.WithValues && first == FixedDeck(1750000000),
                "fixed opening cards/tiers should use fresh, restorable numerical seeds");
            set.Invoke(null, [Options.Parse(["FreshDeckEachRun=false","RandomCardValues=false"])]);
            Check(FixedDeck(1750000000) == FixedDeck(1750000888), "fully fixed opening deck changed");
            set.Invoke(null, [Options.Parse(["CardQuality=false"])]);
            var valuesOnly = ClaimChecks.Start("VALUEONLY").Item1;
            var seenValues = ((RunState)valuesOnly.RunState).CreateCard<StrikeIronclad>(valuesOnly);
            Check(CardQuality.State(seenValues) is { Graded: false, ValueSeed: > 1 }, "values-only preview missing");
            CardPileCmd.Add(seenValues, PileType.Deck).GetAwaiter().GetResult();
            Check(CardQuality.State(seenValues) is { Graded: false, ValueSeed: > 1 } &&
                QualityBenefits.For(seenValues) == default, "values-only added a tier");
            set.Invoke(null, [Options.Parse(["CardQuality=false","RandomCardValues=false"])]);
            var traditional = ClaimChecks.Start("VANILLAVALUE").Item1;
            var traditionalCard = ((RunState)traditional.RunState).CreateCard<StrikeIronclad>(traditional);
            CardPileCmd.Add(traditionalCard, PileType.Deck).GetAwaiter().GetResult();
            Check(CardQuality.State(traditionalCard) == null &&
                QualityChecks.Fingerprint(traditionalCard) == QualityChecks.Fingerprint(ModelDb.Card<StrikeIronclad>().ToMutable()),
                "both roll settings disabled");
            set.Invoke(null, [Options.Parse(new[] {"MixedCards=false","ShuffleEncounters=false","RandomHp=false"})]);
            var stock = CardCreationOptions.ForRoom(plain, RoomType.Monster);
            Check(stock.CardPools.Single().Id == plain.Character.CardPool.Id &&
                stock.RarityOdds == CardRarityOddsType.RegularEncounter, "disabled mixed cards");
            var vanilla = new CombatRoom(ModelDb.Encounter<PhrogParasiteElite>().ToMutable(), plain.RunState);
            MapBattle.Register(vanilla, RoomType.Monster);
            var unmodified = vanilla.CombatState.CreateCreature(ModelDb.Monster<PhrogParasite>().ToMutable(), CombatSide.Enemy, null);
            Check(unmodified.MaxHp is >= 61 and <= 68, "HP switch failed");
            set.Invoke(null, [Options.Parse(["RandomHp=false", "SkulkingColonyMaxHp=1",
                "ExoskeletonMaxHp=1", "Act1BossMinHp=999"])]);
            var stockBoss = new CombatRoom(ModelDb.Encounter<AeonglassBoss>().ToMutable(), plain.RunState);
            MapBattle.Register(stockBoss, RoomType.Monster);
            foreach (var model in new MonsterModel[] { ModelDb.Monster<SkulkingColony>(),
                ModelDb.Monster<Exoskeleton>(), ModelDb.Monster<Aeonglass>() })
            {
                var actor = stockBoss.CombatState.CreateCreature(model.ToMutable(), CombatSide.Enemy, null);
                Check(actor.MaxHp >= model.MinInitialHp && actor.MaxHp <= model.MaxInitialHp,
                    $"HP overrides active with RandomHp=false for {model.Id}");
            }
        }
        finally { set.Invoke(null, [previous]); }
        Console.WriteLine($"OPTIONS PASS fields={options.Length} handshake=1 caps=1 transformations=2 dummy=1 disabled=1");
    }

    public static void Cards()
    {
        var (owner, _) = ClaimChecks.Start("EXTRACARDS");
        var reward = new CardReward(CardCreationOptions.ForRoom(owner, RoomType.Monster), 3, owner);
        var save = reward.ToSerializable();
        var writer = new PacketWriter();
        save.Serialize(writer);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        var decoded = new SerializableReward();
        decoded.Deserialize(reader);
        var loaded = (CardReward)Reward.FromSerializable(decoded, owner);
        loaded.Populate();
        Check(decoded.CardPoolIds.Count == 7 && loaded.Cards.Count() == 3 &&
            loaded.Cards.All(MixedCards.Standard) && reader.BitPosition == writer.BitPosition, "extra card reward packet");

        bool mixedFirst = false;
        var foreign = new HashSet<ModelId>();
        for (int i = 0; i < 6; ++i)
        {
            var player = Player.CreateForNewRun<Ironclad>(UnlockState.none, 1);
            var run = RunState.CreateForTest([player], seed:"NEWGAME" + i);
            BattleChecks.Connect(run);
            run.Map = Hook.ModifyGeneratedMap(run, StandardActMap.CreateFor(run, false), 0);
            run.AddVisitedMapCoord(run.Map.GetPointsInRow(1).First().coord);
            var room = BattleChecks.CreateRoom(RoomType.Monster, MapPointType.Monster);
            run.PushRoom(room);
            run.AppendToMapPointHistory(MapPointType.Monster, RoomType.Monster, room.ModelId);
            var cards = LootChecks.Generate(player, room).Rewards.OfType<CardReward>().Single().Cards;
            foreach (var c in cards)
            {
                if (c.Pool.Id == player.Character.CardPool.Id) continue;
                mixedFirst = true;
                foreign.Add(c.Pool.Id);
            }
        }
        Check(mixedFirst, "tutorial did not shuffle");
        var blitz = RunState.CreateForTest([Player.CreateForNewRun<Ironclad>(UnlockState.all, 1)], gameMode: GameMode.Blitz, seed: "EXTRA");
        BattleChecks.Connect(blitz);
        var p = blitz.Players[0];
        var opt = CardCreationOptions.ForNonCombatWithUniformOdds([p.Character.CardPool], c => c.Rarity == CardRarity.Uncommon)
            .WithFlags(CardCreationFlags.NoUpgradeRoll | CardCreationFlags.IsFromCombat);
        var altered = Hook.ModifyCardRewardCreationOptions(blitz, p, opt);
        Check(altered.CardPools.Count == 7 && altered.GetPossibleCards(p).All(c=>c.Rarity==CardRarity.Uncommon), "Blitz rarity");
        Console.WriteLine($"CARDS PASS rewardPacket=1 tutorialForeignPools={foreign.Count} blitzPools={altered.CardPools.Count}");
    }
}
