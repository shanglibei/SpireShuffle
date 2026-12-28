using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Hooks;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

internal static class QualityTriggers
{
    internal static Type[] Patches { get; } = [typeof(QualityPlayTrigger), typeof(QualityHandTrigger), typeof(QualityDrawTrigger)];

    internal readonly record struct Fight(ICombatState State, CombatId Id)
    {
        internal bool IsLive(Player? player) => player?.PlayerCombatState != null && player.Creature.IsAlive &&
            ReferenceEquals(player.Creature.CombatState, State) && CombatManager.Instance.CurrentCombatId == Id &&
            !CombatManager.Instance.IsOverOrEnding;
    }

    internal readonly record struct HandEntry(Fight Fight, CardModel Card);

    internal sealed class Batch(PlayerChoiceContext? choice)
    {
        internal readonly PlayerChoiceContext? Choice = choice;
        internal readonly Queue<Func<PlayerChoiceContext?, Task>> Pending = new();
        internal bool Closed;

        internal void Close()
        {
            Closed = true;
            Pending.Clear();
        }
    }

    internal sealed record DrawScope(Batch? Previous, Batch Current);

    private static readonly AsyncLocal<Batch?> batch = new();
    private static readonly ConditionalWeakTable<ICombatState, HashSet<CardModel>> entered = new();

    internal static Fight? Capture(ICombatState? state, Player? player)
    {
        if (state == null || CombatManager.Instance.CurrentCombatId is not { } id) return null;
        var fight = new Fight(state, id);
        return fight.IsLive(player) ? fight : null;
    }

    internal static HandEntry? CaptureHand(ICombatState? state, CardModel card)
    {
        if (state == null || !card.IsMutable || card.Owner is not { PlayerCombatState: { } combat } player ||
            !ReferenceEquals(card.Pile, combat.Hand) ||
            !QualityBenefits.WantsHand(card) || Capture(state, player) is not { } fight) return null;
        var seen = entered.GetValue(fight.State, static _ => new HashSet<CardModel>(ReferenceEqualityComparer.Instance));
        lock (seen)
            return seen.Add(card) ? new HandEntry(fight, card) : null;
    }

    internal static async Task AfterHand(Task native, HandEntry entry)
    {
        await native;
        await Enqueue(choice => entry.Card.Owner is { } player && entry.Fight.IsLive(player)
            ? QualityBenefits.OnHand(entry.Card, ContextFor(player, choice)) : Task.CompletedTask);
    }

    internal static async Task AfterPlay(Task native, Fight fight, CardPlay play, PlayerChoiceContext? choice)
    {
        await native;
        await Enqueue(context => fight.IsLive(play.Player)
            ? QualityBenefits.OnPlay(play, ContextFor(play.Player, context)) : Task.CompletedTask, choice);
    }

    // A hand move may only have a pile hook, without the action's choice context.
    // BlockingPlayerChoiceContext uses the normal synchronized choice result
    // while keeping the parent task waiting, without enqueueing a child action.
    private static PlayerChoiceContext ContextFor(Player player, PlayerChoiceContext? choice) =>
        choice is not null and not ThrowingPlayerChoiceContext && (choice.OwnerId == null || choice.OwnerId == player.NetId)
            ? choice : new BlockingPlayerChoiceContext();

    internal static DrawScope? BeginDraw(Player player, PlayerChoiceContext? choice)
    {
        if (batch.Value is { Closed: false } || !QualityBenefits.Active(player)) return null;
        var scope = new DrawScope(batch.Value, new Batch(choice));
        batch.Value = scope.Current;
        return scope;
    }

    internal static void EndDraw(DrawScope scope, bool failed)
    {
        batch.Value = scope.Previous;
        if (failed) scope.Current.Close();
    }

    internal static async Task<IEnumerable<CardModel>> CompleteDraw(Task<IEnumerable<CardModel>> native, Batch current)
    {
        try
        {
            var result = await native;
            await Drain(current);
            return result;
        }
        finally { current.Close(); }
    }

    private static Task Enqueue(Func<PlayerChoiceContext?, Task> effect, PlayerChoiceContext? choice = null)
    {
        if (batch.Value is not { Closed: false } current) return Resolve(effect, choice);
        current.Pending.Enqueue(effect);
        return Task.CompletedTask;
    }

    private static async Task Resolve(Func<PlayerChoiceContext?, Task> effect, PlayerChoiceContext? choice)
    {
        var previous = batch.Value;
        var current = new Batch(choice);
        batch.Value = current;
        current.Pending.Enqueue(effect);
        try { await Drain(current); }
        finally
        {
            current.Close();
            batch.Value = previous;
        }
    }

    private static async Task Drain(Batch current)
    {
        // A bonus draw can enter another quality card into hand. Its effect
        // joins this queue after the current draw completes, with no recursion.
        while (current.Pending.TryDequeue(out var effect)) await effect(current.Choice);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardPlayed), [typeof(ICombatState), typeof(PlayerChoiceContext), typeof(CardPlay)])]
internal static class QualityPlayTrigger
{
    [HarmonyPrefix]
    private static void Before(ICombatState __0, CardPlay __2, out QualityTriggers.Fight? __state) =>
        __state = CardQuality.Of(__2.Card) == null ? null : QualityTriggers.Capture(__0, __2.Player);

    [HarmonyPostfix]
    private static void After(PlayerChoiceContext? __1, CardPlay __2, QualityTriggers.Fight? __state, ref Task __result)
    {
        if (__state is { } fight) __result = QualityTriggers.AfterPlay(__result, fight, __2, __1);
    }
}

[HarmonyPatch(typeof(Hook), nameof(Hook.AfterCardChangedPiles), [typeof(IRunState), typeof(ICombatState), typeof(CardModel), typeof(PileType), typeof(AbstractModel)])]
internal static class QualityHandTrigger
{
    [HarmonyPrefix]
    private static void Before(ICombatState? __1, CardModel __2, out QualityTriggers.HandEntry? __state) =>
        __state = QualityTriggers.CaptureHand(__1, __2);

    [HarmonyPostfix]
    private static void After(QualityTriggers.HandEntry? __state, ref Task __result)
    {
        if (__state is { } entry) __result = QualityTriggers.AfterHand(__result, entry);
    }
}

[HarmonyPatch(typeof(CardPileCmd), "DrawInternal", [typeof(PlayerChoiceContext), typeof(decimal), typeof(Player), typeof(bool)])]
internal static class QualityDrawTrigger
{
    [HarmonyPrefix]
    private static void Before(PlayerChoiceContext? __0, Player __2, out QualityTriggers.DrawScope? __state) =>
        __state = QualityTriggers.BeginDraw(__2, __0);

    [HarmonyPostfix]
    private static void After(QualityTriggers.DrawScope? __state, ref Task<IEnumerable<CardModel>> __result)
    {
        if (__state is { } scope) __result = QualityTriggers.CompleteDraw(__result, scope.Current);
    }

    [HarmonyFinalizer]
    private static void End(QualityTriggers.DrawScope? __state, Exception? __exception)
    {
        if (__state is { } scope) QualityTriggers.EndDraw(scope, __exception != null);
    }
}
