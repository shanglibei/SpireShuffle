using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Rooms;
using SpireShuffle;
using static Program;
using static QualityChecks;

internal static class TemporaryChecks
{
    // Play a native generator, then each of its generated cards, through
    // the real damage pipeline. No forced token tickets in this test.
    internal static async Task PlayShivs(Player player, CombatRoom room)
    {
        var context = new ThrowingPlayerChoiceContext();
        var combat = room.CombatState;
        var enemy = combat.HittableEnemies.Single();
        var hand = player.PlayerCombatState!.Hand;
        var original = player.Deck.Cards.Select(Fingerprint).ToArray();
        // At 1000% the generated batch can exceed the hand limit. Count the
        // normal overflow in the discard pile and play the ones in hand.
        foreach (var c in hand.Cards.Skip(3).ToArray()) await CardPileCmd.Add(c, PileType.Discard, skipVisuals:true);
        var before = player.PlayerCombatState.AllCards.ToHashSet();
        var dance = combat.CreateCard<BladeDance>(player);
        PickupChecks.Plain(dance, "blade dance pending");
        await CardPileCmd.AddGeneratedCardToCombat(dance, PileType.Hand, player);
        Check(CardQuality.Of(dance) != null, "generator missing quality");
        int quantity = dance.DynamicVars.Cards.IntValue;
        await CardCmd.AutoPlay(context, dance, null, skipCardPileVisuals:true);
        var generated = player.PlayerCombatState.AllCards.OfType<Shiv>().Where(s => !before.Contains(s)).ToList();
        var batch = generated.Where(s => s.Pile == hand).ToList();
        Check(generated.Count == quantity && batch.Count > 0 &&
            generated.All(s => CardQuality.Of(s) != null && s.Pile?.Type is PileType.Hand or PileType.Discard),
            $"native shiv count, expected {quantity}, generated {generated.Count}, in hand {batch.Count}");
        int total = 0;
        foreach (var shiv in batch)
        {
            var saved = Fingerprint(shiv);
            Check(CardQuality.Of(shiv) != null, "native shiv missing quality");
            shiv.UpdateDynamicVarPreview(CardPreviewMode.Normal, enemy, shiv.DynamicVars);
            int expected = (int)shiv.DynamicVars.Damage.PreviewValue;
            int hp = enemy.CurrentHp;
            await CardCmd.AutoPlay(context, shiv, enemy, skipCardPileVisuals:true);
            Check(expected > 0 && hp - enemy.CurrentHp == expected, "generated shiv preview versus damage");
            Check(shiv.Pile?.Type == PileType.Exhaust && Fingerprint(shiv) == saved, "shiv changed on exhaust");
            total += expected;
        }
        Check(original.SequenceEqual(player.Deck.Cards.Select(Fingerprint)), "played tokens changed deck");
        Console.WriteLine($"SHIV PLAY PASS count={quantity} actualDamage={total} exhausted={batch.Count}");
    }

    internal static async Task Run(Player player, CombatRoom room)
    {
        var combat = room.CombatState;
        var state = player.PlayerCombatState!;
        string[] permanent = player.Deck.Cards.Select(Fingerprint).ToArray();
        var choices = Enumerable.Range(0, 3).Select(_ => combat.CreateCard<StrikeIronclad>(player)).ToArray();
        foreach (var c in choices) PickupChecks.Plain(c, "discovery preview");
        var chosen = choices[1];
        var result = await CardPileCmd.AddGeneratedCardToCombat(chosen, PileType.Hand, player);
        Check(result.success && CardQuality.Of(chosen) != null, "chosen temporary card has no quality");
        PickupChecks.Plain(choices[0], "declined discovery");
        PickupChecks.Plain(choices[2], "declined discovery");
        string initial = Fingerprint(chosen);
        foreach (var pile in new[]{PileType.Discard, PileType.Draw, PileType.Hand, PileType.Exhaust})
        {
            var moved = await CardPileCmd.Add(chosen, pile, skipVisuals:true);
            Check(moved.success && initial == Fingerprint(chosen), "grade changed moving to " + pile);
        }
        Check(Fingerprint(Wire(chosen)) == initial, "temporary wire");
        var clone = combat.CloneCard(chosen);
        await CardPileCmd.Add(clone, PileType.Discard, skipVisuals:true);
        Check(Fingerprint(clone) == initial, "copy scaled twice");

        var shivs=Enumerable.Range(0,8).Select(_=>combat.CreateCard<Shiv>(player)).ToArray();
        foreach(var c in shivs) PickupChecks.Plain(c, "unselected shiv");
        var previews = shivs.ToDictionary(c=>c,c=>c.DynamicVars.Damage.IntValue);
        Check(shivs.Select(c=>CardQuality.State(c)?.ValueSeed).Distinct().Count()==8, "temporary seeds shared");
        var batch=await CardPileCmd.AddGeneratedCardsToCombat(shivs, PileType.Draw, player);
        Check(batch.All(b=>b.success) && shivs.All(c=>CardQuality.Of(c)!=null) &&
              shivs.Select(c=>CardQuality.Of(c)!.Ticket).Distinct().Count()==shivs.Length, "shared token tickets");
        foreach (var c in shivs)
        {
            var roll=CardQuality.Of(c)!;
            int expected = (int)decimal.Round(previews[c] * (decimal)roll.Percent / 100m, 0, MidpointRounding.AwayFromZero);
            Check(c.DynamicVars.Damage.IntValue == expected && Fingerprint(c) == Fingerprint(Wire(c)), "shiv damage");
        }
        var curse = combat.CreateCard<Wound>(player);
        var blade = combat.CreateCard<SovereignBlade>(player);
        foreach (var card in new CardModel[]{curse,blade})
        {
            string prior = Fingerprint(card).Split('/',4)[3];
            await CardPileCmd.AddGeneratedCardToCombat(card, PileType.Discard, null);
            Check(CardQuality.Of(card) is { } q && !CardQuality.CanScale(card) &&
                Fingerprint(card).Split('/',4)[3]==prior && Fingerprint(Wire(card)) == Fingerprint(card),
                "protected " + card.Id.Entry);
        }
        var old = ModelDb.Card<StrikeIronclad>().ToMutable();
        var legacy = combat.CreateCard<StrikeIronclad>(player);
        legacy.DeckVersion = old;
        await CardPileCmd.Add(legacy,PileType.Draw,skipVisuals:true);
        PickupChecks.Plain(legacy,"old ungraded deck copy");

        var original = ModEntry.Config;
        var setter=AccessTools.PropertySetter(typeof(ModEntry),"Config");
        try
        {
            setter.Invoke(null,[Options.Parse(["QualityOnPickup=false"])]);
            var early=combat.CreateCard<DefendIronclad>(player);
            await CardPileCmd.AddGeneratedCardToCombat(early, PileType.Discard, player);
            Check(CardQuality.Of(early)!=null,"temporary card missing in early mode");
            setter.Invoke(null,[Options.Parse(["CardQuality=false"])]);
            var off=combat.CreateCard<Shiv>(player);
            await CardPileCmd.AddGeneratedCardToCombat(off, PileType.Discard, player);
            PickupChecks.Plain(off,"temporary off");
        }
        finally {setter.Invoke(null,[original]);}
        Check(permanent.SequenceEqual(player.Deck.Cards.Select(Fingerprint)), "temporary cards polluted deck");
        Console.WriteLine("TEMP PASS discovery=3 chosen=1 moves=4 clones=1 shivs=8 protected=2 legacy=1 early=1 off=1");
    }
}
