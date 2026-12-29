using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.UI;
using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Cards;

namespace SpireShuffle;

internal static partial class CardStats
{
    // CardsVar is also used for discards, exhaust choices and generated
    // tokens. EnergyVar may describe a price or a threshold. Only boost
    // known draw/gain effects, never all variables of these two types.
    private static readonly HashSet<string> Draws = new(StringComparer.Ordinal)
    {
        "Acrobatics","Adrenaline","Backflip","BattleTrance","BigBang","BrightestFlame","BurningPact",
        "Constellation","Coolheaded","DecisionsDecisions","DeepStretch","DrumOfBattle","Encore","Expertise","Fetch",
        "Finesse","FlashOfSteel","Ftl","Glimmer","Glow","Impatience","Joy","KiHop","MasterOfStrategy",
        "MachineLearning","Vicious","MinionStrike","Modded","Neurosurge","Offering","Overclock","Parse","PhotonCut","PommelStrike",
        "Prophesize","Reboot","Reflex","RocketPunch","Rummage","Scourge","Scrape","ShrugItOff","Skim",
        "SpoilsOfBattle","SweepingBeam","ThinkingAhead","WahChoKi","WheelOfFortune","Wrest"
    };
    private static readonly HashSet<string> Gains = new(StringComparer.Ordinal)
    {
        "Adrenaline","Alignment","BelieveInYou","BigBang","Bloodletting","BorrowedTime","BowSmack",
        "BrightestFlame","ChargeBattery","Constellation","Convergence","Delay","DrumOfBattle","Encore",
        "EnergySurge","EpicRetrieval","ForgottenRitual","Fuel","Hegemony","Invoke","Joy","KiRest","KiWhip",
        "Friendship","Yah","Luminesce","Neurosurge","Offering","Outmaneuver","Production","RefineBlade","Relax","Restlessness",
        "Scavenge","Sidestep","Sunder","Supercritical","Tactician","Turbo","WahKi","Wisp"
    };

    private static int Scale(int amount, decimal percent) =>
        Math.Max(1, (int)decimal.Round(amount * percent / 100m, 0, MidpointRounding.AwayFromZero));

    private static bool Resource(string type) => Draws.Contains(type) || Gains.Contains(type) ||
        type is "Prepared" or "HiddenDaggers" or "Compost" or "Automation" or "HuddleUp" or "Dredge";

    // Preserve the v1.3 selection predicate for old saved rolls.
    internal static bool CanImprove(CardModel card)
    {
        var original = ModelDb.GetById<CardModel>(card.Id);
        string type = card.GetType().Name;
        var cost = original.EnergyCost;
        if (!cost.CostsX && cost.Canonical > 0 && (cost.Canonical > 1 || !Resource(type))) return true;
        bool paid = !cost.CostsX && cost.Canonical > 0;
        foreach (var (name, value) in original.DynamicVars)
        {
            if (value.BaseValue <= 0 || value.BaseValue != decimal.Truncate(value.BaseValue)) continue;
            if (value is DamageVar or OstyDamageVar or BlockVar or ExtraDamageVar or SummonVar or ForgeVar) return true;
            if (value is CalculationBaseVar && original.DynamicVars.Values.Any(v => v is CalculatedDamageVar or CalculatedBlockVar)) return true;
            if (value is HpLossVar && value.IntValue > 1) return true;
            if (paid && ((value is CardsVar && Draws.Contains(type)) || (value is EnergyVar && Gains.Contains(type)))) return true;
            if (name is "StrengthPower" or "DexterityPower" or "FocusPower" or "PoisonPower" or "WeakPower" or
                "VulnerablePower" or "DoomPower" or "AimPower" or "StrengthLoss" or "EnemyStrengthLoss" or
                "PanacheDamage" || (name == "Power" && type is "Rage" or "Expose" or "Monologue")) return true;
        }
        return false;
    }

    private static int Price(QualityRoll roll, int cost, bool resource)
    {
        if (cost < 0) return 0;
        if (roll.Rank == 0 && roll.CostRoll < 25 && cost < 3) return 1;
        if (cost == 0 || (cost == 1 && resource)) return 0;
        int chance = roll.Rank switch { 0 => 0, 1 => 5, 2 => 15, 3 => 30, 4 => 55, _ => 100 };
        return roll.CostRoll < chance ? -1 : 0;
    }

    private static void ApplyLegacy(CardModel card, QualityRoll roll)
    {
        // Use deltas from the pristine card. Upgrade, enchantment and
        // temporary combat modifiers remain independent of the roll.
        var vars = card.DynamicVars;
        var original = ModelDb.GetById<CardModel>(card.Id).DynamicVars;
        var cost = card.EnergyCost;
        string type = card.GetType().Name;
        bool resource = Resource(type);
        int price = cost.CostsX ? 0 : Price(roll, cost.Canonical, resource);
        // A late acquisition may already have a native permanent zero-cost
        // enchantment. Reload applies that enchantment after the quality.
        if (price != 0 && card.Enchantment?.GetType().Name != "TezcatarasEmber")
            cost.SetCustomBaseCost(Math.Max(0, cost.GetWithModifiers(CostModifiers.None) + price));
        bool allowBonus = !cost.CostsX && cost.Canonical + price > 0 && price >= 0;
        int extra = roll.Rank switch
        {
            0 when roll.Secondary < 45 => -1,
            >= 4 when allowBonus => 1,
            3 when allowBonus && roll.Secondary < 60 => 1,
            2 when allowBonus && roll.Secondary < 25 => 1,
            _ => 0
        };

        int percent = roll.Percent;
        int oldHits = 1, hits = 1;
        if (original.TryGetValue("HitCount", out var hit) &&
            hit.GetType().Name is "HitCountVar" or "DynamicVar" or "IntVar" && hit.IntValue > 1 &&
            original.Values.Any(v => v is DamageVar or OstyDamageVar))
        {
            oldHits = hit.IntValue;
            hits = Math.Clamp(Scale(oldHits, Math.Clamp(percent, 50, 150)),
                (oldHits + 1) / 2, oldHits * 3 / 2);
        }
        // One damage budget for all hits. Never multiply a rolled hit
        // count by a second independent full-strength per-hit multiplier.
        decimal hitRate = percent * (decimal)oldHits / hits;
        bool formula = original.Values.Any(v => v is CalculatedDamageVar or CalculatedBlockVar);
        foreach (var (name, variable) in original)
        {
            if (variable.BaseValue <= 0m || variable.BaseValue != decimal.Truncate(variable.BaseValue) ||
                !vars.TryGetValue(name, out var target)) continue;
            int value = variable.IntValue;
            int next = variable switch
            {
                _ when name == "HitCount" && oldHits > 1 => hits,
                DamageVar or OstyDamageVar => Scale(value, hitRate),
                BlockVar or ExtraDamageVar => Scale(value, percent),
                CalculationBaseVar when formula => Scale(value, percent),
                CardsVar when name == "Cards" && Draws.Contains(type) => Math.Max(1, value + extra),
                EnergyVar when name == "Energy" && Gains.Contains(type) => Math.Max(1, value + extra),
                HpLossVar => Scale(value, Math.Clamp(200 - percent, 50, 150)),
                _ when name == "PlayerStrengthLoss" || (type == "Friendship" && name == "StrengthPower") =>
                    Scale(value, Math.Clamp(200 - percent, 50, 150)),
                SummonVar or ForgeVar => Scale(value, Math.Clamp(percent, 50, 150)),
                _ when name is "StrengthPower" or "DexterityPower" or "FocusPower" or "DoomPower" or "AimPower"
                    or "StrengthLoss" or "EnemyStrengthLoss" || (name == "Power" && type == "Monologue") =>
                    Scale(value, Math.Clamp(percent, 50, 150)),
                _ when name == "PanacheDamage" || (name == "Power" && type is "Rage" or "Expose") =>
                    Scale(value, Math.Clamp(percent, 50, 200)),
                _ when name is "PoisonPower" or "WeakPower" or "VulnerablePower" =>
                    Scale(value, Math.Clamp(percent, 50, 200)),
                _ => value
            };
            if (next != value) target.BaseValue += next - value;
        }
        // Refresh cached formula bases without marking a new card as upgraded.
        foreach (var computed in vars.Values.OfType<CalculatedVar>()) computed.SetOwner(card);
    }
}

// Native UpdateTitleLabel resets the font when pooled cards are reused.
// Change only the displayed text. Sorting and effect comparisons still
// use the original localized model name.
[HarmonyPatch(typeof(NCard), "UpdateTitleLabel")]
internal static class QualityColor
{
    internal static string Caption(QualityRoll roll, string name, string? original = null)
    {
        // Run history includes the native stack count, e.g. "2x 打击+".
        // Keep the prefix attached to the card name, after the count.
        int index = !string.IsNullOrEmpty(original) && name.EndsWith(original, StringComparison.Ordinal)
            ? name.Length - original.Length : 0;
        return name.Insert(index, roll.Name + "·");
    }
    private static readonly string[] Colors = ["#C1C4CB", "#FFF8EA", "#81CBFF", "#DEA0FF", "#FFD151", "#FF7A75"];
    internal static Godot.Color Tint(int rank) => new(Colors[rank]);

    [HarmonyPostfix]
    private static void After(NCard __instance)
    {
        if (__instance.Visibility != ModelVisibility.Visible || __instance.Model is not { } card ||
            CardQuality.Of(card) is not { } roll) return;
        Decorate(__instance.GetNodeOrNull<MegaCrit.Sts2.addons.mega_text.MegaLabel>("%TitleLabel"), roll);
    }

    internal static void Decorate(MegaCrit.Sts2.addons.mega_text.MegaLabel? label, QualityRoll roll, string? original = null)
    {
        if (label == null) return;
        label.SetTextAutoSize(Caption(roll, label.Text, original));
        label.AddThemeColorOverride("font_color", Tint(roll.Rank));
    }
}
