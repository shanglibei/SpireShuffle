using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.ValueProps;
using SpireShuffle;
using static Program;

internal static class BenefitChecks
{
    private const int Mythic = 100;
    private const int Legendary = 96;
    private const int Uncommon = 56;
    private const int Normal = 11;

    // Runs in a dedicated combat. Pile fixtures are combat copies and the
    // actual powers, block, energy and draws resolve through native commands.
    internal static async Task Run(Player player, CombatRoom room)
    {
        var state = player.PlayerCombatState!;
        var creature = player.Creature;
        var combat = room.CombatState;
        var context = new ThrowingPlayerChoiceContext();
        var deck = player.Deck.Cards.ToArray();

        T Grade<T>(int ticket) where T : CardModel
        {
            var card = combat.CreateCard<T>(player);
            CardQuality.Restore(card, ticket, CardQuality.State(card)?.ValueSeed ?? 1);
            Check(CardQuality.Of(card)?.Ticket == ticket, $"benefit fixture ticket {typeof(T).Name}");
            return card;
        }

        CardModel[] Fillers(int count) => Enumerable.Range(0, count)
            .Select(_ => (CardModel)Grade<DefendIronclad>(Normal)).ToArray();

        Task ParkActive() => Place(PileType.Exhaust,
            state.Hand.Cards.Concat(state.DrawPile.Cards).Concat(state.DiscardPile.Cards).ToArray());

        await ParkActive();
        // The same physical card can return via a real shuffle without changing
        // its grade, price, damage or block. Inspecting and drawing are read-only.
        var wave = Grade<IronWave>(Legendary);
        var snapshot = QualityChecks.Fingerprint(wave);
        var ticket = CardQuality.State(wave);
        await Place(PileType.Draw, [wave]);
        for (int i = 0; i < 3; ++i)
        {
            var actual = (await CardPileCmd.Draw(context, 1m, player)).Single();
            Check(ReferenceEquals(actual, wave) && snapshot == QualityChecks.Fingerprint(actual) &&
                ticket == CardQuality.State(actual), "shuffle rerolled an existing Iron Wave");
            await Place(PileType.Discard, [wave]);
        }
        await ParkActive();
        int initialEnergy = state.Energy;
        await PlayerCmd.LoseEnergy(initialEnergy, player);
        var empty = Grade<MegaCrit.Sts2.Core.Models.Cards.Void>(Uncommon);
        await Place(PileType.Draw, [empty]);
        await CardPileCmd.Draw(context, 1m, player);
        Check(state.Energy == 1, "Void benefit must run after native loss");
        await Place(PileType.Discard, [empty]);
        await CardPileCmd.Draw(context, 1m, player);
        Check(state.Energy == 0, "Void penalty repeats but benefit is once per fight");
        await PlayerCmd.GainEnergy(initialEnergy, player);
        await ParkActive();
        Console.WriteLine("REDRAW PASS sameCard=3 realShuffle=2 void=2 firstHandOnce=1");
        var stock = Fillers(4);
        await Place(PileType.Draw, stock);
        var barricade = Grade<Barricade>(Mythic);
        await Place(PileType.Hand, [barricade]);
        Check(state.Hand.Cards.Count == 1, "playable quality triggered on entering hand");
        await CardCmd.AutoPlay(context, barricade, null, skipCardPileVisuals:true);
        Check(creature.GetPower<BarricadePower>() != null, "native Barricade missing");
        Check(SameCards(state.Hand.Cards, stock[0], stock[1]) && SameCards(state.DrawPile.Cards, stock[2], stock[3]),
            "mythic Barricade must draw exactly two cards");

        await CreatureCmd.GainBlock(creature, 3m, ValueProp.Unpowered, null, fast:true);
        int oldBlock = creature.Block;
        var entrench = Grade<Entrench>(Legendary);
        await Place(PileType.Hand, [entrench]);
        await CardCmd.AutoPlay(context, entrench, null, skipCardPileVisuals:true);
        Check(creature.Block == oldBlock * 2, "native Entrench did not double block");
        Check(SameCards(state.Hand.Cards, stock[0], stock[1], stock[2]) && SameCards(state.DrawPile.Cards, stock[3]),
            "legendary Entrench must draw exactly one card");

        oldBlock = creature.Block;
        int oldEnergy = state.Energy;
        var doubleEnergy = Grade<DoubleEnergy>(Normal);
        await Place(PileType.Hand, [doubleEnergy]);
        await CardCmd.AutoPlay(context, doubleEnergy, null, skipCardPileVisuals:true);
        Check(oldEnergy > 0 && state.Energy == oldEnergy * 2, "native Double Energy did not double energy");
        Check(creature.Block - oldBlock == 2 && SameCards(state.Hand.Cards, stock[0], stock[1], stock[2]) &&
            SameCards(state.DrawPile.Cards, stock[3]), "normal Double Energy must only add two block");

        var clumsy = Grade<Clumsy>(Uncommon);
        oldBlock = creature.Block;
        await Place(PileType.Hand, [clumsy]);
        Check(creature.Block - oldBlock == 4, "first hand entry did not grant Clumsy's block");
        await Place(PileType.Discard, [clumsy]);
        await Place(PileType.Draw, [clumsy], CardPilePosition.Top);
        var redrawn = await CardPileCmd.Draw(context, 1m, player);
        Check(SameCards(redrawn, clumsy) && creature.Block - oldBlock == 4 && SameCards(state.DrawPile.Cards, stock[3]),
            "redrawing the same Clumsy retriggered its first hand entry");

        await ParkActive();
        var fillerHand = Fillers(CardPile.MaxCardsInHand - 1);
        await Place(PileType.Hand, fillerHand);
        var atCapacity = Grade<Clumsy>(Mythic);
        var reserve = Fillers(2);
        await Place(PileType.Draw, [atCapacity, ..reserve]);
        var finalSlot = await CardPileCmd.Draw(context, 1m, player);
        Check(SameCards(finalSlot, atCapacity) && state.Hand.Cards.Count == CardPile.MaxCardsInHand &&
            SameCards(state.DrawPile.Cards, reserve), "first hand bonus ignored the native hand limit");

        var overflow = Grade<Clumsy>(Mythic);
        var fullHand = await CardPileCmd.Add(overflow, PileType.Hand, skipVisuals:true);
        Check(fullHand.success && overflow.Pile?.Type == PileType.Discard && SameCards(state.DrawPile.Cards, reserve),
            "hand overflow did not redirect the curse to discard");
        await Place(PileType.Exhaust, [atCapacity, fillerHand[0], fillerHand[1]]);
        await Place(PileType.Hand, [atCapacity]);
        Check(SameCards(state.DrawPile.Cards, reserve), "full-hand bonus retriggered after space became available");
        await Place(PileType.Hand, [overflow]);
        Check(state.Hand.Cards.Count == CardPile.MaxCardsInHand && state.Hand.Cards.Contains(reserve[0]) &&
            SameCards(state.DrawPile.Cards, reserve[1]), "overflow consumed the first actual hand entry or exceeded capacity");

        await ParkActive();
        var first = Grade<Clumsy>(Mythic);
        var followup = Grade<Clumsy>(Legendary);
        var chain = Fillers(4);
        await Place(PileType.Draw, [first, chain[0], followup, chain[1], chain[2], chain[3]]);
        var baseDraw = await CardPileCmd.Draw(context, 2m, player);
        Check(SameCards(baseDraw, first, chain[0]), "quality draw interrupted the original draw batch");
        Check(SameCards(state.Hand.Cards, first, chain[0], followup, chain[1], chain[2]) &&
            SameCards(state.DrawPile.Cards, chain[3]), "chained quality draws did not resolve in draw order");
        await ParkActive();
        var shared = Grade<Demesne>(Normal);
        await Place(PileType.Hand, [shared]);
        await CardCmd.AutoPlay(context, shared, null, skipCardPileVisuals:true);
        var power = creature.GetPower<DemesnePower>()!;
        Check(power != null && power.ModifyMaxEnergy(player,0) == shared.DynamicVars.Energy.BaseValue &&
            power.ModifyHandDraw(player,0) == shared.DynamicVars.Cards.BaseValue, "shared power differs from printed numbers");
        Console.WriteLine("DEMESNE PASS energy=" + shared.DynamicVars.Energy.IntValue + " draw=" + shared.DynamicVars.Cards.IntValue);
        Check(SameCards(player.Deck.Cards, deck), "combat benefit fixtures changed the run deck");

        Console.WriteLine("BENEFITS PASS mythic=2 legendary=1 normalBlock=2 firstHand=1 overflow=1 chain=3");
    }

    private static async Task Place(PileType pile, CardModel[] cards, CardPilePosition position = CardPilePosition.Bottom)
    {
        var results = await CardPileCmd.Add(cards, pile, position, skipVisuals:true);
        Check(results.Count == cards.Length && results.All(result => result.success) &&
            cards.All(card => card.Pile?.Type == pile), "could not prepare benefit fixture pile " + pile);
    }

    private static bool SameCards(IEnumerable<CardModel> cards, params CardModel[] expected) =>
        cards.SequenceEqual(expected, ReferenceEqualityComparer.Instance);
}
