using System.Reflection;
using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Nodes.Screens;

namespace SpireShuffle;

[HarmonyPatch]
internal static class BenefitText
{
    // Both normal and upgrade views call this overload. Keep vanilla markup,
    // localized costs, statuses and automatic number coloring intact.
    [HarmonyTargetMethod]
    private static MethodBase Target() => AccessTools.GetDeclaredMethods(typeof(CardModel)).Single(
        m => m.Name == nameof(CardModel.GetDescriptionForPile) && m.ReturnType == typeof(string)
            && m.GetParameters().Length == 3);

    [HarmonyPostfix]
    private static void After(CardModel __instance, ref string __result)
    {
        if (CardQuality.State(__instance) is { ValueSeed: > 0 })
            __result = PrintedNumbers(__instance, __result);
        string note = QualityBenefits.For(__instance).Describe();
        if (note.Length == 0) return;
        var text = "[gold]" + note + "[/gold]";
        __result = string.IsNullOrWhiteSpace(__result) ? text : __result + "\n" + text;
    }

    // In some game builds these lines contain a literal even though OnPlay
    // consumes a DynamicVar. Only change known fixed phrases on those cards.
    // This never drives combat calculations or touches shared localization.
    internal static string PrintedNumbers(CardModel card, string text)
    {
        switch (card.GetType().Name)
        {
            case "Adrenaline": case "Backflip": case "Ftl":
            case "Finesse": case "FlashOfSteel": case "Slimed":
                if (!card.DynamicVars.TryGetValue("Cards", out var draw)) break;
                int count = draw.IntValue;
                string noun = count == 1 ? "card" : "cards";
                int literal = card.GetType().Name is "Adrenaline" or "Backflip" ? 2 : 1;
                string word = literal == 1 ? "card" : "cards";
                return text.Replace($"抽{literal}张牌", $"抽{count}张牌")
                    .Replace($"抽 {literal} 張牌", $"抽 {count} 張牌")
                    .Replace($"Draw {literal} {word}", $"Draw {count} {noun}")
                    .Replace($"draw {literal} {word}", $"draw {count} {noun}");
            case "Reave": case "GraveWarden":
                if (!card.DynamicVars.TryGetValue("Cards", out var souls) || souls.IntValue == 1) break;
                return text.Replace("将一张[gold]灵魂", $"将{souls.IntValue}张[gold]灵魂")
                    .Replace("將一張[gold]靈魂", $"將 {souls.IntValue} 張[gold]靈魂")
                    .Replace("Add a [gold]Soul[/gold]", $"Add {souls.IntValue} [gold]Souls[/gold]")
                    .Replace("Add a [gold]Soul+[/gold]", $"Add {souls.IntValue} [gold]Souls+[/gold]");
            case "Quietus":
                if (!card.DynamicVars.TryGetValue("QuietusPower", out var shots)) break;
                string times = $"{shots.IntValue}倍";
                return text.Replace("两倍", times).Replace("雙倍", times).Replace("三倍", times)
                    .Replace("deals double damage", $"deals {shots.IntValue}× damage")
                    .Replace("deals triple damage", $"deals {shots.IntValue}× damage");
            case "MeteorShower":
                if (!card.DynamicVars.TryGetValue("VulnerablePower", out var vuln) ||
                    !card.DynamicVars.TryGetValue("WeakPower", out var weak) || vuln.IntValue == weak.IntValue) break;
                return text.Replace("[/gold]和[gold]易伤", $"[/gold]和{vuln.IntValue}层[gold]易伤")
                    .Replace("[/gold]和[gold]易傷", $"[/gold]和 {vuln.IntValue} 層[gold]易傷")
                    .Replace("and [gold]Vulnerable", $"and {vuln.IntValue} [gold]Vulnerable");
        }
        return text;
    }
}

[HarmonyPatch(typeof(NDeckViewScreen), "_Ready")]
internal static class DeckValueSeed
{
    [HarmonyPostfix]
    private static void After(NDeckViewScreen __instance, Player ____player)
    {
        if (!ModEntry.Config.RandomCardValues || ____player?.RunState is not { } run ||
            __instance.GetNodeOrNull<RichTextLabel>("%BottomLabel") is not { } info) return;
        info.Text += "    [color=#efcb80]" + ModLanguage.SeedLabel + RunValues.For(run) + "[/color]";
    }
}
