using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using SpireShuffle;
using static Program;
using static QualityChecks;

internal static class RunValueChecks
{
    private const string Seed = "CARDVALUE";

    internal static void Test()
    {
        Check(ModEntry.QualityActive && ModEntry.Config.RandomCardValues && ModEntry.Config.QualityOnPickup &&
            ModEntry.Config.CardQuality, "run values require the default quality settings");
        const long started = 1_800_000_000;
        CheckSessions(started);
        CheckIdenticalCards(started);
        CheckReductions();
        CheckCardText();
        CheckScriptedText();
        CheckPickup(started);
        CheckPickup(started + 1);
        CheckLegacyCard();

        var seeds = CheckRates();
        var cards = ModelDb.AllCards.DistinctBy(card => card.Id).ToArray();
        Check(cards.Length > 200, "run value card catalog was incomplete");
        foreach (int damageRate in new[] { 10, 100, 1000 })
        {
            int valueSeed = seeds[damageRate];
            CheckBasicCards(valueSeed);
            CheckPersistentCounters(valueSeed);
            int upgraded = 0;
            int[] tickets = [1, 50011, 60556, 7081, 80096, 100000];
            for (int index = 0; index < cards.Length; index++)
            {
                var canonical = cards[index];
                int ticket = tickets[index % tickets.Length];
                string context = $"{canonical.Id.Entry} valueSeed={valueSeed} ticket={ticket}";
                var preview = canonical.ToMutable();
                CardQuality.Restore(preview, 0, valueSeed);
                CheckPreview(preview, valueSeed, context);
                Same(preview, Wire(preview), context + " preview packet");
                Same(preview, (CardModel)preview.MutableClone(), context + " preview clone");

                var direct = canonical.ToMutable();
                CardQuality.Restore(direct, ticket, valueSeed);
                CardQuality.Restore(preview, ticket, valueSeed);
                Same(direct, preview, context + " preview then grade");
                Same(direct, Wire(direct), context + " graded packet");
                Same(direct, (CardModel)direct.MutableClone(), context + " graded clone");
                Check(CardQuality.Of(direct) is { Ticket: var saved, ValueSeed: var stored } &&
                    saved == ticket && stored == valueSeed && CardQuality.State(canonical) == null,
                    context + " changed quality metadata or canonical card");

                if (!direct.IsUpgradable || direct.GetType().Name is "MadScience" or "DeprecatedCard") continue;
                var upgradedAfterGrade = (CardModel)direct.MutableClone();
                Upgrade(upgradedAfterGrade);
                Same(upgradedAfterGrade, Wire(upgradedAfterGrade), context + " upgraded packet");
                var upgradedBeforeGrade = canonical.ToMutable();
                CardQuality.Restore(upgradedBeforeGrade, 0, valueSeed);
                Upgrade(upgradedBeforeGrade);
                CardQuality.Restore(upgradedBeforeGrade, ticket, valueSeed);
                Same(upgradedAfterGrade, upgradedBeforeGrade, context + " grade upgraded preview");
                var upgradedBeforeAnyRoll = canonical.ToMutable();
                Upgrade(upgradedBeforeAnyRoll);
                CardQuality.Restore(upgradedBeforeAnyRoll, ticket, valueSeed);
                Same(upgradedAfterGrade, upgradedBeforeAnyRoll, context + " direct grade after upgrade");
                upgradedAfterGrade.DowngradeInternal();
                Same(direct, upgradedAfterGrade, context + " downgrade");
                upgraded++;
            }
            Console.WriteLine($"RUN VALUES CARDS PASS seed={valueSeed} damageRate={damageRate}% cards={cards.Length} upgrades={upgraded} " +
                "preview=hidden packet=matched clone=matched downgrade=matched counters=preserved");
        }
    }

    private static int Scaled(int n, int rate) => Math.Max(1,
        (int)decimal.Round(n * rate / 100m, 0, MidpointRounding.AwayFromZero));

    private static void CheckIdenticalCards(long started)
    {
        string[] Sequence(bool inspect)
        {
            var run = NewRun(Seed);
            run.AddVisitedMapCoord(new MapCoord(0, 1));
            RunHealth.Remember(run, started);
            var player = run.Players[0];
            var seen = new HashSet<int>();
            var previews = new HashSet<string>();
            var results = new List<string>();
            var reference = ModelDb.Card<IronWave>();
            for (int i = 0; i < 40; ++i)
            {
                var card = run.CreateCard<IronWave>(player);
                var state = CardQuality.State(card)!;
                CheckPreview(card, state.ValueSeed, "same-name card");
                Check(seen.Add(state.ValueSeed), "identical cards reused a seed");
                Check(card.DynamicVars.Damage.IntValue == Scaled(reference.DynamicVars.Damage.IntValue, state.Rate("Damage"))
                    && card.DynamicVars.Block.IntValue == Scaled(reference.DynamicVars.Block.IntValue, state.Rate("Block"))
                    && card.EnergyCost.GetWithModifiers(CostModifiers.None) ==
                       Scaled(reference.EnergyCost.Canonical, state.Rate("EnergyCost")), "independent card fields");
                if (inspect)
                {
                    for (int repeat = 0; repeat < 3; ++repeat)
                        CardQuality.Preview(run, player, card);
                    Same(card, Wire(card), "reopened identical preview");
                    Same(card, (CardModel)card.MutableClone(), "cloned identical preview");
                }
                previews.Add(Fingerprint(card));
                results.Add($"{state.ValueSeed}/{Fingerprint(card)}");
            }
            Check(previews.Count > 15, "identical cards had too little variation");
            var stars = run.CreateCard<SevenStars>(player);
            var roll = CardQuality.State(stars)!;
            int expected = Scaled(stars.CanonicalStarCost, roll.Rate("StarCost"));
            Check(stars.BaseStarCost == expected, "star cost preview");
            CardQuality.Restore(stars, 100, roll.ValueSeed);
            Check(stars.BaseStarCost == expected - (stars.EnergyCost.Canonical > 0 ? 0 : 1), "star cost discount");
            Same(stars, Wire(stars), "star cost restore");
            return results.ToArray();
        }
        Check(Sequence(true).SequenceEqual(Sequence(false)), "inspecting candidates advanced card RNG");
        Console.WriteLine("SAME NAME PASS offers=40 reopens=120 stars=1 previewIndependent=1");
    }

    private static void CheckReductions()
    {
        foreach (var (name, key, start, end) in new[] { ("MyShinies","Gold",20,10),
            ("TheHangedMan","HpLoss",6,3), ("Friendship","StrengthPower",2,1) })
        {
            CardModel canonical = ModelDb.AllCards.Single(c => c.GetType().Name == name);
            foreach (int rate in new[] { 10, 100, 1000 })
            {
                int seed = Enumerable.Range(2, 20000).First(n => new QualityRoll(0,n).Rate(key) == rate);
                var card = canonical.ToMutable();
                CardQuality.Restore(card, 0, seed);
                Check(card.DynamicVars[key].IntValue == Scaled(start, rate), "reduction base " + name);
                Upgrade(card);
                Check(card.DynamicVars[key].IntValue == Scaled(end, rate), "upgrade kept seed " + name);
                CardQuality.Restore(card, 100000, seed);
                Check(card.DynamicVars[key].IntValue >= 1, "nonpositive reduction " + name);
                Same(card, Wire(card), "reduction wire " + name);
            }
        }
        Console.WriteLine("REDUCTIONS PASS cards=3 lower=10% upper=1000% divisorPositive=1");
    }

    private static void CheckCardText()
    {
        foreach (string type in new[] { "Adrenaline", "Backflip", "Ftl", "Finesse", "FlashOfSteel", "Slimed" })
        {
            var card = ModelDb.AllCards.Single(c => c.GetType().Name == type).ToMutable();
            var original = card.DynamicVars.Cards.IntValue;
            var seed = Enumerable.Range(2, 20000).First(n => new QualityRoll(0,n).Rate("Cards") == 200);
            CardQuality.Restore(card, 0, seed);
            Check(card.DynamicVars.Cards.IntValue == 2 * original &&
                BenefitText.PrintedNumbers(card, $"抽{original}张牌。") == $"抽{2*original}张牌。" &&
                BenefitText.PrintedNumbers(card, original == 1 ? "Draw 1 card." : "Draw 2 cards.") ==
                    $"Draw {2*original} cards.", "fixed printed draw amount " + type);
        }
        Console.WriteLine("PRINTED DRAWS PASS names=6 languages=2");
    }

    private static void CheckScriptedText()
    {
        foreach (var (name, key) in new[] { ("Dominate","StrengthPerVulnerable"), ("PaleBlueDot","CardPlay"),
            ("Radiate","Stars"), ("Cacophony","Cards"), ("RollingBoulder","IncrementAmount"),
            ("Transfigure","Energy") })
        {
            var model = ModelDb.AllCards.Single(c => c.GetType().Name == name);
            int seed = Enumerable.Range(2, 20000).First(n => new QualityRoll(0,n).Rate(key) == 200);
            var card = model.ToMutable();
            CardQuality.Restore(card, 0, seed);
            CardQuality.Restore(card, 100000, seed);
            Check(card.DynamicVars[key].BaseValue == model.DynamicVars[key].BaseValue,
                "scripted quantity drifted from native display " + name);
        }
        for (int seed=2; seed<42; ++seed)
        {
            var card = ModelDb.Card<Demesne>().ToMutable();
            CardQuality.Restore(card, 0, seed);
            Check(card.DynamicVars.Energy.IntValue == card.DynamicVars.Cards.IntValue,
                "previewed Demesne should show a shared amount");
            CardQuality.Restore(card, 100000, seed);
            Check(card.DynamicVars.Energy.IntValue == card.DynamicVars.Cards.IntValue,
                "graded Demesne should show a shared amount");
        }
        Console.WriteLine("SCRIPTED TEXT PASS fixed=6 sharedPower=40");
    }

    private static void CheckSessions(long started)
    {
        var first = NewRun(Seed, players: 2);
        first.AddVisitedMapCoord(new MapCoord(0, 1));
        RunHealth.Remember(first, started, shared: true);
        var later = NewRun(Seed, players: 2);
        later.CurrentActIndex = 1;
        later.AddVisitedMapCoord(new MapCoord(2, 9));
        RunHealth.Remember(later, started, shared: true);
        int runSeed = RunValues.For(first);
        Check(runSeed is >= 2 and <= 1_000_000_000 && RunValues.For(later) == runSeed,
            "run seed differs between peers or floors");
        var otherRunSeeds = new HashSet<int>();
        for (int offset = 1; offset <= 8; offset++)
        {
            var different = NewRun(Seed, players: 2);
            RunHealth.Remember(different, started + offset, shared: true);
            otherRunSeeds.Add(RunValues.For(different));
        }
        Check(otherRunSeeds.Count > 1, "new start times did not vary the run seed");

        var cardSeeds = new HashSet<int>();
        foreach (var run in new[] { first, later })
        foreach (var player in run.Players)
        {
            var strike = run.CreateCard<StrikeIronclad>(player);
            var preview = CardQuality.State(strike);
            Check(preview is { ValueSeed: >= 2 and <= 1_000_000_000 }, "missing strike preview seed");
            int valueSeed = preview!.ValueSeed;
            CheckPreview(strike, valueSeed, "shared strike preview");
            string previous = Fingerprint(strike);
            CardQuality.Preview(run, player, strike);
            Check(CardQuality.State(strike) == preview && Fingerprint(strike) == previous,
                "preview rerolled the same card");
            cardSeeds.Add(valueSeed);
        }
        Check(cardSeeds.Count > 1, "distinct card instances shared one card seed");
        Console.WriteLine($"RUN VALUES SESSIONS PASS runSeed={runSeed} otherRuns={otherRunSeeds.Count} " +
            $"cardSeeds={cardSeeds.Count} peers=2 floors=2");
    }

    private static void CheckPickup(long started)
    {
        var (owner, _) = ClaimChecks.Start(Seed);
        var run = owner.RunState;
        RunHealth.Remember(run, started);
        var picked = run.CreateCard<StrikeIronclad>(owner);
        int valueSeed = CardQuality.State(picked)?.ValueSeed ?? 0;
        Check(valueSeed is >= 2 and <= 1_000_000_000, "offered strike missing its card seed");
        CheckPreview(picked, valueSeed, "offered strike");
        var unclaimed = picked.ToSerializable();
        CardPileCmd.Add(picked, PileType.Deck, skipVisuals: true).GetAwaiter().GetResult();
        var grade = CardQuality.Of(picked);
        Check(owner.Deck.Cards.Contains(picked) && grade is not null && grade.ValueSeed == valueSeed,
            "pickup lost the card seed or failed to reveal its quality");
        var direct = ModelDb.Card<StrikeIronclad>().ToMutable();
        CardQuality.Restore(direct, grade!.Ticket, valueSeed);
        Same(direct, picked, "pickup double-applied its preview values");
        CheckPreview(CardModel.FromSerializable(unclaimed), valueSeed, "unclaimed snapshot");
        var history = run.CurrentMapPointHistoryEntry!.GetEntry(owner.NetId);
        Same(picked, CardModel.FromSerializable(history.CardsGained.Last()), "pickup history replay");
        Console.WriteLine($"RUN VALUES PICKUP PASS seed={valueSeed} quality=revealed snapshot=matched history=matched");
    }

    private static Dictionary<int, int> CheckRates()
    {
        var damageSeeds = new Dictionary<int, int>();
        var blockRates = new HashSet<int>();
        var costRates = new HashSet<int>();
        int highCostSeed = 0;
        bool independent = false;
        for (int valueSeed = 2; valueSeed < 32770; valueSeed++)
        {
            var roll = new QualityRoll(0, valueSeed);
            int damage = roll.Rate("Damage");
            int block = roll.Rate("Block");
            int cost = roll.Rate("EnergyCost");
            Check(damage is >= 10 and <= 1000 && block is >= 10 and <= 1000 && cost is >= 10 and <= 1000,
                $"card field rate outside 10–1000 for seed {valueSeed}");
            damageSeeds.TryAdd(damage, valueSeed);
            blockRates.Add(block);
            costRates.Add(cost);
            if (cost == 1000 && highCostSeed == 0) highCostSeed = valueSeed;
            independent |= damage != block && block != cost && damage != cost;
        }
        Check(damageSeeds.Count == 991 && blockRates.Count == 991 && costRates.Count == 991 &&
            damageSeeds.ContainsKey(10) && damageSeeds.ContainsKey(100) && damageSeeds.ContainsKey(1000) &&
            blockRates.Contains(10) && blockRates.Contains(1000) && costRates.Contains(10) && highCostSeed != 0 && independent,
            "card fields did not reach both endpoints or moved together");
        var strike = ModelDb.Card<StrikeIronclad>().ToMutable();
        CardQuality.Restore(strike, 0, highCostSeed);
        Check(strike.EnergyCost.GetWithModifiers(CostModifiers.None) == 10, "1000% preview cost should be ten");
        CardQuality.Restore(strike, 100000, highCostSeed);
        Check(strike.EnergyCost.GetWithModifiers(CostModifiers.None) == 9, "quality discount should follow the scaled cost");
        Console.WriteLine($"RUN VALUES RATES PASS damage={damageSeeds.Count} block={blockRates.Count} " +
            $"energyCost={costRates.Count} min=10% max=1000% discount=afterScaling");
        return damageSeeds;
    }

    private static void CheckBasicCards(int valueSeed)
    {
        var strikeModel = ModelDb.Card<StrikeIronclad>();
        var defendModel = ModelDb.Card<DefendIronclad>();
        var preview = new QualityRoll(0, valueSeed);
        int baseDamage = Scale(strikeModel.DynamicVars.Damage.IntValue, preview.Rate("Damage"));
        int baseBlock = Scale(defendModel.DynamicVars.Block.IntValue, preview.Rate("Block"));
        foreach (int ticket in new[] { 0, 1, 60556, 100000 })
        {
            var strike = strikeModel.ToMutable();
            var defend = defendModel.ToMutable();
            int qualityPercent = ticket == 0 ? 100 : new QualityRoll(ticket).Percent;
            CardQuality.Restore(strike, ticket, valueSeed);
            CardQuality.Restore(defend, ticket, valueSeed);
            Check(strike.DynamicVars.Damage.IntValue == Scale(baseDamage, qualityPercent) &&
                defend.DynamicVars.Block.IntValue == Scale(baseBlock, qualityPercent),
                $"basic card formula seed={valueSeed} quality={qualityPercent}");
        }

        static int Scale(int original, int percent) => Math.Max(1, (int)Math.Round(
            original * percent / 100m, MidpointRounding.AwayFromZero));
    }

    private static void CheckLegacyCard()
    {
        var old = ModelDb.Card<StrikeIronclad>().ToMutable();
        CardQuality.Restore(old, 100000, 0);
        Check(CardQuality.Of(old) is { Ticket: 100000, ValueSeed: 0 } &&
            old.DynamicVars.Damage.IntValue == 30 &&
            old.ToSerializable().Props!.ints!.All(property => property.name != CardQuality.ValueKey),
            "legacy quality snapshot was assigned a new run value");
        Same(old, Wire(old), "legacy quality packet");
        var previous = ModelDb.Card<StrikeIronclad>().ToMutable();
        const int seedV2 = 4308;
        int oldRate = new MegaCrit.Sts2.Core.Random.Rng(seedV2, "number/Damage").NextInt(50, 201);
        CardQuality.Restore(previous, 0, seedV2, legacy: true);
        var copy = Wire(previous);
        Check(copy.DynamicVars.Damage.IntValue == Scaled(6, oldRate) &&
            CardQuality.State(copy) is { LegacyRange: true } && CardQuality.State(copy)!.Rate("Damage") == oldRate,
            "v1.4.1 preview switched to the wider range");
        CardQuality.Restore(copy, 100000, seedV2);
        Check(copy.DynamicVars.Damage.IntValue == 5 * Scaled(6, oldRate), "v1.4.1 pickup rerolled stats");
        Same(copy, Wire(copy), "v1.4.1 saved roll");
        var untagged = ModelDb.Card<StrikeIronclad>().ToMutable();
        Same(untagged, Wire(untagged), "untagged legacy packet");
        Check(CardQuality.State(untagged) == null, "untagged legacy card gained metadata");
        foreach (int seed in new[] { 0, 1 })
        {
            var noRandomValues = new QualityRoll(0, seed);
            Check(noRandomValues.Rate("Damage") == 100 && noRandomValues.Rate("Block") == 100 &&
                noRandomValues.Rate("EnergyCost") == 100, $"reserved seed {seed} generated a rate");
        }
    }

    private static void CheckPersistentCounters(int valueSeed)
    {
        var algorithm = (GeneticAlgorithm)ModelDb.Card<GeneticAlgorithm>().ToMutable();
        algorithm.IncreasedBlock = 8;
        algorithm.CurrentBlock = 9;
        var scythe = (TheScythe)ModelDb.Card<TheScythe>().ToMutable();
        scythe.IncreasedDamage = 12;
        scythe.CurrentDamage = 25;
        CardQuality.Restore(algorithm, 100000, valueSeed);
        CardQuality.Restore(scythe, 100000, valueSeed);
        var loadedAlgorithm = (GeneticAlgorithm)Wire(algorithm);
        var loadedScythe = (TheScythe)Wire(scythe);
        Same(algorithm, loadedAlgorithm, "Genetic Algorithm counters after load");
        Same(scythe, loadedScythe, "Scythe counters after load");
        Check(loadedAlgorithm is { CurrentBlock: 9, IncreasedBlock: 8 } &&
            loadedAlgorithm.DynamicVars.Block.IntValue == 9 &&
            loadedScythe is { CurrentDamage: 25, IncreasedDamage: 12 } &&
            loadedScythe.DynamicVars.Damage.IntValue == 25, $"persistent counters changed at seed {valueSeed}");
    }

    private static void CheckPreview(CardModel card, int valueSeed, string context)
    {
        Check(CardQuality.Of(card) == null && CardQuality.State(card) is { Ticket: 0, ValueSeed: var stored } &&
            stored == valueSeed && card.ToSerializable().Props!.ints!.All(property => property.name != CardQuality.Key),
            context + " leaked a quality or omitted the public base value");
    }

    private static void Upgrade(CardModel card)
    {
        card.UpgradeInternal();
        card.FinalizeUpgradeInternal();
    }

    private static void Same(CardModel expected, CardModel actual, string context)
    {
        string expectedValues = Fingerprint(expected);
        string actualValues = Fingerprint(actual);
        var expectedRoll = CardQuality.State(expected);
        var actualRoll = CardQuality.State(actual);
        Check(expectedRoll == actualRoll && expectedValues == actualValues,
            $"{context}: {expectedValues} / seed {expectedRoll?.ValueSeed} vs {actualValues} / seed {actualRoll?.ValueSeed}");
    }
}
