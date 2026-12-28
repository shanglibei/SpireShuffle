using System.Reflection;
using System.Runtime.CompilerServices;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Logging;
using RuntimeBridge;
using OpCodes = System.Reflection.Emit.OpCodes;

namespace SpireShuffle;

[HarmonyPatch]
internal static class TurnEnergy
{
    private const int NormalBase = 3;
    private const int HighTicket = 25;
    private static readonly FieldInfo? owner = AccessTools.GetDeclaredFields(typeof(PlayerCombatState))
        .SingleOrDefault(field => !field.IsStatic && field.FieldType == typeof(Player));

    private sealed class Progress
    {
        internal int GrantedTurn;
    }

    private static readonly ConditionalWeakTable<PlayerCombatState, Progress> progress = new();

    [HarmonyTargetMethod]
    internal static MethodBase? Target()
    {
        var setup = AccessTools.GetDeclaredMethods(typeof(CombatManager)).SingleOrDefault(method =>
            method.Name == "SetupPlayerTurn" && method.GetParameters().Any(p => p.ParameterType == typeof(Player)));
        var machine = setup?.GetCustomAttribute<AsyncStateMachineAttribute>()?.StateMachineType;
        return owner == null || machine == null ? null : AccessTools.Method(machine, "MoveNext");
    }

    [HarmonyTranspiler]
    private static IEnumerable<CodeInstruction> ReplaceGrants(IEnumerable<CodeInstruction> source)
    {
        var reset = AccessTools.Method(typeof(PlayerCombatState), nameof(PlayerCombatState.ResetEnergy));
        var retain = AccessTools.Method(typeof(PlayerCombatState), nameof(PlayerCombatState.AddMaxEnergyToCurrent));
        var instructions = source.ToList();
        var resets = instructions.Where(i => i.Calls(reset)).ToList();
        var retains = instructions.Where(i => i.Calls(retain)).ToList();
        if (resets.Count != 1 || retains.Count != 1)
            throw new MissingMethodException("Could not find both native turn-start energy grants.");

        resets[0].opcode = OpCodes.Call;
        resets[0].operand = AccessTools.Method(typeof(TurnEnergy), nameof(ReplaceReset));
        retains[0].opcode = OpCodes.Call;
        retains[0].operand = AccessTools.Method(typeof(TurnEnergy), nameof(ReplaceRetention));
        return instructions;
    }

    private static void ReplaceReset(PlayerCombatState state)
    {
        if (!ApplyRandomGrant(state, owner!.GetValue(state) as Player, retain: false))
            state.ResetEnergy();
    }

    private static void ReplaceRetention(PlayerCombatState state)
    {
        if (!ApplyRandomGrant(state, owner!.GetValue(state) as Player, retain: true))
            state.AddMaxEnergyToCurrent();
    }

    internal static int Face(int ticket) => ticket switch
    {
        < 5 => 1,
        < HighTicket => 2,
        < 70 => 3,
        < 90 => 4,
        < 98 => 5,
        _ => 6
    };

    internal static int BaseFor(Player player, int turn)
    {
        var run = player.RunState;
        // Map coordinates and the encounter ID survive reloading the room.
        // AbstractRoom.Id is an ephemeral network ID and can change on load.
        string domain = RunHealth.Vary(run, FormattableString.Invariant(
            $"energy.v1/{run.CurrentRoomCount}/{run.CurrentRoom?.ModelId?.Entry}/{player.NetId}"));
        int face = 0;
        for (int index = 1; index <= turn; index++)
        {
            var rng = Streams.Room(run, FormattableString.Invariant($"{domain}/{index}"));
            int minimum = face < NormalBase ? HighTicket : 0;
            face = Face(rng.NextInt(minimum, 100));
        }
        return Math.Max(0, player.MaxEnergy + face - NormalBase);
    }

    internal static int NextTurn(PlayerCombatState state) =>
        progress.TryGetValue(state, out var record) ? record.GrantedTurn + 1 : 1;

    internal static bool ApplyRandomGrant(PlayerCombatState state, Player? player, bool retain)
    {
        if (!ModEntry.Config.RandomEnergy || player?.Creature.CombatState is not { } combat)
            return false;

        // The real turn still decides whether to reset or carry forward energy.
        // Native energy modifiers see the adjusted base before it is granted.
        int turn = state.TurnNumber;
        int amount = Math.Max(0, (int)Hook.ModifyMaxEnergy(combat, player, BaseFor(player, turn)));
        progress.GetValue(state, static _ => new Progress()).GrantedTurn = turn;
        state.Energy = (retain ? state.Energy : 0) + amount;
        return true;
    }
}

[HarmonyPatch]
internal static class EnergyForecast
{
    private static readonly Type? counter = GameApi.Find("Nodes.Combat.NEnergyCounter");
    private static readonly FieldInfo? owner = counter == null ? null : AccessTools.GetDeclaredFields(counter)
        .SingleOrDefault(field => !field.IsStatic && field.FieldType == typeof(Player));

    private sealed class Display(Label label)
    {
        internal Label Label { get; } = label;
        internal PlayerCombatState? Combat;
        internal int Turn;
        internal int BaseEnergy;
        internal bool InEnglish;
    }

    private static readonly ConditionalWeakTable<Control, Display> displays = new();
    private static bool unavailable;

    [HarmonyTargetMethod]
    private static MethodBase? Target() => owner == null ? null : AccessTools.Method(counter, "RefreshLabel", Type.EmptyTypes);

    [HarmonyPostfix]
    private static void Refresh(Control __instance)
    {
        if (unavailable || !ModEntry.Config.RandomEnergy || !ModEntry.Config.ShowNextEnergy) return;

        try
        {
            if (owner!.GetValue(__instance) is not Player { PlayerCombatState: { } combat } player) return;
            var display = displays.GetValue(__instance, CreateDisplay);
            int turn = TurnEnergy.NextTurn(combat);
            bool english = ModLanguage.English;
            if (display.Combat == combat && display.Turn == turn && display.BaseEnergy == player.MaxEnergy &&
                display.InEnglish == english) return;

            int amount = TurnEnergy.BaseFor(player, turn);
            display.Label.Text = english ? $"Base next turn {amount}" : $"下回合基础 {amount}";
            display.InEnglish = english;
            display.Combat = combat;
            display.Turn = turn;
            display.BaseEnergy = player.MaxEnergy;
        }
        catch (Exception error)
        {
            unavailable = true;
            Log.Warn($"[SpireShuffle] Disabled energy preview. {error.GetBaseException().Message}");
        }
    }

    private static Display CreateDisplay(Control counterNode)
    {
        var energyLabel = counterNode.GetNodeOrNull<Label>("Label") ??
            throw new InvalidOperationException("Native energy label is unavailable.");
        var preview = new Label
        {
            AnchorRight = 1,
            AnchorBottom = 1,
            AnchorTop = 1,
            OffsetLeft = -30,
            OffsetRight = 30,
            OffsetTop = 14,
            OffsetBottom = 38,
            MouseFilter = Control.MouseFilterEnum.Ignore,
            HorizontalAlignment = HorizontalAlignment.Center
        };
        preview.AddThemeFontOverride("font", energyLabel.GetThemeFont("font"));
        preview.AddThemeFontSizeOverride("font_size", 18);
        preview.AddThemeColorOverride("font_color", new Color(0.97f, 0.91f, 0.76f));
        preview.AddThemeColorOverride("font_outline_color", Colors.Black);
        preview.AddThemeConstantOverride("outline_size", 5);
        energyLabel.AddChild(preview);
        return new Display(preview);
    }
}
