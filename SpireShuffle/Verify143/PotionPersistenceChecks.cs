using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Models.Potions;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.Saves;
using MegaCrit.Sts2.Core.Saves.Runs;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

internal static class PotionPersistenceChecks
{
    internal static void Test()
    {
        var player = Player.CreateForNewRun<Ironclad>(UnlockState.all, 1);
        var canonical = ModelDb.Potion<BlockPotion>();
        var first = canonical.ToMutable();
        var second = canonical.ToMutable();
        ItemValues.Restore(first, 2);
        ItemValues.Restore(second, 1_000_000_000);
        var blank = new SerializablePotion { Id = canonical.Id, SlotIndex = 1 };
        SerializablePotion[] potions = [first.ToSerializable(0), blank, second.ToSerializable(2)];
        var pending = (SwordOfStone)ModelDb.Relic<SwordOfStone>().ToMutable();
        pending.ElitesDefeated = 1;
        ItemValues.Restore(pending, 695731);
        var populated = ApiVariants.Reward(pending, player).ToSerializable();
        // A populated random offer has no predetermined ID in native data.
        populated.PredeterminedModelId = ModelId.none;
        SerializableReward[] rewards =
        [
            new PotionReward(first, player).ToSerializable(),
            new PotionReward(player).ToSerializable(),
            populated,
            new RelicReward(player).ToSerializable(),
            new SerializableReward { RewardType = RewardType.Relic, PredeterminedModelId = ModelDb.Relic<Anchor>().Id },
            new GoldReward(41, player).ToSerializable()
        ];

        var snapshot = new SerializableRun
        {
            Players = [new SerializablePlayer { Potions = [.. potions] }],
            PreFinishedRoom = new SerializableRoom
            {
                RoomType = RoomType.Event,
                ExtraRewards = new() { [player.NetId] = [.. rewards] }
            }
        };
        var json = SaveManager.ToJson(snapshot);
        var restored = SaveManager.FromJson<SerializableRun>(json).SaveData!;
        CheckSlots(restored.Players[0].Potions, first, second);
        CheckOffers(restored.PreFinishedRoom!.ExtraRewards[player.NetId], player, first, pending);

        var writer = new PacketWriter();
        foreach (var potion in potions) writer.Write(potion);
        foreach (var reward in rewards) writer.Write(reward);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        CheckSlots(potions.Select(_ => reader.Read<SerializablePotion>()).ToArray(), first, second);
        CheckOffers(rewards.Select(_ => reader.Read<SerializableReward>()).ToArray(), player, first, pending);
        Check(reader.BitPosition == writer.BitPosition, "potion snapshot and offer packet alignment");

        writer = new PacketWriter();
        var bare = canonical.ToMutable();
        var location = new RunLocation(0, null, null);
        foreach (var potion in new[] { first, bare, second })
            writer.Write(new RewardObtainedMessage
            {
                rewardType = RewardType.Potion, potionModel = potion, location = location, wasSkipped = false
            });
        writer.Write(new RewardObtainedMessage
        {
            rewardType = RewardType.Gold, goldAmount = 41, location = location, wasSkipped = false
        });
        reader.Reset(writer.Buffer);
        Same(ReadClaim(reader).potionModel!, first, "first claimed potion");
        var unrolled = ReadClaim(reader).potionModel;
        Check(unrolled is { IsMutable: true } && ItemValues.Seed(unrolled) == 0, "legacy claimed potion");
        Same(ReadClaim(reader).potionModel!, second, "second claimed potion");
        Check(ReadClaim(reader).goldAmount == 41 && reader.BitPosition == writer.BitPosition,
            "potion claim packet alignment");
    }

    private static RewardObtainedMessage ReadClaim(PacketReader reader)
    {
        RewardObtainedMessage result = default;
        result.Deserialize(reader);
        return result;
    }

    private static void CheckSlots(IReadOnlyList<SerializablePotion> potions, PotionModel first, PotionModel second)
    {
        Check(potions.Select(p => p.SlotIndex).SequenceEqual([0, 1, 2]), "potion slots on restore");
        Same(PotionModel.FromSerializable(potions[0]), first, "first saved potion");
        Check(ItemValues.Seed(PotionModel.FromSerializable(potions[1])) == 0, "legacy saved potion");
        Same(PotionModel.FromSerializable(potions[2]), second, "second saved potion");
    }

    private static void CheckOffers(IReadOnlyList<SerializableReward> rewards, Player player, PotionModel first,
        SwordOfStone pending)
    {
        var offer = (PotionReward)Reward.FromSerializable(rewards[0], player);
        Same(offer.Potion!, first, "saved potion offer");
        Check(Reward.FromSerializable(rewards[1], player) is PotionReward { IsPopulated: false },
            "empty saved potion offer");
        var relicOffer = (RelicReward)Reward.FromSerializable(rewards[2], player);
        Check(relicOffer.Relic is SwordOfStone sword && ItemValues.Seed(sword) == ItemValues.Seed(pending) &&
            sword.ElitesDefeated == pending.ElitesDefeated &&
            sword.DynamicVars["Elites"].BaseValue == pending.DynamicVars["Elites"].BaseValue, "saved relic offer");
        Check(Reward.FromSerializable(rewards[3], player) is RelicReward { IsPopulated: false },
            "empty saved relic offer");
        Check(Reward.FromSerializable(rewards[4], player) is RelicReward { Relic: Anchor anchor } &&
            ItemValues.Seed(anchor) == 0 && anchor.DynamicVars.Block.IntValue == 10, "legacy preset relic offer");
        Check(rewards[5].RewardType == RewardType.Gold && rewards[5].GoldAmount == 41, "saved gold reward");
    }

    private static void Same(PotionModel actual, PotionModel expected, string label)
    {
        Check(actual.IsMutable && actual.Id == expected.Id && ItemValues.Seed(actual) == ItemValues.Seed(expected) &&
            actual.DynamicVars.Select(v => (v.Key, v.Value.BaseValue))
                .SequenceEqual(expected.DynamicVars.Select(v => (v.Key, v.Value.BaseValue))), label);
    }
}
