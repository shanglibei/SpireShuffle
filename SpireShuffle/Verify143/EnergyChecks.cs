using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Encounters;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Rooms;
using SpireShuffle;
using static Program;

internal static class EnergyChecks
{
    private static bool EnableCombatHooks(ref bool __result)
    {
        __result = false;
        return false;
    }

    internal static void Test()
    {
        var target = TurnEnergy.Target() ?? throw new InvalidOperationException("turn-start energy target missing");
        Check(Harmony.GetPatchInfo(target)?.Transpilers.Any(p => p.PatchMethod.DeclaringType == typeof(TurnEnergy)) == true,
            "turn-start energy transpiler missing");

        var faces = new HashSet<int>();
        for (int i = 0; i < 80; i++)
        {
            var sample = NewRun($"ENERGY{i}").Players[0];
            for (int turn = 1; turn <= 25; turn++)
            {
                int face = TurnEnergy.BaseFor(sample, turn);
                Check(face is >= 1 and <= 30 && face == TurnEnergy.BaseFor(sample, turn), $"turn energy bound {i}/{turn}");
                faces.Add(face);
            }
        }
        Check(faces.Count == 30, "unreachable energy outcome");

        var run = NewRun("ENERGY-ROOM", 2);
        var player = run.Players[0];
        int[] Sequence() => Enumerable.Range(1, 20).Select(turn => TurnEnergy.BaseFor(player, turn)).ToArray();
        RunHealth.Remember(run, 1000L, shared: true);
        run.AddVisitedMapCoord(new MapCoord(1, 3));
        var initial = Sequence();
        Check(Sequence().SequenceEqual(initial), "forecast changed the energy stream");
        Check(!Enumerable.Range(1, 20).Select(turn => TurnEnergy.BaseFor(run.Players[1], turn)).SequenceEqual(initial),
            "energy stream shared by two players");
        run.AddVisitedMapCoord(new MapCoord(1, 4));
        Check(!Sequence().SequenceEqual(initial), "energy stream shared by rooms");
        run.ClearVisitedMapCoordsDebug();
        run.AddVisitedMapCoord(new MapCoord(1, 3));
        RunHealth.Remember(run, 2000L, shared: true);
        Check(!Sequence().SequenceEqual(initial), "new run time did not vary the energy stream");
        RunHealth.Remember(run, 1000L, shared: true);
        Check(Sequence().SequenceEqual(initial), "saved run time did not reproduce the energy stream");

        var room = new CombatRoom(ModelDb.Encounter<BattlewornDummyEventV1Encounter>().ToMutable(), run);
        run.PushRoom(room);
        room.CombatState.AddPlayer(player);
        player.ResetCombatState();
        var state = player.PlayerCombatState!;
        var sozu = ModelDb.Relic<Sozu>().ToMutable();
        player.AddRelicInternal(sozu, silent: true);
        player.MaxEnergy++;

        var set = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var original = ModEntry.Config;
        var fixture = new Harmony("sts2.verify.energy-hooks");
        try
        {
            // No native combat or UI is running. Allow the real relic hook to
            // execute against the in-memory combat state in this fixture.
            fixture.Patch(AccessTools.PropertyGetter(typeof(CombatManager), nameof(CombatManager.ShouldSkipCombatEffect)),
                prefix: new HarmonyMethod(typeof(EnergyChecks), nameof(EnableCombatHooks)));
            set.Invoke(null, [Options.Parse(["RandomEnergy=true", "ShowNextEnergy=true"])]);
            int bonus = state.MaxEnergy - player.MaxEnergy;
            Check(bonus is >= 1 and <= 10, "missing Sozu bonus");
            Check(TurnEnergy.NextTurn(state) == 1, "opening energy forecast");
            state.Energy = 7;
            int forecast = TurnEnergy.BaseFor(player, TurnEnergy.NextTurn(state));
            Check(TurnEnergy.ApplyRandomGrant(state, player, retain: false) && state.Energy == forecast + bonus,
                "random reset or native Sozu bonus");
            Check(TurnEnergy.NextTurn(state) == 2 && player.MaxEnergy == 4 && state.MaxEnergy == 4 + bonus,
                "real max energy changed or forecast did not advance");
            forecast = TurnEnergy.BaseFor(player, TurnEnergy.NextTurn(state));
            state.IncrementTurnNumber();
            int retained = state.Energy;
            Check(TurnEnergy.ApplyRandomGrant(state, player, retain: true) && state.Energy == retained + forecast + bonus,
                "retained energy or forecast mismatch");
            state.GainEnergy(2);
            Check(state.Energy == retained + forecast + bonus + 2, "manual energy gain changed");
            for (int turn = 3; turn <= 100; ++turn)
            {
                int next = TurnEnergy.BaseFor(player, TurnEnergy.NextTurn(state));
                state.IncrementTurnNumber();
                Check(TurnEnergy.ApplyRandomGrant(state, player, retain: false) && state.Energy == next + bonus
                    && next is >= 1 and <= 40, $"grant differs from preview at turn {turn}");
            }
            state.ResetEnergy();
            Check(state.Energy == 4 + bonus, "standalone native reset was randomized");
            set.Invoke(null, [Options.Parse(["RandomEnergy=false"])]);
            Check(!TurnEnergy.ApplyRandomGrant(state, player, retain: false) && state.Energy == 4 + bonus,
                "energy settings did not disable randomization");
        }
        finally
        {
            fixture.UnpatchAll(fixture.Id);
            set.Invoke(null, [original]);
            run.PopCurrentRoom();
        }
        Console.WriteLine("ENERGY PASS 2,000 rolls, 100 grants, 1..30, native bonuses, retention, standalone resets and forecast");
    }
}
