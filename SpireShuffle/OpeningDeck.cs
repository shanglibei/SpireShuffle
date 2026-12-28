using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

// A new run has owners and synchronized seeds by this point. Do not modify
// a character prototype, a lobby preview or a loaded deck.
[HarmonyPatch(typeof(RunManager), "InitializeNewRun")]
internal static class OpeningDeck
{
    // At least one direct attack and one block skill that do not require
    // an orb, pet, arrow, extra star, stance or a card already in hand.
    internal static bool DirectAttack(CardModel c) =>
        c is PommelStrike or TwinStrike or IronWave or DaggerThrow or SuckerPunch or BallLightning
            or ColdSnap or BeamCell or GoForTheEyes or FlashOfSteel or SweepingBeam or Dash
            or BlightStrike or BeatIntoShape || c.GetType().Name == "BowSmack";

    internal static bool DirectBlock(CardModel c) =>
        c is ShrugItOff or Backflip or Deflect or DodgeAndRoll or LegSweep or CloakAndDagger
            or Leap or ChargeBattery or Defy or NegativePulse;

    [HarmonyPrefix]
    private static void Before(RunManager __instance)
    {
        if (__instance.DebugOnlyGetState() is { } run) Apply(run);
    }

    internal static void Apply(RunState run)
    {
        if (run.Modifiers.Any(m => m.ClearsPlayerDeck)) return;
        if (ModEntry.Config.ShuffleStartingDeck) Replace(run);
        Grade(run);
    }

    // Some modifiers and Ascension add cards silently after the initial deck.
    // This callback runs only for a new game, never for a restored save.
    [HarmonyPostfix]
    private static void After(RunManager __instance)
    {
        if (__instance.DebugOnlyGetState() is { } run) Grade(run);
    }

    private static void Grade(RunState run)
    {
        if (!CardQuality.Active) return;
        foreach (var player in run.Players)
            for (int i = 0; i < player.Deck.Cards.Count; ++i)
                CardQuality.Offer(run, player, player.Deck.Cards[i], i);
    }

    private static void Replace(RunState run)
    {
        foreach (var player in run.Players)
        {
            var old = player.Deck.Cards.ToArray();
            if (old.Length < 2) continue;
            var cards = Draw(run, player, old.Length);
            if (cards == null) continue;
            var prepared = new List<CardModel>();
            try
            {
                foreach (var card in cards)
                {
                    var item = run.CreateCard(card, player);
                    item.FloorAddedToDeck = 1;
                    prepared.Add(item);
                }
            }
            catch (Exception error)
            {
                foreach (var item in prepared) run.RemoveCard(item);
                Log.Warn($"[SpireShuffle] Cannot prepare starting deck for {player.Character.Id}. {error.Message}");
                continue;
            }

            foreach (var card in old)
            {
                player.Deck.RemoveInternal(card, silent: true);
                run.RemoveCard(card);
            }
            foreach (var card in prepared) player.Deck.AddInternal(card, silent: true);
        }
    }

    private static List<CardModel>? Draw(RunState run, Player player, int count)
    {
        var pool = MixedCards.Pools.SelectMany(p => p.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint))
            .Where(c => c.GetType().Assembly == typeof(CardModel).Assembly && MixedCards.Standard(c) &&
                c.CanBeGeneratedByModifiers && ApiVariants.Allowed(c, run))
            .DistinctBy(c => c.Id).OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToList();
        var attacks = pool.Where(DirectAttack).ToArray();
        var blocks = pool.Where(DirectBlock).ToArray();
        if (pool.Count < count || attacks.Length == 0 || blocks.Length == 0) return null;

        string key = FormattableString.Invariant($"SpireShuffle.v1/deck/{run.GetPlayerSlotIndex(player)}/{player.Character.Id.Entry}");
        if (ModEntry.Config.FreshDeckEachRun) key = RunHealth.Vary(run, key);
        var rng = new Rng(run.Rng.Seed, key);
        var deck = new List<CardModel>(count) { rng.Pick(attacks), rng.Pick(blocks) };
        pool.Remove(deck[0]);
        pool.Remove(deck[1]);
        while (deck.Count < count)
        {
            int index = rng.NextInt(pool.Count);
            deck.Add(pool[index]);
            pool.RemoveAt(index);
        }
        for (int i = deck.Count - 1; i > 0; --i)
        {
            int other = rng.NextInt(i + 1);
            (deck[i], deck[other]) = (deck[other], deck[i]);
        }
        return deck;
    }
}
