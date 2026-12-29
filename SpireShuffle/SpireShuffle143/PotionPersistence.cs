using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Game.Sync;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Saves.Runs;

namespace SpireShuffle;

internal static class PotionPersistence
{
    internal static readonly Type[] Patches =
    [
        typeof(SavePotion), typeof(LoadPotion), typeof(JsonMetadata), typeof(PotionPacket),
        typeof(ClaimPacket), typeof(ReceiveClaim)
    ];

    private const string SeedProperty = "spire_shuffle_potion_seed";
    private const int SeedBitCount = 30;
    private sealed record Seed(int Value);
    private static readonly ConditionalWeakTable<SerializablePotion, Seed> seeds = new();

    private static int ValidSeed(int seed) => seed is >= 2 and <= 1_000_000_000 ? seed : 0;
    private static int GetSeed(SerializablePotion potion) =>
        seeds.TryGetValue(potion, out var seed) ? seed.Value : 0;
    private static void SetSeed(SerializablePotion potion, int seed)
    {
        seed = ValidSeed(seed);
        if (seed > 0) seeds.AddOrUpdate(potion, new Seed(seed));
        else seeds.Remove(potion);
    }

    private static void WriteSeed(PacketWriter writer, int seed)
    {
        seed = ValidSeed(seed);
        writer.WriteBool(seed > 0);
        if (seed > 0) writer.WriteInt(seed, SeedBitCount);
    }

    private static int ReadSeed(PacketReader reader) =>
        reader.ReadBool() ? ValidSeed(reader.ReadInt(SeedBitCount)) : 0;

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.ToSerializable))]
    private static class SavePotion
    {
        [HarmonyPostfix]
        private static void After(PotionModel __instance, SerializablePotion __result) =>
            SetSeed(__result, ItemValues.Seed(__instance));
    }

    [HarmonyPatch(typeof(PotionModel), nameof(PotionModel.FromSerializable))]
    private static class LoadPotion
    {
        [HarmonyPostfix]
        private static void After(SerializablePotion __0, PotionModel __result) =>
            ItemValues.Restore(__result, GetSeed(__0));
    }

    [HarmonyPatch]
    private static class JsonMetadata
    {
        [HarmonyTargetMethod]
        private static MethodBase Target() => ItemSaveMetadata.Target<SerializablePotion>();

        [HarmonyPostfix]
        private static void After(JsonTypeInfo __result)
        {
            var property = __result.CreateJsonPropertyInfo(typeof(int), SeedProperty);
            property.Get = value => GetSeed((SerializablePotion)value);
            property.Set = (value, seed) => SetSeed((SerializablePotion)value, (int)seed!);
            property.ShouldSerialize = (_, seed) => (int)seed! > 0;
            __result.Properties.Add(property);
        }
    }

    [HarmonyPatch(typeof(SerializablePotion))]
    private static class PotionPacket
    {
        // The gameplay mod version is checked in the lobby before snapshots
        // are exchanged. The original slot index still occupies four bits.
        [HarmonyPatch(nameof(SerializablePotion.Serialize)), HarmonyPostfix]
        private static void Write(SerializablePotion __instance, PacketWriter __0) => WriteSeed(__0, GetSeed(__instance));

        [HarmonyPatch(nameof(SerializablePotion.Deserialize)), HarmonyPostfix]
        private static void Read(SerializablePotion __instance, PacketReader __0) => SetSeed(__instance, ReadSeed(__0));
    }

    [HarmonyPatch(typeof(RewardObtainedMessage))]
    private static class ClaimPacket
    {
        [HarmonyPatch(nameof(RewardObtainedMessage.Serialize)), HarmonyPostfix]
        private static void Write(ref RewardObtainedMessage __instance, PacketWriter __0)
        {
            if (__instance.rewardType == RewardType.Potion)
                WriteSeed(__0, ItemValues.Seed(__instance.potionModel!));
        }

        [HarmonyPatch(nameof(RewardObtainedMessage.Deserialize)), HarmonyPostfix]
        private static void Read(ref RewardObtainedMessage __instance, PacketReader __0)
        {
            if (__instance.rewardType != RewardType.Potion) return;
            int seed = ReadSeed(__0);
            if (seed == 0 && __instance.wasSkipped) return;
            var potion = __instance.potionModel!.ToMutable();
            ItemValues.Restore(potion, seed);
            __instance.potionModel = potion;
        }
    }

    [HarmonyPatch(typeof(RewardSynchronizer), "HandleRewardObtainedMessage")]
    private static class ReceiveClaim
    {
        [HarmonyTranspiler]
        private static IEnumerable<CodeInstruction> Route(IEnumerable<CodeInstruction> instructions)
        {
            var body = instructions.ToList();
            var vanilla = AccessTools.Method(typeof(PotionModel), nameof(PotionModel.ToMutable));
            var conversion = body.SingleOrDefault(instruction => instruction.Calls(vanilla)) ??
                throw new MissingMethodException(typeof(PotionModel).FullName, nameof(PotionModel.ToMutable));
            conversion.opcode = OpCodes.Call;
            conversion.operand = AccessTools.Method(typeof(ReceiveClaim), nameof(KeepRoll));
            return body;
        }

        private static PotionModel KeepRoll(PotionModel potion) => potion.IsMutable ? potion : potion.ToMutable();
    }
}

internal static class ItemRewardPersistence
{
    internal static readonly Type[] Patches = [typeof(SaveOffer), typeof(LoadOffer), typeof(JsonMetadata), typeof(OfferPacket)];
    private static readonly ConditionalWeakTable<SerializableReward, SerializablePotion> potions = new();
    private static readonly ConditionalWeakTable<SerializableReward, SerializableRelic> relics = new();

    [HarmonyPatch(typeof(Reward), nameof(Reward.ToSerializable))]
    private static class SaveOffer
    {
        [HarmonyPostfix]
        private static void After(Reward __instance, SerializableReward __result)
        {
            switch (__instance)
            {
                case PotionReward { Potion: { } potion } when ItemValues.Seed(potion) > 0:
                    potions.AddOrUpdate(__result, potion.ToSerializable(0));
                    break;
                case RelicReward { Relic: { } relic } when ItemValues.Seed(relic) > 0:
                    relics.AddOrUpdate(__result, relic.ToSerializable());
                    break;
            }
        }
    }

    [HarmonyPatch(typeof(Reward), nameof(Reward.FromSerializable))]
    private static class LoadOffer
    {
        [HarmonyPrefix]
        private static bool Before(SerializableReward __0, Player __1, ref Reward __result)
        {
            if (__0.RewardType == RewardType.Potion && potions.TryGetValue(__0, out var potion))
            {
                __result = new PotionReward(PotionModel.FromSerializable(potion), __1);
                return false;
            }
            if (__0.RewardType != RewardType.Relic || !ApiVariants.HasPreset) return true;
            if (!relics.TryGetValue(__0, out var relic))
            {
                if (__0.PredeterminedModelId == ModelId.none) return true;
                relic = new SerializableRelic { Id = __0.PredeterminedModelId };
            }
            // Restore the snapshot before the constructor runs the offer hook.
            __result = ApiVariants.Reward(RelicModel.FromSerializable(relic), __1);
            return false;
        }
    }

    [HarmonyPatch]
    private static class JsonMetadata
    {
        [HarmonyTargetMethod]
        private static MethodBase Target() => ItemSaveMetadata.Target<SerializableReward>();

        [HarmonyPostfix]
        private static void After(JsonTypeInfo __result)
        {
            Add(__result, "spire_shuffle_potion_offer", RewardType.Potion, potions);
            Add(__result, "spire_shuffle_relic_offer", RewardType.Relic, relics);
        }

        private static void Add<T>(JsonTypeInfo info, string name, RewardType kind,
            ConditionalWeakTable<SerializableReward, T> snapshots) where T : class
        {
            var property = info.CreateJsonPropertyInfo(typeof(T), name);
            property.Get = value => snapshots.TryGetValue((SerializableReward)value, out var offer) ? offer : null;
            property.Set = (value, offer) =>
            {
                if (offer is T item) snapshots.AddOrUpdate((SerializableReward)value, item);
            };
            property.ShouldSerialize = (value, offer) => ((SerializableReward)value).RewardType == kind && offer != null;
            info.Properties.Add(property);
        }
    }

    [HarmonyPatch(typeof(SerializableReward))]
    private static class OfferPacket
    {
        [HarmonyPatch(nameof(SerializableReward.Serialize)), HarmonyPostfix]
        private static void Write(SerializableReward __instance, PacketWriter __0)
        {
            switch (__instance.RewardType)
            {
                case RewardType.Potion:
                    WriteOffer(__instance, __0, potions);
                    break;
                case RewardType.Relic:
                    WriteOffer(__instance, __0, relics);
                    break;
            }
        }

        [HarmonyPatch(nameof(SerializableReward.Deserialize)), HarmonyPostfix]
        private static void Read(SerializableReward __instance, PacketReader __0)
        {
            potions.Remove(__instance);
            relics.Remove(__instance);
            if (__instance.RewardType is not (RewardType.Potion or RewardType.Relic) || !__0.ReadBool()) return;
            if (__instance.RewardType == RewardType.Potion) potions.Add(__instance, __0.Read<SerializablePotion>());
            else relics.Add(__instance, __0.Read<SerializableRelic>());
        }

        private static void WriteOffer<T>(SerializableReward reward, PacketWriter writer,
            ConditionalWeakTable<SerializableReward, T> snapshots) where T : class, IPacketSerializable
        {
            bool populated = snapshots.TryGetValue(reward, out var offer);
            writer.WriteBool(populated);
            if (populated) writer.Write(offer!);
        }
    }
}

internal static class ItemSaveMetadata
{
    internal static MethodBase Target<T>()
    {
        const string name = "MegaCrit.Sts2.Core.Saves.MegaCritSerializerContext";
        var context = typeof(SerializablePotion).Assembly.GetType(name, throwOnError: true)!;
        var method = AccessTools.DeclaredMethod(context, "Create_" + typeof(T).Name, [typeof(JsonSerializerOptions)]);
        if (method == null || method.ReturnType != typeof(JsonTypeInfo<T>))
            throw new MissingMethodException(context.FullName, "Create_" + typeof(T).Name);
        return method;
    }
}
