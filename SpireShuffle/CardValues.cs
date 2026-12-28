using HarmonyLib;
using System.Reflection;
using MegaCrit.Sts2.Core.Entities.Cards;
using RuntimeBridge;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace SpireShuffle;

internal static partial class CardStats
{
    // "Cards" can mean a draw, a generated count, a selection constraint,
    // or even a trigger threshold. Never expand a fixed-size choice dialog.
    private static readonly HashSet<string> MoreCards = new(StringComparer.Ordinal)
    {
        "BladeOfInk","BladeDance","BladeSymphony","CloakAndDagger","UpMySleeve",
        "BundleOfJoy","GuidingStar","PaleBlueDot","Plot","SpectrumShift","CaptureSpirit",
        "Prepared","HuddleUp","JackOfAllTrades","Jackpot","Metamorphosis","MightyShield",
        "MightyWeapon","DualWield","TheFool","TheHermit","TheHierophant","TheHighPriestess",
        "TheStar","TheSun","TheWorld","Soul","Demesne","GraveWarden","GlimpseBeyond",
        "BeatDown","Catastrophe","Ensemble","SorrowfulStrike","Ecstasy",
        "Dredge","CallOfTheVoid","Jest","HiddenDaggers","Charge","ForegoneConclusion",
        "PactsEnd","MakeItSo","DrainPower","Pagestorm","KiChant","Entropy","Purity",
        "SeekerStrike","NeowsFury","Reave"
    };
    private static readonly HashSet<string> MoreEnergy = new(StringComparer.Ordinal)
    {
        "Pyre","Compost","Automation","TheEmperor","TheStar","TheSun","Demesne",
        "ExpectAFight","RightHandHand","Melancholy","Orbit","HeavenlyDrill","BansheesCry"
    };

    private enum Kind { Fixed, Direct, Damage, HitCount, Moderate, Debuff, Draw, Energy, Loss, Base }

    private static bool Native(CardModel card) => card.GetType().Assembly == typeof(CardModel).Assembly;

    private static Kind Effect(CardModel original, string name, DynamicVar field)
    {
        if (field.BaseValue <= 0 || field.BaseValue != decimal.Truncate(field.BaseValue) ||
            field.BaseValue > 1000000 || field is CalculatedVar) return Kind.Fixed;
        string type = original.GetType().Name;
        // These variables have their own persistent or scripted state.
        if (type is "GeneticAlgorithm" or "TheScythe")
            return name == "Increase" ? Kind.Moderate : Kind.Fixed;
        if (type == "ShowOff") return name == "ShowOffPower" ? Kind.Moderate : Kind.Fixed;
        if (type is "MadScience" or "SovereignBlade" or "DeprecatedCard") return Kind.Fixed;

        if (original.Type == CardType.Status)
        {
            if (name == "Damage" && type is "Burn" or "Infection" or "Wither" or "Toxic") return Kind.Base;
            if (name == "HpLoss" && type == "Beckon") return Kind.Base;
            if (name == "Energy" && type == "Void") return Kind.Base;
            if (name == "Cards" && type == "Slimed") return Kind.Base;
            if (name is "MindRotPower" or "SlothPower" or "WasteAwayPower") return Kind.Base;
            return Kind.Fixed;
        }
        if (original.Type == CardType.Curse)
            return name is "Damage" or "HpLoss" or "Gold" or "WeakPower" or "Frail" ? Kind.Base : Kind.Fixed;
        if (original.Type == CardType.Quest) return name == "Gold" ? Kind.Base : Kind.Fixed;

        if (name == "HitCount" && field.GetType().Name is "HitCountVar" or "IntVar" or "DynamicVar" &&
            original.DynamicVars.Values.Any(v => v is DamageVar or OstyDamageVar)) return Kind.HitCount;
        if (field is DamageVar or OstyDamageVar) return Kind.Damage;
        // These hidden multipliers implement "equal to current X". Changing
        // them would make the printed text false. They receive a plain benefit.
        if (field is ExtraDamageVar && type is "BodySlam" or "Protector" or "TimesUp" or "Unleash" or "GoldAxe" or "MindBlast")
            return Kind.Fixed;
        if (field is BlockVar or ExtraDamageVar or HealVar) return Kind.Direct;
        if (field is CalculationBaseVar && original.DynamicVars.Values.Any(v => v is CalculatedDamageVar or CalculatedBlockVar))
            return Kind.Direct;
        if (field is CalculationExtraVar && original.DynamicVars.Values.Any(v => v is CalculatedDamageVar or CalculatedBlockVar))
            return Kind.Base;
        if (field is CardsVar && name == "Cards" && (Draws.Contains(type) || MoreCards.Contains(type)))
            return Draws.Contains(type) ? Kind.Draw : Kind.Base;
        if (field is EnergyVar && name == "Energy" && (Gains.Contains(type) || MoreEnergy.Contains(type)))
            return Gains.Contains(type) ? Kind.Energy : Kind.Base;
        if (field is HpLossVar || name is "PlayerStrengthLoss" or "EnemyStrength" or "WraithFormPower"
            or "BiasedCognitionPower" or "NeurosurgePower" or "Sadness" ||
            (type == "Friendship" && name == "StrengthPower") ||
            (type == "Hyperbeam" && name == "FocusPower") ||
            (type == "BrightestFlame" && name == "MaxHp")) return Kind.Loss;
        // Radiate prints a star icon here. Its hit count sums the actual
        // stars gained in combat, without reading this icon's value.
        if (field is StarsVar && type == "Radiate") return Kind.Fixed;
        if (field is SummonVar or ForgeVar or MaxHpVar or StarsVar ||
            name is "StrengthPower" or "DexterityPower" or "FocusPower" or "DoomPower" or "AimPower"
            or "StrengthLoss" or "EnemyStrengthLoss" or "ThornsPower" or "PlatingPower" or "VigorPower"
            or "DamageBack" or "PoisonPerTurn" or "BlockOnExhaust" or "ExtraBlock" or "Threshold" or "Increase")
            return Kind.Moderate;
        if (name is "PoisonPower" or "WeakPower" or "VulnerablePower" or "PanacheDamage" or "BombDamage")
            return Kind.Debuff;
        if (name == "Power" && type is "Rage" or "Expose" or "Monologue" or "Shockwave" or "Uppercut" or "FeelNoPain" or "Putrefy" or "TheEmpress" or "HobblingShot" or "Nail" or "Stampede")
            return Kind.Moderate;
        if (name is "Shivs" or "Gold" or "StarsPerTurn" or "BlockForStars" or
            "StarNextTurn" or "OrbSlots" or "AimMultiplier" or "DoomThreshold"
            or "PlayMax" or "PutBack" or "Turns" or "EncorePower" or "DebilitatePower")
            return Kind.Base;
        if (field is RepeatVar && type is "BouncingFlask" or "Chaos" or "Hibernate" or "Capacitor" or "IceLance" or "Quadcast" or "Refract" or "TheMagician" or "DeathsDoor" or "Quiver" or "ConsumingShadow")
            return Kind.Base;
        // Explicit amounts only. Avoid boolean powers, timers, sequence indices
        // and scripted counters that track progress between combats.
        if (name is "CrimsonMantlePower" or "CrueltyPower" or "InfernoPower" or "JuggernautPower"
            or "AccuracyPower" or "CorrosiveWavePower" or "ConcoctPower" or "PhantomBladesPower"
            or "SerpentFormPower" or "SpeedsterPower" or "StranglePower" or "BlackHolePower" or "ParryPower"
            or "CalcifyPower" or "DanseMacabrePower" or "LethalityPower" or "SicEmPower" or "SleightOfFleshPower"
            or "CoolantPower" or "HailstormPower" or "LightningRodPower" or "SmokestackPower" or "ThunderPower"
            or "AllIsWellPower" or "StretchPower" or "ChoBarbsPower" or "CoveringFirePower" or "DislikeYouPower"
            or "ExplosiveArrowsPower" or "HiddenRootsPower" or "HoningPower" or "LullabyPower" or "QuietusPower"
            or "Attacks" or "Skills" or "Accelerant" or "AfterimagePower" or "CorrosiveWave" or "EnvenomPower"
            or "SneakyPower" or "IntangiblePower" or "ArsenalPower" or "StarNextTurnPower" or "SwordSagePower"
            or "VoidFormPower" or "CountdownPower" or "DevourLifePower" or "SentryModePower" or "BufferPower"
            or "FeralPower" or "ImitationLearningPower" or "IterationPower" or "OneForAllPower" or "StormPower"
            or "Joy" or "EnnuiPower" or "KiVersePower" or "MotifPower" or "SimpletonPower" or "Replay" or "PrepTimePower"
            or "SerratedArrowsPower" or "SongPathPower" or "ViolentChordPower" or "RollingBoulderPower")
            return Kind.Moderate;
        return Kind.Fixed;
    }

    private static readonly Dictionary<Type,bool> numerical = new();
    internal static bool HasEffect(CardModel card)
    {
        if (!Native(card)) return false;
        var type = card.GetType();
        lock (numerical)
        {
            if (!numerical.TryGetValue(type, out bool result))
            {
                var original = ModelDb.GetById<CardModel>(card.Id);
                result = original.DynamicVars.Any(v => Effect(original, v.Key, v.Value) != Kind.Fixed);
                numerical[type] = result;
            }
            return result;
        }
    }

    private static int Rolled(QualityRoll? roll, string field, int amount) =>
        roll is not { ValueSeed: > 1 } || amount <= 0 ? amount : Scale(amount, roll.Rate(field));

    internal static int ShownCost(CardModel card, QualityRoll? roll)
    {
        var cost = card.EnergyCost;
        if (cost.CostsX || cost.Canonical < 0) return cost.Canonical;
        return Rolled(roll, "EnergyCost", cost.Canonical);
    }

    private static int ResultCost(CardModel card, QualityRoll? roll)
    {
        int amount = ShownCost(card, roll);
        if (roll is not { Graded:true, ValueSeed:>0 } || amount < 0 || card.EnergyCost.CostsX ||
            card.Type is not (CardType.Attack or CardType.Skill or CardType.Power)) return amount;
        // Preserve free cards and X costs. A rolled positive cost is the
        // starting point for any surcharge or discount, never the reverse.
        if (card.EnergyCost.Canonical == 0 && amount == 0) return 0;
        return Math.Max(0, amount + Price(roll, amount, Resource(card.GetType().Name)));
    }

    private static int Result(Kind kind, string key, int original, QualityRoll? q, bool paid, decimal hitRatio)
    {
        int amount = Rolled(q, key, original);
        if (q is not { Graded:true } || kind == Kind.Base) return amount;
        int pct = q.Percent;
        int bonus = q.Rank switch
        {
            0 when q.Secondary < 45 => -1,
            >= 4 when paid => 1,
            3 when paid && q.Secondary < 60 => 1,
            2 when paid && q.Secondary < 25 => 1,
            _ => 0
        };
        return kind switch
        {
            Kind.HitCount => Math.Clamp(Scale(amount, Math.Clamp(pct, 50, 150)), (amount + 1) / 2, amount * 3 / 2),
            Kind.Damage => Scale(amount, pct * hitRatio),
            Kind.Direct => Scale(amount, pct),
            Kind.Moderate => Scale(amount, Math.Clamp(pct, 50, 150)),
            Kind.Debuff => Scale(amount, Math.Clamp(pct, 50, 200)),
            Kind.Loss => Scale(amount, Math.Clamp(200 - pct, 50, 150)),
            Kind.Draw or Kind.Energy => Math.Max(1, amount + bonus),
            _ => amount
        };
    }

    // Start from the printed model exactly once. Adjust by the difference
    // between visible preview and final results so upgrades/local modifiers
    // survive acquisition, copies, deserialization and downgrade.
    internal static void Apply(CardModel card, QualityRoll roll, QualityRoll? prior = null)
    {
        if (!Native(card)) return;
        if (roll.ValueSeed == 0)
        {
            if (prior is { Graded:false }) Adjust(card, null, prior);
            if (CardQuality.CanScale(card)) ApplyLegacy(card, roll);
            return;
        }
        Adjust(card, roll, prior);
    }

    // These native upgrades subtract from a positive printed amount.
    // Scale the upgraded *base* with the same roll. For example a 50% roll
    // on 20 gold becomes 10, and the upgraded 10 becomes 5, never a divisor of 0.
    internal static int Reduction(CardModel card, string key) => (card.GetType().Name, key) switch
    {
        ("MyShinies", "Gold") => -10,
        ("TheHangedMan", "HpLoss") => -3,
        ("Friendship", "StrengthPower") => -1,
        _ => 0
    };

    internal static void RebaseReduction(CardModel card, QualityRoll roll)
    {
        var orig = ModelDb.GetById<CardModel>(card.Id);
        foreach (var (key, printed) in orig.DynamicVars)
        {
            int change = Reduction(card, key);
            if (change == 0 || !card.DynamicVars.TryGetValue(key, out var field)) continue;
            var kind = Effect(orig, key, printed);
            if (kind == Kind.Fixed || printed.IntValue + change < 1) continue;
            int rolled = Result(kind, key, printed.IntValue, roll, false, 1m);
            int upgraded = Result(kind, key, printed.IntValue + change, roll, false, 1m);
            field.BaseValue += upgraded - rolled - change;
        }
    }

    internal static bool HasNativeGrowth(CardModel card) =>
        card.GetType().Name is "GeneticAlgorithm" or "TheScythe" or "ShowOff";

    // Star costs use the game's own setter. Keep X and temporary costs intact.
    // A card with two prices gets only one quality discount, on energy first.
    private static readonly Action<CardModel, int>? setStars =
        typeof(CardModel).GetProperty("BaseStarCost")?.GetSetMethod(true)?.CreateDelegate<Action<CardModel, int>>();

    private static void AdjustStars(CardModel card, QualityRoll? next, QualityRoll? prior)
    {
        if (setStars == null || card.HasStarCostX || card.CanonicalStarCost <= 0) return;
        int Stars(QualityRoll? q)
        {
            int amount = Rolled(q, "StarCost", card.CanonicalStarCost);
            if (q is not { Graded:true, ValueSeed: > 0 } || card.EnergyCost.Canonical > 0 || card.EnergyCost.CostsX)
                return amount;
            return Math.Max(0, amount + Price(q, amount, Resource(card.GetType().Name)));
        }
        int change = Stars(next) - Stars(prior);
        if (change != 0) setStars(card, Math.Max(0, card.BaseStarCost + change));
    }

    private static void Adjust(CardModel card, QualityRoll? next, QualityRoll? prior)
    {
        if (card.GetType().Name is "MadScience" or "DeprecatedCard") return;
        var orig = ModelDb.GetById<CardModel>(card.Id);
        var vars = card.DynamicVars;
        int from = ResultCost(card, prior), to = ResultCost(card, next);
        int current = card.EnergyCost.GetWithModifiers(CostModifiers.None);
        if (!card.EnergyCost.CostsX && from != to && current >= 0 &&
            card.Enchantment?.GetType().Name != "TezcatarasEmber")
            card.EnergyCost.SetCustomBaseCost(Math.Max(0, current + to - from));

        AdjustStars(card, next, prior);
        bool paid = to > 0 && to >= ShownCost(card, next) && !card.EnergyCost.CostsX;
        decimal ratio = 1m;
        if (orig.DynamicVars.TryGetValue("HitCount", out var hits) &&
            Effect(orig, "HitCount", hits) == Kind.HitCount && next is { Graded:true })
        {
            int count = Rolled(next,"HitCount", hits.IntValue);
            int final = Result(Kind.HitCount, "HitCount", hits.IntValue, next, paid, 1m);
            ratio = (decimal)count / final;
        }
        foreach (var (key, printed) in orig.DynamicVars)
        {
            var kind = Effect(orig, key, printed);
            if (kind == Kind.Fixed || !vars.TryGetValue(key, out var field)) continue;
            int original = printed.IntValue + (card.IsUpgraded ? Reduction(card, key) : 0);
            // DemesnePower uses one amount for both the extra draw and
            // the Energy. Its two printed variables must agree on all screens.
            string fieldKey = key == "Energy" && orig.GetType().Name == "Demesne" ? "Cards" : key;
            int old = Result(kind, fieldKey, original, prior, false, 1m);
            int value = Result(kind, fieldKey, original, next, paid, ratio);
            if (value != old) field.BaseValue += value - old;
        }
        foreach (var computed in vars.Values.OfType<CalculatedVar>()) computed.SetOwner(card);
    }
}

// Persistent growth cards override AfterDowngraded without calling base.
// Refresh only their price and future growth, keeping earned totals intact.
[HarmonyPatch(typeof(CardModel), nameof(CardModel.DowngradeInternal))]
internal static class GrowthDowngrade
{
    [HarmonyPostfix]
    private static void After(CardModel __instance)
    {
        if (CardStats.HasNativeGrowth(__instance) && CardQuality.State(__instance) is { ValueSeed: > 0 } roll)
            CardStats.Apply(__instance, roll);
    }
}

// Run after the three native reductions, before the game recomputes previews.
[HarmonyPatch]
internal static class ReducedNumbers
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> Targets()
    {
        foreach (string name in new[] { "MyShinies", "TheHangedMan", "Friendship" })
        {
            var type = GameApi.Find("Models.Cards." + name);
            if (type != null && AccessTools.DeclaredMethod(type, "OnUpgrade", Type.EmptyTypes) is { } method)
                yield return method;
        }
    }

    [HarmonyPostfix]
    private static void After(CardModel __instance)
    {
        if (CardQuality.State(__instance) is { ValueSeed: > 0 } roll)
            CardStats.RebaseReduction(__instance, roll);
    }
}
