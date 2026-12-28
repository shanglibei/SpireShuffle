using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Random;
using MegaCrit.Sts2.Core.Rewards;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

internal static class ApiVariants
{
    // Custom and Dread used the same numeric enum value on different branches.
    internal static bool Dread(IRunState run) => run.GameMode.ToString() == "Dread";
    internal static bool Blitz(IRunState run) => run.GameMode.ToString() == "Blitz";

    private static readonly MethodInfo? dominion = typeof(EncounterModel).GetMethod("GetDominion", Type.EmptyTypes);
    internal static bool HasDominion(EncounterModel encounter) => dominion?.Invoke(encounter, null) != null;

    private static readonly MethodInfo? allowed =
        typeof(CardModel).GetMethod("IsAllowedInRun", [typeof(IRunState)]);
    internal static bool Allowed(CardModel card, IRunState run) =>
        allowed == null || allowed.Invoke(card, [run]) is true;

    // Both signatures produce the same native, already-populated reward.
    private static readonly ConstructorInfo? preset = typeof(RelicReward).GetConstructor(
        [typeof(RelicModel), typeof(Player), typeof(Rng)]) ??
        typeof(RelicReward).GetConstructor([typeof(RelicModel), typeof(Player)]);
    internal static bool HasPreset => preset != null;
    internal static RelicReward Reward(RelicModel item, Player player)
    {
        if (preset == null) throw new MissingMethodException("RelicReward");
        return (RelicReward)preset.Invoke(preset.GetParameters().Length == 3 ? [item, player, null] : [item, player]);
    }
}
