using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Events;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using SpireShuffle;
using static Program;

internal static class ItemValueChecks
{
    private static DynamicVarSet Fields(AbstractModel model) => model switch
    {
        RelicModel r => r.DynamicVars,
        PotionModel p => p.DynamicVars,
        _ => throw new ArgumentException("Expected relic or potion")
    };

    private static string Values(AbstractModel model) => string.Join(",",
        Fields(model).Where(p => p.Value is not StringVar).Select(p => $"{p.Key}={p.Value.BaseValue}"));

    private static void Same(AbstractModel first, AbstractModel second, string path) =>
        Check(first.Id == second.Id && ItemValues.Seed(first) == ItemValues.Seed(second) &&
            Values(first) == Values(second), $"{path} {first.Id}: {Values(first)} vs {Values(second)}");

    private static int Expected(decimal amount, int rate) =>
        Math.Max(1, (int)Math.Round(amount * rate / 100m, MidpointRounding.AwayFromZero));

    internal static void Test()
    {
        Check(ModEntry.RelicValuesActive && ModEntry.PotionValuesActive, "item patches did not load");
        Catalog<RelicModel>();
        Catalog<PotionModel>();
        OfferAndSave();
        Gold();
        ChestAndPeers();
        MushroomOptions();
        Toggle();
        Console.WriteLine("ITEMS PASS reward, purchase, starting relic, gold, canonical isolation, chest, mushrooms, peers and settings");
    }

    private static void Catalog<T>() where T : AbstractModel
    {
        int total = 0, affected = 0, stats = 0;
        foreach (var model in ModelDb.All.OfType<T>())
        {
            ++total;
            // Simulate opening the compendium before obtaining the item.
            string original = Values(model);
            var item = model.MutableClone();
            var fields = Fields(item);
            var allowed = fields.Where(p => ItemFields.CanRoll(item, p.Key, p.Value)).Select(p => p.Key).ToHashSet();
            if (allowed.Count == 0) continue;
            ++affected;
            stats += allowed.Count;
            const int seed = 743057;
            ItemValues.Restore(item, seed);
            foreach (var (name, variable) in Fields(model))
            {
                if (variable is StringVar) continue;
                decimal expected = allowed.Contains(name)
                    ? Expected(variable.BaseValue, RunValues.Rate(seed, name)) : variable.BaseValue;
                if (item is TheBoot && name == "DamageThreshold")
                    expected = Fields(item)["DamageMinimum"].BaseValue - 1;
                Check(Fields(item)[name].BaseValue == expected,
                    $"bad {item.Id}.{name}: {Fields(item)[name].BaseValue} vs {expected}");
            }
            string rolled = Values(item);
            ItemValues.Restore(item, 222);
            Check(ItemValues.Seed(item) == seed && Values(item) == rolled && Values(model) == original,
                $"item reroll or shared prototype {item.Id}");
            var clone = item.MutableClone();
            Same(item, clone, "mutable copy");
            Fields(clone)[allowed.First()].BaseValue++;
            Check(Values(item) == rolled && Values(model) == original, $"shared clone fields {item.Id}");
        }
        Check(affected > (typeof(T) == typeof(RelicModel) ? 160 : 35), "missing item coverage");
        Console.WriteLine($"ITEM CATALOG PASS type={typeof(T).Name} total={total} affected={affected} fields={stats}");
    }

    private static void OfferAndSave()
    {
        var (player, _) = ClaimChecks.Start("ITEM-PRIZE");
        ItemValues.Start(player.RunState);
        var starter = player.Relics.OfType<BurningBlood>().Single();
        int starting = ItemValues.Seed(starter);
        ItemValues.Start(player.RunState);
        Check(starting > 1 && ItemValues.Seed(starter) == starting, "starter roll");
        var coin = ModelDb.Relic<OldCoin>().ToMutable();
        var reward = ApiVariants.Reward(coin, player);
        int seed = ItemValues.Seed(coin), gold = player.Gold;
        int shown = coin.DynamicVars.Gold.IntValue;
        reward.Populate();
        Check(seed > 1 && ItemValues.Seed(coin) == seed && shown == Expected(300, RunValues.Rate(seed, "Gold")),
            "predetermined relic preview");
        Check(reward.SelectUnsynchronized().GetAwaiter().GetResult() && reward.ClaimedRelic == coin &&
            ItemValues.Seed(coin) == seed && player.Gold - gold == shown, "Old Coin payout differs from preview");
        var wire = new PacketWriter();
        wire.Write(coin.ToSerializable());
        var reader = new PacketReader();
        reader.Reset(wire.Buffer);
        Same(coin, RelicModel.FromSerializable(reader.Read<SerializableRelic>()), "relic packet");
        Check(reader.BitPosition == wire.BitPosition, "relic packet alignment");

        var canonical = ModelDb.Potion<BlockPotion>();
        var first = new PotionReward(canonical.ToMutable(), player);
        var next = new PotionReward(canonical.ToMutable(), player);
        int firstSeed = ItemValues.Seed(first.Potion);
        int secondSeed = ItemValues.Seed(next.Potion);
        Check(firstSeed > 1 && secondSeed > 1 && firstSeed != secondSeed && canonical.DynamicVars.Block.IntValue == 12,
            "two bottles shared a seed or changed the catalog");
        first.Populate();
        Check(first.SelectUnsynchronized().GetAwaiter().GetResult() && next.SelectUnsynchronized().GetAwaiter().GetResult(),
            "potion reward claim");
        Check(ItemValues.Seed(first.Potion) == firstSeed && ItemValues.Seed(next.Potion) == secondSeed,
            "potion claim lost the roll");
        var snapshot = new SerializableRun { Players = [player.ToSerializable()] };
        var data = SaveManager.FromJson<SerializableRun>(SaveManager.ToJson(snapshot)).SaveData!;
        var restored = Player.FromSerializable(data.Players.Single());
        Same(coin, restored.Relics.OfType<OldCoin>().Single(), "saved coin");
        Same(starter, restored.Relics.OfType<BurningBlood>().Single(), "saved starter");
        Same(first.Potion!, restored.Potions.First(), "first bottle");
        Same(next.Potion!, restored.Potions.Last(), "second bottle");

        var (buyer, _) = ClaimChecks.Start("ITEM-SHOP");
        var inventory = MerchantInventory.CreateForNormalMerchant(buyer);
        var anchor = ModelDb.Relic<Anchor>().ToMutable();
        var oil = ModelDb.Potion<FyshOil>().ToMutable();
        var relic = new MerchantRelicEntry(anchor, buyer);
        var potion = new MerchantPotionEntry(oil, buyer);
        int a = ItemValues.Seed(anchor), b = ItemValues.Seed(oil);
        Check(a > 1 && b > 1 && anchor.DynamicVars.Block.IntValue == Expected(10, RunValues.Rate(a, "Block")) &&
            oil.DynamicVars["StrengthPower"].IntValue == Expected(1, RunValues.Rate(b, "StrengthPower")) &&
            oil.DynamicVars["DexterityPower"].IntValue == Expected(1, RunValues.Rate(b, "DexterityPower")),
            "missing shop values");
        Check(relic.OnTryPurchaseUnsynchronized(inventory, true).GetAwaiter().GetResult() &&
            potion.OnTryPurchaseUnsynchronized(inventory, true).GetAwaiter().GetResult() &&
            buyer.Relics.Contains(anchor) && buyer.Potions.Contains(oil) && a == ItemValues.Seed(anchor) &&
            b == ItemValues.Seed(oil), "purchase changed the offer");
        Console.WriteLine($"ITEM PAYOUT PASS OldCoin={shown} BlockPotion={first.Potion!.DynamicVars.Block.IntValue}," +
            $"{next.Potion!.DynamicVars.Block.IntValue} Anchor={anchor.DynamicVars.Block.IntValue} FyshOil={Values(oil)}");
    }

    private static void Gold()
    {
        var (player, _) = ClaimChecks.Start("NORMAL-GOLD");
        var run = player.RunState;
        var results = new HashSet<int>();
        for (int i = 0; i < 256; ++i)
        {
            var gold = new GoldReward(60, 60, player);
            BattleGold.Mark(gold, run, i);
            gold.Populate();
            int roll = Streams.Room(run, RunHealth.Vary(run, $"gold/{i}")).NextInt(10, 1001);
            Check(gold.Amount == Expected(60, roll), "battle gold multiplier");
            results.Add(gold.Amount);
        }
        Check(results.Min() < 30 && results.Max() > 550, "gold still capped at 120");
        var unmarked = new GoldReward(60, 60, player);
        unmarked.Populate();
        Check(unmarked.Amount == 60, "non-battle gold changed");
    }

    private static void ChestAndPeers()
    {
        int previous = 0;
        for (int peer = 0; peer < 2; ++peer)
        {
            var run = NewRun("SHARED-CHEST", 2);
            RunHealth.Remember(run, 1800000000, shared: true);
            run.AddVisitedMapCoord(new MapCoord(2, 5));
            run.PushRoom(new TreasureRoom(0));
            RelicModel display = ModelDb.Relic<Anchor>();
            TreasurePreview.Before(ref display, run);
            var awarded = ModelDb.Relic<Anchor>().ToMutable();
            run.Players[peer].AddRelicInternal(awarded, silent: true);
            Check(display.IsMutable && ItemValues.Seed(display) > 1, "chest preview missing");
            Same(display, awarded, "chest award");
            Check(peer == 0 || ItemValues.Seed(display) == previous, "chest roll depended on winner");
            previous = ItemValues.Seed(display);
        }
    }

    private static void MushroomOptions()
    {
        foreach (var canonical in new RelicModel[] { ModelDb.Relic<BigMushroom>(), ModelDb.Relic<FragrantMushroom>() })
        {
            var run = NewRun("MUSHROOMS");
            var player = run.Players[0];
            run.AddVisitedMapCoord(new MapCoord(1, 2));
            run.PushRoom(new EventRoom(ModelDb.Event<HungryForMushrooms>()));
            var preview = canonical.ToMutable();
            preview.Owner = player;
            var awarded = canonical.ToMutable();
            player.AddRelicInternal(awarded, silent: true);
            Check(ItemValues.Seed(preview) > 1, "mushroom preview missing");
            Same(preview, awarded, "mushroom event");
        }
    }

    private static void Toggle()
    {
        var (owner, _) = ClaimChecks.Start("ITEM-OPTIONS");
        var setter = AccessTools.PropertySetter(typeof(ModEntry), "Config");
        var saved = ModEntry.Config;
        try
        {
            foreach (bool relics in new[] { false, true })
            foreach (bool potions in new[] { false, true })
            {
                setter.Invoke(null, [Options.Parse([$"RandomRelicValues={relics}", $"RandomPotionValues={potions}",
                    "RandomCardValues=false", "CardQuality=false", "ShuffleRelics=false", "MixedPotions=false"])]);
                var item = new MerchantRelicEntry(ModelDb.Relic<Anchor>().ToMutable(), owner);
                var vial = new MerchantPotionEntry(ModelDb.Potion<FirePotion>().ToMutable(), owner);
                Check((ItemValues.Seed(item.Model) > 1) == relics && (ItemValues.Seed(vial.Model) > 1) == potions,
                    "item options coupled to other settings");
            }
            var old = RelicModel.FromSerializable(new SerializableRelic { Id = ModelDb.Relic<Anchor>().Id });
            owner.AddRelicInternal(old, silent: true);
            Check(ItemValues.Seed(old) == 0 && old.DynamicVars.Block.IntValue == 10, "unmarked old relic changed");
        }
        finally { setter.Invoke(null, [saved]); }
    }

    internal static async Task UsePotions(Player player)
    {
        var context = new ThrowingPlayerChoiceContext();
        var block = ModelDb.Potion<BlockPotion>().ToMutable();
        var reward = new PotionReward(block, player);
        int shown = block.DynamicVars.Block.IntValue;
        Check(ItemValues.Seed(block) > 1 && await reward.SelectUnsynchronized(), "block bottle not awarded");
        int before = player.Creature.Block;
        await block.OnUseWrapper(context, player.Creature);
        Check(!player.Potions.Contains(block) && player.Creature.Block - before == shown, "block potion effect mismatch");
        var energy = ModelDb.Potion<EnergyPotion>().ToMutable();
        player.AddPotionInternal(energy, silent: true);
        int gain = energy.DynamicVars.Energy.IntValue;
        int start = player.PlayerCombatState!.Energy;
        await energy.OnUseWrapper(context, player.Creature);
        Check(!player.Potions.Contains(energy) && player.PlayerCombatState.Energy - start == gain,
            "energy potion effect mismatch");
        Console.WriteLine($"POTION USE PASS block={shown} energy={gain}");
    }
}
