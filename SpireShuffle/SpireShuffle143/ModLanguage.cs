using Godot;
using HarmonyLib;
using MegaCrit.Sts2.Core.Localization;
using MegaCrit.Sts2.Core.Modding;
using MegaCrit.Sts2.Core.Nodes.Screens.ModdingScreen;

namespace SpireShuffle;

// Read the game's selected language, independently on each client. None of
// the localized text or the active language is stored in a save or RNG key.
internal static class ModLanguage
{
    private static readonly string[] chinese = ["劣质", "普通", "优良", "史诗", "传说", "神话"];
    private static readonly string[] english = ["Poor", "Normal", "Fine", "Epic", "Legendary", "Mythic"];
    internal static bool UseEnglish(string? code) => !string.IsNullOrEmpty(code) &&
        !code.StartsWith("zh", StringComparison.OrdinalIgnoreCase);
    internal static bool English => UseEnglish(LocManager.Instance?.Language);
    internal static string Tier(int rank, bool inEnglish) => (inEnglish ? english : chinese)[rank];
    internal static string SeedLabel => English ? "Card seed " : "数值种子 ";
    internal const string Title = "Super Random  ·  SpireShuffle";
    internal const string Summary =
        "Roll 10% to 1000% for card stats and costs, adjustable relic and potion effects, enemy attacks, " +
        "base Energy each turn and combat Gold. Each quality tier has a pickup sound. Legendary and Mythic cards scatter flames. " +
        "Roaming bosses roll 1 to 999 HP. Act bosses roll up to 1500 HP, starting at 200, 300 or 600 by act. " +
        "Includes mixed decks, rewards, shops, events and four challenge seeds.";
}

// Change only our own visible menu labels. Never alter the manifest read by
// the loader, the multiplayer handshake, or another mod's settings entry.
[HarmonyPatch(typeof(NModMenuRow), "_Ready")]
internal static class LocalizedModRow
{
    [HarmonyPostfix]
    private static void After(NModMenuRow __instance)
    {
        if (__instance.Mod?.manifest?.id == ModEntry.Id && ModLanguage.English &&
            __instance.GetNodeOrNull<RichTextLabel>("Title") is { } label)
            label.Text = ModLanguage.Title;
    }
}

[HarmonyPatch(typeof(NModInfoContainer), nameof(NModInfoContainer.Fill))]
internal static class LocalizedModDetails
{
    [HarmonyPostfix]
    private static void After(NModInfoContainer __instance, Mod __0)
    {
        var manifest = __0?.manifest;
        if (manifest?.id != ModEntry.Id || !ModLanguage.English) return;
        if (__instance.GetNodeOrNull<RichTextLabel>("ModTitle") is { } title)
            title.Text = ModLanguage.Title;
        if (__instance.GetNodeOrNull<RichTextLabel>("ModDescription") is { } body &&
            !string.IsNullOrWhiteSpace(manifest.description))
            body.Text = body.Text.Replace(manifest.description, ModLanguage.Summary, StringComparison.Ordinal);
    }
}
