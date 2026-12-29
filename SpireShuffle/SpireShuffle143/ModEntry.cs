using System.Globalization;
using HarmonyLib;
using RuntimeBridge;
using MegaCrit.Sts2.Core.Entities.Merchant;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Modding;

namespace SpireShuffle;

[ModInitializer(nameof(Initialize))]
public static class ModEntry
{
    public const string Id = "SpireShuffle";
    internal static Options Config { get; private set; } = new();

    internal static bool QualityActive { get; private set; }
    internal static bool RelicValuesActive { get; private set; }
    internal static bool PotionValuesActive { get; private set; }
    internal static bool ChallengesActive { get; private set; }
    internal static bool SharedTimeActive { get; private set; }
    internal static string DisabledGroups { get; private set; } = "";

    public static void Initialize()
    {
        Config = Options.Load();
        var plan = new PatchPlan(Id);
        if (plan.Install("run-start", typeof(RunHealth)))
            SharedTimeActive = plan.Install("co-op-start", typeof(JoinSession), typeof(ExitSession),
                typeof(SendStart), typeof(EnterTogether));
        plan.Install("co-op-settings", typeof(LobbySettings));
        plan.Install("localized-menu", typeof(LocalizedModRow), typeof(LocalizedModDetails));
        if (plan.Install("turn-energy", typeof(TurnEnergy)))
            plan.Install("energy-forecast", typeof(EnergyForecast));
        QualityActive = plan.Install("card-quality", typeof(RegisterQuality), typeof(SaveQuality),
            typeof(LoadQuality), typeof(CopyQuality), typeof(DowngradeQuality), typeof(OfferQuality),
            typeof(AcquiredQuality), typeof(TransformQuality));
        if (QualityActive)
        {
            plan.Install("quality-pickup", typeof(PickupQuality));
            plan.Install("combat-values", typeof(CombatValues));
            plan.Install("reduced-values", typeof(ReducedNumbers), typeof(GrowthDowngrade));
            if (plan.Install("quality-benefits", QualityTriggers.Patches))
            {
                plan.Install("quality-choices", typeof(ChosenStatus));
                plan.Install("quality-text", typeof(BenefitText));
            }
            plan.Install("value-seed", typeof(DeckValueSeed));
            plan.Install("quality-color", typeof(QualityColor));
            plan.Install("quality-effects", typeof(CardFrameHooks), typeof(ReleaseFrame), typeof(ReuseFrame));
            plan.Install("quality-maul", typeof(MaulQuality));
            plan.Install("quality-bundles", typeof(BundleQuality));
            plan.Install("quality-history", typeof(QualityHistory), typeof(HistoryCaption));
        }
        plan.Install("starting-deck", typeof(OpeningDeck), typeof(OpeningChoices));
        if (plan.Install("item-values", typeof(CopyItemValues), typeof(StartingItemValues)))
        {
            plan.Install("item-offer-saves", ItemRewardPersistence.Patches);
            RelicValuesActive = plan.Install("relic-values", typeof(RelicPersistence), typeof(ReceiveRelic));
            if (RelicValuesActive)
            {
                plan.Install("relic-offers", typeof(RelicOffers));
                plan.Install("shop-relic-values", typeof(ShopRelicValues));
                plan.Install("treasure-values", typeof(TreasurePreview));
            }
            PotionValuesActive = ItemValues.SupportsPotionCopies && plan.Install("potion-values",
                [.. PotionPersistence.Patches, typeof(ReceivePotion)]);
            if (!ItemValues.SupportsPotionCopies) plan.Skipped.Add("potion-values");
            if (PotionValuesActive)
            {
                plan.Install("potion-offers", typeof(PotionOffers));
                plan.Install("shop-potion-values", typeof(ShopPotionValues));
            }
        }
        bool fights = plan.Install("map-combat", typeof(ChooseBattle), typeof(RoomCategory), typeof(RestoreBattle));
        if (fights)
        {
            plan.Install("act-bosses", typeof(EndBosses));
            plan.Install("health", typeof(EnemyHealth));
            plan.Install("enemy-attack", typeof(EnemyAttack));
            plan.Install("revival", typeof(SubsequentForms));
            plan.Install("transformations", typeof(SecondaryHp));
            plan.Install("phase-audio", typeof(ElitePhaseCue));
            plan.Install("act-audio", typeof(LocalMusic));
            plan.Install("history", typeof(HistoryIcon));
            plan.Install("map-icons", typeof(EliteMarker));
            plan.Install("top-bar", typeof(ElitePreview));
            if (GameApi.BlitzIcon != null) plan.Install("blitz-icons", typeof(BlitzMarker));
        }
        bool events = plan.Install("events", typeof(EventSelection));
        ChallengesActive = fights && events && plan.Install("parasite", typeof(SoloParasite));
        if (RestingPet.Kind != null) RestingPet.Installed = plan.Install("pet", typeof(RestingPet));
        if (fights)
        {
            plan.Install("battle-rewards", typeof(BattleLoot), typeof(ExtraLoot), typeof(ClaimGuard));
            plan.Install("gold-values", typeof(BattleGold));
            plan.Install("tutorial", typeof(FirstRunLoot));
        }
        plan.Install("cards", typeof(MixedCards), typeof(MixedCandidates));
        if (GameApi.BlitzIcon != null) plan.Install("blitz-cards", typeof(BlitzCards));
        plan.Install("potions", typeof(MixedPotions), typeof(PotionSource));
        plan.Install("shop-cards", typeof(ShopCards));
        var modernShop = typeof(MerchantInventory).GetMethods(System.Reflection.BindingFlags.Public |
            System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static |
            System.Reflection.BindingFlags.Instance).Any(m => m.Name == "GetDefaultRelicEntries");
        plan.Install("shop-relics", modernShop ? typeof(ShopRelics) : typeof(LegacyShopRelics));
        plan.Install("shop-refills", typeof(ShopRefill));
        plan.Install("chests", typeof(OpenChest), typeof(ChestRelic));
        plan.Report();
        DisabledGroups = string.Join(".", plan.Skipped);
        Log.Info($"[SpireShuffle] 1.4.3 loaded. {Config}");
    }
}

internal sealed record Options
{
    public bool ShuffleEncounters { get; private init; } = true;
    public int BossPercent { get; private init; } = 20;
    public int ElitePercent { get; private init; } = 20;
    public bool ShuffleActBosses { get; private init; } = true;
    // Cosmetic options are local and do not alter the lobby signature.
    internal bool CardEffects { get; private init; } = true;
    internal bool AnimateCardEffects { get; private init; } = true;
    internal bool ShowQualityReveal { get; private init; } = true;
    internal bool RevealSounds { get; private init; } = true;
    internal int RevealVolume { get; private init; } = 100;
    public bool CardQuality { get; private init; } = true;
    public bool QualityOnPickup { get; private init; } = true;
    public bool RandomCardValues { get; private init; } = true;
    public bool RandomRelicValues { get; private init; } = true;
    public bool RandomPotionValues { get; private init; } = true;
    public bool StatusEffects { get; private init; } = true;
    public bool RandomEnergy { get; private init; } = true;
    public bool ShowNextEnergy { get; private init; } = true;
    public bool WeightedHp { get; private init; } = true;
    public bool RandomEnemyAttack { get; private init; } = true;
    public bool RandomHp { get; private init; } = true;
    public bool FreshHpEachRun { get; private init; } = true;
    public int MinHp { get; private init; } = 1;
    public int Act1MaxHp { get; private init; } = 999;
    public int Act2MaxHp { get; private init; } = 999;
    public int Act3MaxHp { get; private init; } = 999;
    public int SkulkingColonyMaxHp { get; private init; } = 60;
    public int ExoskeletonMaxHp { get; private init; } = 27;
    public int Act1BossMinHp { get; private init; } = 200;
    public int Act2BossMinHp { get; private init; } = 300;
    public int Act3BossMinHp { get; private init; } = 600;
    public int BossMaxHp { get; private init; } = 1500;
    public bool ShuffleRelics { get; private init; } = true;
    public int BonusRelicPercent { get; private init; } = 100;
    public bool RandomGold { get; private init; } = true;
    public int MinGold { get; private init; } = 1;
    public int MaxGold { get; private init; } = 9999;
    public bool ShuffleStartingDeck { get; private init; } = true;
    public bool FreshDeckEachRun { get; private init; } = true;
    public bool MixedCards { get; private init; } = true;
    public bool MixedPotions { get; private init; } = true;
    public bool ShuffleShops { get; private init; } = true;
    public bool ShuffleChests { get; private init; } = true;
    public bool ShuffleEvents { get; private init; } = true;

    public int HpCap(int act) => act switch { 0 => Act1MaxHp, 1 => Act2MaxHp, _ => Act3MaxHp };
    public int BossHpFloor(int act) => act switch { 0 => Act1BossMinHp, 1 => Act2BossMinHp, _ => Act3BossMinHp };

    // The game loader scans every .json as a mod manifest. Only read
    // our own adjacent .cfg and never create or change a user's file.
    internal static Options Load()
    {
        return LoadFromStorage(GameApi.Find("Modding.ModStorage")) ?? ReadAdjacentFile();
    }

    // Prefer the game's shipped-file API when provided. Older branches
    // still use the same read-only adjacent cfg, in exactly the same format.
    internal static Options? LoadFromStorage(Type? storage)
    {
        if (storage == null) return null;
        try
        {
            object? folder = storage.GetMethod("For", [typeof(string)])?.Invoke(null, [ModEntry.Id]);
            if (folder == null) return null;
            const string path = "SpireShuffle.cfg";
            if (storage.GetMethod("ModFolderFileExists", [typeof(string)])?.Invoke(folder, [path]) is false)
                return new Options();
            return storage.GetMethod("ReadModFolderText", [typeof(string)])?.Invoke(folder, [path]) is string text
                ? Parse(text.TrimStart('\uFEFF').Split('\n')) : null;
        }
        catch (Exception ex)
        {
            Log.Warn($"[SpireShuffle] Shipped-file API unavailable. {ex.GetBaseException().Message}");
            return null;
        }
    }

    private static Options ReadAdjacentFile()
    {
        try
        {
            string? dir = Path.GetDirectoryName(typeof(ModEntry).Assembly.Location);
            if (string.IsNullOrEmpty(dir)) return new Options();
            string file = Path.Combine(dir, "SpireShuffle.cfg");
            return File.Exists(file) ? Parse(File.ReadLines(file)) : new Options();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn($"[SpireShuffle] Cannot read settings, using defaults. {ex.Message}");
            return new Options();
        }
    }

    internal static Options Parse(IEnumerable<string> lines)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (string line in lines)
        {
            var parts = line.Split('#', 2)[0].Split('=', 2, StringSplitOptions.TrimEntries);
            if (parts.Length == 2) map[parts[0]] = parts[1];
        }
        int Number(string key, int fallback, int min, int max) =>
            map.TryGetValue(key, out string? value) && int.TryParse(value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out int n) ? Math.Clamp(n, min, max) : Math.Clamp(fallback, min, max);
        bool Flag(string key) => !map.TryGetValue(key, out string? value) || !bool.TryParse(value, out bool flag) || flag;
        int boss = Number(nameof(BossPercent), 20, 0, 100);
        int hp = Number(nameof(MinHp), 1, 1, 999);
        int gold = Number(nameof(MinGold), 1, 1, 9999);
        return new Options
        {
            ShuffleEncounters = Flag(nameof(ShuffleEncounters)),
            BossPercent = boss,
            ElitePercent = Number(nameof(ElitePercent), 20, 0, 100 - boss),
            ShuffleActBosses = Flag(nameof(ShuffleActBosses)),
            CardEffects = Flag(nameof(CardEffects)),
            AnimateCardEffects = Flag(nameof(AnimateCardEffects)),
            ShowQualityReveal = Flag(nameof(ShowQualityReveal)),
            RevealSounds = Flag(nameof(RevealSounds)),
            RevealVolume = Number(nameof(RevealVolume), 100, 0, 100),
            CardQuality = Flag(nameof(CardQuality)),
            QualityOnPickup = Flag(nameof(QualityOnPickup)),
            RandomCardValues = Flag(nameof(RandomCardValues)),
            RandomRelicValues = Flag(nameof(RandomRelicValues)),
            RandomPotionValues = Flag(nameof(RandomPotionValues)),
            StatusEffects = Flag(nameof(StatusEffects)),
            RandomEnergy = Flag(nameof(RandomEnergy)),
            ShowNextEnergy = Flag(nameof(ShowNextEnergy)),
            WeightedHp = Flag(nameof(WeightedHp)),
            RandomEnemyAttack = Flag(nameof(RandomEnemyAttack)),
            RandomHp = Flag(nameof(RandomHp)),
            FreshHpEachRun = Flag(nameof(FreshHpEachRun)),
            MinHp = hp,
            Act1MaxHp = Number(nameof(Act1MaxHp), 999, hp, 999),
            Act2MaxHp = Number(nameof(Act2MaxHp), 999, hp, 999),
            Act3MaxHp = Number(nameof(Act3MaxHp), 999, hp, 999),
            SkulkingColonyMaxHp = Number(nameof(SkulkingColonyMaxHp), 60, 1, 999),
            ExoskeletonMaxHp = Number(nameof(ExoskeletonMaxHp), 27, 1, 999),
            Act1BossMinHp = Number(nameof(Act1BossMinHp), 200, 1, 1500),
            Act2BossMinHp = Number(nameof(Act2BossMinHp), 300, 1, 1500),
            Act3BossMinHp = Number(nameof(Act3BossMinHp), 600, 1, 1500),
            BossMaxHp = Number(nameof(BossMaxHp), 1500, 1, 1500),
            ShuffleRelics = Flag(nameof(ShuffleRelics)),
            BonusRelicPercent = Number(nameof(BonusRelicPercent), 100, 0, 100),
            RandomGold = Flag(nameof(RandomGold)),
            MinGold = gold,
            MaxGold = Number(nameof(MaxGold), 9999, gold, 9999),
            ShuffleStartingDeck = Flag(nameof(ShuffleStartingDeck)),
            FreshDeckEachRun = Flag(nameof(FreshDeckEachRun)),
            MixedCards = Flag(nameof(MixedCards)),
            MixedPotions = Flag(nameof(MixedPotions)),
            ShuffleShops = Flag(nameof(ShuffleShops)),
            ShuffleChests = Flag(nameof(ShuffleChests)),
            ShuffleEvents = Flag(nameof(ShuffleEvents))
        };
    }
}
