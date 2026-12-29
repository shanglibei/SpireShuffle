using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Achievements;
using MegaCrit.Sts2.Core.Assets;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Creatures;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Helpers;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Unlocks;
using MegaCrit.Sts2.Core.ValueProps;
using SpireShuffle;
using static Program;

internal static class Lifecycle
{
    private static bool Done(ref Task __result) { __result = Task.CompletedTask; return false; }
    private static bool Skip() => false;
    private static bool Seen(ref bool __result) { __result = true; return false; }
    private static bool Version(ref PeerVersionInfo __result)
    {
        __result = new PeerVersionInfo
        {
            version = Program.GameVersion,
            gameplayAffectingMods = MegaCrit.Sts2.Core.Modding.ModManager.GetGameplayRelevantModNameList()
        };
        return false;
    }

    // The managed test host has no native Godot time singleton. Remove
    // only the two animation-clock reads, leaving the card effect intact.
    private static IEnumerable<CodeInstruction> NoAnimationClock(IEnumerable<CodeInstruction> source)
    {
        foreach (var instruction in source)
        {
            if (instruction.operand is System.Reflection.MethodInfo m &&
                m.DeclaringType == typeof(Godot.Time) && m.Name == "GetTicksMsec")
            {
                instruction.opcode = System.Reflection.Emit.OpCodes.Ldc_I8;
                instruction.operand = 0L;
            }
            yield return instruction;
        }
    }

    private static void InstallFixtures(Harmony shim)
    {
        // No native engine, user profile, replays, Steam, achievements or disk saves.
        void Stub(Type type, string method, string replacement = nameof(Skip)) =>
            shim.Patch(AccessTools.Method(type, method), prefix: new HarmonyMethod(typeof(Lifecycle), replacement));
        // The two arm callbacks in this build exclusively play audio/VFX.
        Stub(typeof(Crusher), nameof(Crusher.BeforeDeath), nameof(Done));
        Stub(typeof(Rocket), nameof(Rocket.BeforeDeath), nameof(Done));
        // Its private death listener only changes a Spine animation.
        shim.Patch(AccessTools.DeclaredMethod(typeof(SoulNexus), "AfterDeath", [typeof(MegaCrit.Sts2.Core.Entities.Creatures.Creature)]),
            prefix: new HarmonyMethod(typeof(Lifecycle), nameof(Skip)));
        Stub(typeof(TalkCmd), nameof(TalkCmd.Play));
        Stub(typeof(MegaCrit.Sts2.Core.Nodes.Screens.Bestiary.NBestiary), "get_Instance");
        Stub(typeof(MegaCrit.Sts2.Core.Nodes.HoverTips.NHoverTipSet), "Clear");
        Stub(typeof(PeerVersionInfo), nameof(PeerVersionInfo.LocalDefault), nameof(Version));
        Stub(typeof(SaveManager), nameof(SaveManager.SeenFtue), nameof(Seen));
        Stub(typeof(SaveManager), nameof(SaveManager.SaveRun), nameof(Done));
        Stub(typeof(SaveManager), nameof(SaveManager.UpdateProgressAfterCombatWon));
        Stub(typeof(SaveManager), nameof(SaveManager.SaveProgressFile));
        Stub(typeof(SaveManager), nameof(SaveManager.SaveSettings));
        Stub(typeof(RunManager), nameof(RunManager.WriteReplay));
        Stub(typeof(PreloadManager), nameof(PreloadManager.LoadRoomCombatAssets), nameof(Done));
        Stub(typeof(AchievementsHelper), nameof(AchievementsHelper.CheckForDefeatedAllEnemiesAchievement));
        Stub(typeof(AchievementsHelper), nameof(AchievementsHelper.AfterBossDefeated));
    }

    private static string exercise = "";
    public static void Run(Harmony shim, string[] seeds)
    {
        InstallFixtures(shim);
        bool patchedPlay = false;
        foreach (string seed in seeds)
        {
            if (seed is "played-cards" or "status-cards" or "benefit-cards")
            {
                var wrapper = AccessTools.AsyncMoveNext(AccessTools.Method(typeof(CardModel), nameof(CardModel.OnPlayWrapper)));
                if (!patchedPlay) shim.Patch(wrapper, transpiler:new HarmonyMethod(typeof(Lifecycle), nameof(NoAnimationClock)));
                patchedPlay = true;
                exercise = seed;
                var previous = ModEntry.Config;
                var setter = AccessTools.PropertySetter(typeof(ModEntry), "Config");
                try
                {
                    setter.Invoke(null, [Options.Parse(["ShuffleStartingDeck=false", "MinHp=999"])]);
                    Play("QUQUQU", checkCards: true).WaitAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult();
                }
                finally { setter.Invoke(null, [previous]); }
                continue;
            }
            if (seed == "coop")
            {
                MultiplayerChecks.Run(shim).WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                continue;
            }
            if (seed == "save")
            {
                SessionChecks.RoundTrip().WaitAsync(TimeSpan.FromSeconds(20)).GetAwaiter().GetResult();
                continue;
            }
            if (seed == "groups")
            {
                var cases = FindGroups();
                CheckHealthExtremes(cases);
                foreach (var (name, input) in cases)
                {
                    Console.WriteLine($"GROUP {input.Seed} {input.Column} {name}");
                    Play(input.Seed, input.Column, false, name).WaitAsync(TimeSpan.FromSeconds(14)).GetAwaiter().GetResult();
                }
                Console.WriteLine($"GROUPS PASS victories={cases.Count}");
                continue;
            }
            var parts = seed.Split(',');
            bool end = parts[0] == "finales";
            Play(end ? parts[1] : parts[0], !end && parts.Length > 1 ? int.Parse(parts[1]) : null, end)
                .WaitAsync(TimeSpan.FromSeconds(25)).GetAwaiter().GetResult();
        }
    }

    // Exercise damage caps and Test Subject revivals through the native turn loop.
    private static void CheckHealthExtremes(Dictionary<string,(string Seed,int Column)> cases)
    {
        var previous = ModEntry.Config;
        var setter = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        try
        {
            foreach (string name in new[] { "SKULKING_COLONY_ELITE", "EXOSKELETONS_NORMAL", "TEST_SUBJECT_BOSS" })
            {
                var input = cases[name];
                var options = name == "TEST_SUBJECT_BOSS"
                    ? Options.Parse(["MinHp=123", "Act1MaxHp=123", "Act1BossMinHp=1500"])
                    : Options.Parse(["MinHp=999"]);
                setter.Invoke(null, [options]);
                Play(input.Seed, input.Column, expected: name).WaitAsync(TimeSpan.FromSeconds(14)).GetAwaiter().GetResult();
            }
            setter.Invoke(null, [Options.Parse(["Act1BossMinHp=1500", "Act1MaxHp=123"])]);
            Play("HPBOSSFORM", actBoss: ModelDb.Encounter<TestSubjectBoss>())
                .WaitAsync(TimeSpan.FromSeconds(14)).GetAwaiter().GetResult();
        }
        finally { setter.Invoke(null, [previous]); }
        Console.WriteLine("HP EXTREMES PASS colony=60 exoskeleton=27 testSubjectRoute=123 testSubjectFinale=1500");
    }

    private static Dictionary<string,(string Seed,int Column)> FindGroups()
    {
        var found = new Dictionary<string,(string Seed, int Column)>();
        for (int i = 0; i < 1200 && found.Count < 80; ++i)
        {
            string seed = $"GRP{i}";
            var sample = NewRun(seed);
            var map = StandardActMap.CreateFor(sample, false);
            foreach (var point in map.GetPointsInRow(1))
            {
                sample.AddVisitedMapCoord(point.coord);
                var encounter = Encounters.Choose(sample, SpireShuffle.ModEntry.Config)!;
                found.TryAdd(encounter.Id.Entry, (seed, point.coord.col));
            }
        }
        Check(found.Count == 80, "missing random group");
        return found;
    }

    private static async Task EndTurn(Player player, CombatManager combat)
    {
        var next = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnTurn(CombatState state)
        {
            if (state.CurrentSide == CombatSide.Player) next.TrySetResult();
        }
        combat.TurnStarted += OnTurn;
        try
        {
            var loop = (Task)AccessTools.PropertyGetter(typeof(CombatManager), "DebugOnlyCurrentTurnLoopTask").Invoke(combat, null)!;
            PlayerCmd.EndTurn(player, false);
            await (await Task.WhenAny(loop, next.Task).WaitAsync(TimeSpan.FromSeconds(5)));
        }
        finally { combat.TurnStarted -= OnTurn; }
    }

    private static async Task Play(string raw, int? col = null, bool finales = false, string? expected = null,
        bool checkCards = false, EncounterModel? actBoss = null)
    {
        var mgr = RunManager.Instance;
        var combat = CombatManager.Instance;
        LocalContext.NetId = 1;
        var service = (NetSingleplayerGameService)RuntimeHelpers.GetUninitializedObject(typeof(NetSingleplayerGameService));
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var run = RunState.CreateForNewRun([player], ActModel.GetDefaultList().Select(a => a.ToMutable()).ToArray(),
            [], GameMode.Standard, true, finales ? 10 : 0, SeedHelper.CanonicalizeSeed(raw));
        Console.WriteLine($"LIFE setup {raw}");
        mgr.SetUpTest(run, service, shouldSave: false);
        mgr.GenerateRooms();
        if (actBoss != null) run.Act.SetBossEncounter(actBoss);
        await mgr.GenerateMap();
        if (actBoss != null) await Fight(run, raw, run.Map.BossMapPoint, actBoss.Id.Entry);
        else if (finales)
        {
            for (int i = 0; i < 3; ++i)
            {
                if (i > 0) await mgr.EnterNextAct();
                Check(run.CurrentActIndex == i, "act transition");
                await Fight(run, raw, run.Map.BossMapPoint, null);
                if (i == 2) await Fight(run, raw, run.Map.SecondBossMapPoint!, null);
            }
            Console.WriteLine($"FINALES PASS seed={raw} bossBattles=4 transitions=2");
        }
        else
        {
            var p = run.Map.GetPointsInRow(1).First(x => col == null || x.coord.col == col);
            run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
            run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, run.Act.Ancient.Id);
            await Fight(run, raw, p, expected, checkCards);
        }
        mgr.CleanUp();
    }

    private static async Task CheckPlayedCards(Player player, CombatRoom room)
    {
        var state = player.PlayerCombatState!;
        var enemy = room.CombatState.HittableEnemies.Single();
        Check(state.Energy == TurnEnergy.BaseFor(player, 1) && state.Energy is >= 1 and <= 30 &&
            TurnEnergy.NextTurn(state) == 2, "native first-turn energy grant");
        var deck = player.Deck.Cards.Select(c => CardQuality.Of(c)!.Ticket).ToHashSet();
        Check(state.Hand.Cards.Count > 0 && state.Hand.Cards.All(c => CardQuality.Of(c) is { } q && deck.Contains(q.Ticket)),
            "opening hand lost quality");
        var preview = TurnEnergy.BaseFor(player, 2);
        var context = new ThrowingPlayerChoiceContext();
        async Task<T> Hand<T>(int ticket) where T : CardModel
        {
            var card = room.CombatState.CreateCard<T>(player);
            CardQuality.Apply(card, ticket);
            await CardPileCmd.Add(card, PileType.Hand, skipVisuals:true);
            return card;
        }
        var weak = await Hand<StrikeIronclad>(1);
        if (state.Energy < 2) await PlayerCmd.GainEnergy(2 - state.Energy, player);
        int beforeEnergy = state.Energy, oldHp = enemy.CurrentHp;
        weak.UpdateDynamicVarPreview(CardPreviewMode.Normal, enemy, weak.DynamicVars);
        Check(weak.DynamicVars.Damage.PreviewValue == 3 && weak.EnergyCost.GetAmountToSpend() == 2, "weak preview");
        var (paid, stars) = await weak.SpendResources();
        Check(paid == 2 && stars == 0 && state.Energy == beforeEnergy - 2, "random energy cost not paid");
        await weak.OnPlayWrapper(context, enemy, isAutoPlay:false,
            new ResourceInfo { EnergySpent = paid, EnergyValue = paid, StarsSpent = 0, StarValue = 0 }, skipCardPileVisuals:true);
        Check(oldHp - enemy.CurrentHp == 3, "weak strike mismatch");
        var hit = await Hand<TwinStrike>(100000);
        hit.UpdateDynamicVarPreview(CardPreviewMode.Normal, enemy, hit.DynamicVars);
        int expected = (int)hit.DynamicVars.Damage.PreviewValue * hit.DynamicVars.HitCount.IntValue;
        oldHp = enemy.CurrentHp;
        await CardCmd.AutoPlay(context, hit, enemy, skipCardPileVisuals:true);
        Check(expected == 51 && oldHp - enemy.CurrentHp == expected, "multi-hit preview mismatch");
        var block = await Hand<DefendIronclad>(100000);
        block.UpdateDynamicVarPreview(CardPreviewMode.Normal, null, block.DynamicVars);
        int initial = player.Creature.Block;
        await CardCmd.AutoPlay(context, block, null, skipCardPileVisuals:true);
        Check(block.DynamicVars.Block.PreviewValue == 25 && player.Creature.Block - initial == 25,
            "block preview mismatch");
        await TemporaryChecks.PlayShivs(player, room);
        await ItemValueChecks.UsePotions(player);
        await EndTurn(player, CombatManager.Instance);
        Check(state.Energy == preview && TurnEnergy.NextTurn(state) == 3, "actual turn start and preview differ");
        await TemporaryChecks.Run(player, room);
        Console.WriteLine($"PLAYED PASS paid={paid} damage=3 hits=3x17 block=25 forecast={preview} hand={deck.Count}");
    }

    private static async Task Fight(RunState run, string raw, MapPoint p, string? expected, bool checkCards = false)
    {
        var mgr = RunManager.Instance;
        var combat = CombatManager.Instance;
        var player = run.Players[0];
        int index = run.CurrentActIndex;
        bool boss = p.PointType == MapPointType.Boss;
        Console.WriteLine($"LIFE enter {p.coord}");
        await mgr.EnterMapCoord(p.coord);
        var room = (CombatRoom)run.CurrentRoom!;
        var turn = (Task?)AccessTools.PropertyGetter(typeof(CombatManager), "DebugOnlyCurrentTurnLoopTask").Invoke(combat, null);
        if (turn?.IsFaulted == true) await turn;
        Check(combat.IsInProgress, "turn loop did not start");
        var initial = room.CombatState.Enemies.ToArray();
        Console.WriteLine($"LIFE active {room.Encounter.Id.Entry} hp={string.Join(',', initial.Select(e => e.CurrentHp))}");
        if (raw == "20HP00000738")
            Check(room.Encounter is AeonglassBoss && initial.Single().CurrentHp == 20 && !room.Encounter.HasBgm, "example full entry");
        Check(expected == null || expected == room.Encounter.Id.Entry, "different map from search");
        void CheckHealth(Creature enemy)
        {
            var options = ModEntry.Config;
            bool actBoss = Encounters.IsActBoss(room.RoomType, room.Encounter, enemy.Monster!.Id.Entry);
            int max = actBoss ? options.BossMaxHp : options.HpCap(index);
            int min = actBoss ? Math.Min(max, Math.Max(options.MinHp, options.BossHpFloor(index))) : 1;
            if (!actBoss && enemy.Monster is TestSubject) min = options.MinHp;
            Check(enemy.MaxHp >= min && enemy.MaxHp <= max,
                $"{room.Encounter.Id} in {room.RoomType} has {enemy.MaxHp} HP outside {min}-{max}");
        }
        foreach (var enemy in initial) CheckHealth(enemy);
        // Survive long enough to exercise turns, transformations and multiple phases.
        // This is the test actor in memory only. Never change enemy powers.
        player.Creature.SetMaxHpInternal(50000);
        player.Creature.SetCurrentHpInternal(50000);
        if (checkCards)
        {
            if (exercise == "status-cards") await StatusChecks.Run(player, room);
            else if (exercise == "benefit-cards") await BenefitChecks.Run(player, room);
            else await CheckPlayedCards(player, room);
        }
        int hits = 0, children = 0, sides = 0;
        while (combat.IsInProgress && hits < 4096 && sides < 80)
        {
            var target = room.CombatState.HittableEnemies.FirstOrDefault(e => e.MaxHp < 999999999 && e.IsAlive);
            if (target == null)
            {
                if (await combat.CheckWinCondition()) break;
                ++sides;
                await EndTurn(player, combat);
                continue;
            }
            CheckHealth(target);
            if (target.HasPower<IntangiblePower>())
            {
                ++sides;
                await EndTurn(player, combat);
                continue;
            }
            int before = target.CurrentHp;
            if (target.Monster is Wriggler) ++children;
            await CreatureCmd.Damage(new ThrowingPlayerChoiceContext(), target, 10000m,
                ValueProp.Unblockable | ValueProp.Unpowered | ValueProp.SkipHurtAnim, player.Creature);
            if (target.Monster is Exoskeleton && before > 9)
                Check(target.CurrentHp == before - 9, "expected per-hit cap");
            hits++;
            await combat.CheckWinCondition();
            if (combat.IsInProgress && target.IsAlive &&
                (target.GetPower<HardenedShellPower>()?.DisplayAmount == 0 || before == target.CurrentHp))
            {
                if (before > 20 && target.Monster is SkulkingColony)
                    Check(target.CurrentHp == before - 20, "expected per-turn cap");
                ++sides;
                await EndTurn(player, combat);
            }
        }
        Check(!combat.IsInProgress && room.IsPreFinished,
            $"did not reach victory {hits} hits {sides} turns " + string.Join(',', room.CombatState.Enemies.Select(e => e.Monster!.Id.Entry + "/" + e.CurrentHp)));
        if (room.Encounter is TestSubjectBoss) Check(hits == 3, "Test Subject did not use all three forms");
        if (ModEntry.Config.MinHp == 999 && room.Encounter is SkulkingColonyElite)
            Check(initial.Single().MaxHp == 60 && sides + 1 == 3, "maximum colony should take three capped turns");
        if (ModEntry.Config.MinHp == 999 && room.Encounter is ExoskeletonsNormal)
            Check(initial.All(e => e.MaxHp == 27) && hits == 3 * initial.Length,
                "each maximum exoskeleton should take three capped hits");
        if (raw == "QUQUQU") Check(children == 0, "unexpected hatch");
        if (raw == "QUQUQU2") Check(children == 4, "missing hatch " + children);
        var rewards = await RewardsCmd.GenerateForRoomEnd(player, room);
        if (boss && index == 2) Check(rewards.Rewards.Count == 0, "victory room rewards");
        else Check(rewards.Rewards.OfType<RelicReward>().Count() == 1, "normal victory rewards");
        var loaded = BattleChecks.RestoreRoom(room, run);
        Check(loaded.RoomType == (boss ? RoomType.Boss : RoomType.Monster) && run.CurrentActIndex == index, "premature act change");
        if (!boss) await mgr.ProceedFromTerminalRewardsScreenAsync();
        Console.WriteLine($"LIFE PASS seed={raw} encounter={room.Encounter.Id.Entry} hits={hits} turns={sides + 1} children={children} rewards={rewards.Rewards.Count}");
    }
}
