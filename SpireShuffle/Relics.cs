using System.Runtime.CompilerServices;
using RuntimeBridge;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Entities.Relics;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Relics;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

internal static class Relics
{
    private static readonly Lazy<RelicModel[]> all = new(() => ModelDb.AllRelics
        .Where(r => r.GetType().Assembly == typeof(RelicModel).Assembly &&
            r.Rarity != RelicRarity.None && r is not (DeprecatedRelic or Circlet))
        .OrderBy(r => r.Id.Entry, StringComparer.Ordinal).ToArray());

    internal static IEnumerable<RelicModel> All => all.Value;

    // The treasure screen does not await AfterObtained. Only use passive
    // relics there, so no sub-rewards can appear after leaving the room.
    internal static bool Passive(RelicModel relic) =>
        relic.GetType().GetMethod(nameof(RelicModel.AfterObtained))?.DeclaringType == typeof(RelicModel);

    internal static bool Eligible(RelicModel relic, Player player, bool shared = false)
    {
        IRunState run = player.RunState;
        if (relic.Rarity == RelicRarity.None || relic is DeprecatedRelic or Circlet ||
            (!relic.IsStackable && player.GetRelicById(relic.Id) != null) ||
            !relic.IsAllowed(run)) return false;
        if (shared && !Passive(relic)) return false;

        // Preserve prerequisites even for normally event-only rewards.
        switch (relic)
        {
            case NeowsTalisman or LeafyPoultice:
                return OpeningChoices.HasTargets(relic, player);
            case GoldenCompass: // Instantly regenerates the current map, stranding visited coordinates.
                return false;
            case FurCoat:
                // Its native combat hook compares coordinates across acts.
                return run.Players.Count == 1 && run.CurrentActIndex == run.Acts.Count - 1 &&
                    run.Map.GetAllMapPoints().Any(p => p.coord.row > (run.CurrentMapCoord?.row ?? 0) &&
                    p.PointType is MapPointType.Monster or MapPointType.Elite && !p.Quests.Any(q => q is FurCoat));
            case LavaRock:
                return run.CurrentActIndex == 0 && run.CurrentMapPoint?.PointType != MapPointType.Boss;
            case PaelsTooth:
                return player.Deck.Cards.Count(c => c.IsRemovable && c.IsUpgradable) >= PaelsTooth.cardsCount;
            case Kaleidoscope or ScrollBoxes:
                return relic.IsAllowedAtNeow(player);
            case Byrdpip:
                return player.Deck.Cards.Any(c => c is ByrdonisEgg) && !player.Relics.Any(r => r.AddsPet);
            case var _ when relic.GetType().Name == "Byrdine":
                return player.Deck.Cards.Any(c => c is ByrdSwoop) && !player.HasEventPet();
            case var _ when RestingPet.IsPet(relic):
                return RestingPet.Available && !player.HasEventPet();
            case PaelsLegion:
                return !player.HasEventPet();
            case ArchaicTooth:
                return player.Deck.Cards.Any(c => c is Bash or Neutralize or Unleash or FallingStar or Dualcast ||
                    c.GetType().Name == "FoolishShot");
            case TouchOfOrobas touch:
                var starter = player.Relics.FirstOrDefault(r => r.Rarity == RelicRarity.Starter);
                if (starter == null) return false;
                var upgrade = touch.GetUpgradedStarterRelic(starter);
                return upgrade is not Circlet && player.GetRelicById(upgrade.Id) == null;
            case LargeCapsule:
                return player.Character.CardPool.AllCards.Any(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(CardTag.Strike)) &&
                       player.Character.CardPool.AllCards.Any(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(CardTag.Defend));
            default:
                return true;
        }
    }

    internal static RelicModel? Prepare(RelicModel canonical, Player player, Rng rng)
    {
        var item = canonical.ToMutable();
        switch (item)
        {
            case SeaGlass glass:
                var chars = player.UnlockState.Characters.Where(c => c.Id != player.Character.Id)
                    .OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToArray();
                glass.CharacterId = (chars.Length == 0 ? player.Character : rng.Pick(chars)).Id;
                break;
            case ArchaicTooth tooth:
                if (!tooth.SetupForPlayer(player)) return null;
                break;
            case TouchOfOrobas touch:
                if (!touch.SetupForPlayer(player)) return null;
                break;
            case DustyTome tome:
                var cards = player.Character.CardPool.GetUnlockedCards(player.UnlockState, player.RunState.CardMultiplayerConstraint)
                    .Where(c => c.Rarity == CardRarity.Ancient && !ArchaicTooth.TranscendenceCards.Contains(c))
                    .OrderBy(c => c.Id.Entry, StringComparer.Ordinal).ToArray();
                if (cards.Length == 0) return null;
                tome.AncientCard = rng.Pick(cards).Id;
                break;
            case var _ when RestingPet.IsPet(item):
                if (!RestingPet.TryPrepare(item)) return null;
                break;
        }
        return item;
    }

    internal static RelicModel? Roll(Player player, Rng rng, ISet<ModelId> seen)
    {
        var candidates = All.Where(r => !seen.Contains(r.Id) && Eligible(r, player)).ToList();
        while (candidates.Count > 0)
        {
            int index = rng.NextInt(candidates.Count);
            var candidate = candidates[index];
            candidates.RemoveAt(index);
            try
            {
                var value = Prepare(candidate, player, rng);
                if (value != null) return value;
            }
            catch (Exception ex)
            {
                Log.Warn($"[SpireShuffle] Cannot prepare {candidate.Id.Entry} in this run. {ex.Message}");
            }
        }
        return null;
    }
}

// A mixed deck has no basic Strike or Defend. In particular Leafy
// Poultice would still take 12 max HP even when it transforms zero cards.
// This hook also covers choices created by Neow's Bones.
[HarmonyPatch(typeof(RelicModel), nameof(RelicModel.IsAllowedAtNeow))]
internal static class OpeningChoices
{
    internal static bool HasTargets(RelicModel relic, Player owner)
    {
        if (relic is not (NeowsTalisman or LeafyPoultice)) return true;
        bool Has(CardTag tag)
        {
            var basics = owner.Deck.Cards.Where(c => c.Rarity == CardRarity.Basic && c.Tags.Contains(tag));
            return relic is NeowsTalisman
                ? basics.LastOrDefault()?.IsUpgradable == true
                : basics.FirstOrDefault()?.IsRemovable == true;
        }
        return Has(CardTag.Strike) && Has(CardTag.Defend);
    }

    [HarmonyPostfix]
    private static void Check(RelicModel __instance, Player __0, ref bool __result)
    {
        if (__result && ModEntry.Config.ShuffleStartingDeck)
            __result = HasTargets(__instance, __0);
    }
}

// Vanilla Wuppy tries to summon into any CombatRoom, including the already
// dismantled battle behind its rewards. Only defer that summon for our own
// fully initialized drops. The next BeforeCombatStart summons it normally.
[HarmonyPatch]
internal static class RestingPet
{
    internal static readonly Type? Kind = GameApi.Find("Models.Relics.Wuppy");
    private static readonly System.Reflection.PropertyInfo? Max = Kind?.GetProperty("MaxHp");
    private static readonly System.Reflection.PropertyInfo? Current = Kind?.GetProperty("CurrentHp");
    private static readonly System.Reflection.FieldInfo? Life = Kind?.GetField("strongHp");
    private static readonly ConditionalWeakTable<RelicModel, object> RewardPets = new();
    internal static bool Installed { get; set; }
    internal static bool Available => Installed && Max?.CanWrite == true && Current?.CanWrite == true &&
        Life?.FieldType == typeof(int);
    internal static bool IsPet(RelicModel item) => Kind?.IsInstanceOfType(item) == true;

    internal static bool TryPrepare(RelicModel pet)
    {
        if (!Available || Life?.GetValue(null) is not int hp || hp <= 0) return false;
        Max!.SetValue(pet, hp);
        Current!.SetValue(pet, hp);
        RewardPets.Add(pet, new object());
        return true;
    }

    [HarmonyTargetMethod]
    private static System.Reflection.MethodBase? Target() =>
        Kind?.GetMethod(nameof(RelicModel.AfterObtained), System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.DeclaredOnly);

    [HarmonyPrefix]
    private static bool Before(RelicModel __instance, ref Task __result)
    {
        if (!RewardPets.Remove(__instance) || __instance.Owner.RunState.CurrentRoom is not CombatRoom) return true;
        __result = Task.CompletedTask;
        return false;
    }
}
