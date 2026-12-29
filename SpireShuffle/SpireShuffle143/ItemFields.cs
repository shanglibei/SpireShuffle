using MegaCrit.Sts2.Core.Localization.DynamicVars;
using MegaCrit.Sts2.Core.Models;

namespace SpireShuffle;

internal static class ItemFields
{
    internal static bool CanRoll(AbstractModel item, string name, DynamicVar field)
    {
        var type = item.GetType();
        decimal amount = field.BaseValue;
        if (type.Assembly != typeof(AbstractModel).Assembly ||
            field is CalculatedVar or StringVar ||
            amount <= 0 || amount != decimal.Truncate(amount))
            return false;

        return item switch
        {
            RelicModel => RelicField(type.Name, name),
            PotionModel => PotionField(type.Name, name),
            _ => false
        };
    }

    // Native fields that feed both the effect and its localized description.
    // The same key can hold an amount, a fixed choice size or a mutable counter.
    private static bool RelicField(string model, string name) => name switch
    {
        "AimPower" => model is "SongBow" or "Storyteller" or "WhittlingKnife",
        "Block" => model is "Anchor" or "BoneFlute" or "CaptainsWheel" or "CloakClasp" or "DaughterOfTheWind"
            or "DiamondDiadem" or "FakeAnchor" or "FakeOrichalcum" or "GalacticDust" or "HornCleat"
            or "IntimidatingHelmet" or "Orichalcum" or "OrnamentalFan" or "ParryingShield" or "Permafrost"
            or "Regalite" or "RippleBasin" or "Sai" or "TheAbacus" or "ToughBandages" or "TuningFork" or "Twine",
        "BlockNextTurn" => model is "SelfFormingClay",
        "CardThreshold" => model is "Pocketwatch",
        "Cards" => model is "BagOfPreparation" or "BeautifulBracelet" or "BigHat" or "BigMushroom"
            or "BlessedAntler" or "BookOfFiveRings" or "BoomingConch" or "CentennialPuzzle" or "ChoicesParadox"
            or "DistinguishedCape" or "EternalFeather" or "Fiddle" or "FragrantMushroom" or "FuneraryMask"
            or "GamePiece" or "GremlinHorn" or "IronClub" or "Kunai" or "Kusarigama" or "LetterOpener"
            or "Nunchaku" or "OrangeDough" or "OrnamentalFan" or "PaelsBlood" or "Pendulum" or "Pocketwatch"
            or "PollinousCore" or "PowerCell" or "RadiantPearl" or "RingOfTheDrake" or "RingOfTheSnake"
            or "SandCastle" or "Shuriken" or "SilverCrucible" or "SneckoEye" or "StoneCracker" or "TuningFork"
            or "VelvetChoker" or "WarHammer" or "WarPaint" or "Whetstone",
        "Combats" => model is "FishingRod" or "ToyBox",
        "Damage" => model is "CharonsAshes" or "FestivePopper" or "ForgottenSoul" or "Kusarigama" or "LetterOpener"
            or "LostWisp" or "MercuryHourglass" or "Metronome" or "MysticLighter" or "ObsidianVice"
            or "ParryingShield" or "RoyalPoison" or "ScreamingFlagon" or "StoneCalendar" or "Tingsha",
        "DamageMinimum" => model is "TheBoot",
        "DamageThreshold" => model is "MightyWings",
        "DamageTurn" => model is "StoneCalendar",
        "Dark" => model is "SymbioticVirus",
        "DazedCount" => model is "TeaOfDiscourtesy",
        "DexterityPower" => model is "BeltBuckle" or "HelicalDart" or "Kunai" or "OddlySmoothStone"
            or "RainbowRing" or "SparklingRouge",
        "Elites" => model is "SwordOfStone",
        "EndOfTurnAim" => model is "Storyteller",
        "EnemyStrength" => model is "Brimstone",
        "Energy" => model is "ArtOfWar" or "BlessedAntler" or "BloodSoakedRose" or "BoomingConch" or "Candelabra"
            or "Chandelier" or "Ectoplasm" or "FakeHappyFlower" or "FakeVenerableTeaSet" or "GremlinHorn"
            or "HappyFlower" or "IntimidatingHelmet" or "IvoryTile" or "Lantern" or "Nunchaku" or "PaelsFlesh"
            or "PaelsTears" or "PhilosophersStone" or "PrismaticGem" or "PumpkinCandle" or "SealOfGold" or "Sozu"
            or "SpikedGauntlets" or "VelvetChoker" or "VenerableTeaSet" or "VeryHotCocoa" or "WhisperingEarring",
        "EnergyThreshold" => model is "IvoryTile",
        "ExhaustAmount" => model is "JossPaper",
        "ExtraDamage" => model is "FakeStrikeDummy" or "InfusedCore" or "MiniatureCannon" or "StrikeDummy",
        "FocusPower" => model is "DataDisk",
        "Forge" => model is "FencingManual",
        "GainEnergy" => model is "Bread",
        "Gold" => model is "AmethystAubergine" or "CursedPearl" or "GoldenPearl" or "LuckyFysh" or "MawBank"
            or "OldCoin" or "SealOfGold" or "SignetRing",
        "Heal" => model is "BathTowel" or "BlackBlood" or "BloodVial" or "BookOfFiveRings" or "BookRepairKnife"
            or "BurningBlood" or "EternalFeather" or "FakeBloodVial" or "FakeLeesWaffle" or "LizardTail"
            or "MealTicket" or "MeatOnTheBone" or "Pantograph" or "Planisphere" or "RegalPillow",
        "HpLossReduction" => model is "TungstenRod",
        "Increase" => model is "ChemicalX",
        "Lightning" => model is "CrackedCore" or "InfusedCore",
        "LoseEnergy" => model is "Bread",
        "MaxHp" => model is "BigMushroom" or "ChosenCheese" or "DarkstonePeriapt" or "DragonFruit" or "FakeMango"
            or "LeesWaffle" or "LoomingFruit" or "Mango" or "NutritiousOyster" or "Pear" or "StoneHumidifier"
            or "Strawberry",
        "Momentum" => model is "PunchDagger",
        "NimbleAmount" => model is "FresnelLens",
        "OrbCount" => model is "Metronome",
        "PlatingPower" => model is "Gorget",
        "PoisonPower" => model is "SneckoSkull" or "TwistedFunnel",
        "Sacrifices" => model is "PaelsWing",
        "SelfStrength" => model is "Brimstone",
        "SharpAmount" => model is "GnarledHammer",
        "Shivs" => model is "NinjaScroll",
        "Stars" => model is "DivineDestiny" or "DivineRight" or "GalacticDust" or "LunarPastry",
        "StartOfCombat" => model is "PhylacteryUnbound",
        "StartOfTurn" => model is "PhylacteryUnbound",
        "StrengthPower" => model is "EmberTea" or "Fertilizer" or "MightyWings" or "MiniRegent"
            or "PhilosophersStone" or "RainbowRing" or "RedSkull" or "ReptileTrinket" or "Shuriken"
            or "SlingOfCourage" or "SparklingRouge" or "SwordOfJade" or "ToastyMittens" or "Vajra",
        "StretchPower" => model is "ExerciseMat",
        "Summon" => model is "BoundPhylactery",
        "Swift" => model is "BeautifulBracelet",
        "SwiftAmount" => model is "WingCharm",
        "ThornsPower" => model is "BronzeScales",
        "Turns" => model is "FakeHappyFlower" or "HappyFlower" or "PaelsLegion" or "Pendulum" or "PollinousCore"
            or "RingOfTheDrake",
        "VigorPower" => model is "Akabeko",
        "VulnerablePower" => model is "BagOfMarbles" or "HandDrill",
        "WeakPower" => model is "RedMask" or "TormentousCollar",
        "Wishes" => model is "SereTalon",
        _ => false
    };

    private static bool PotionField(string model, string name) => name switch
    {
        "AimPower" => model is "PrecisionPotion",
        "Block" => model is "BlockPotion" or "ShipInABottle",
        "BufferPower" => model is "LuckyTonic",
        "Cards" => model is "BottledPotential" or "Clarity" or "CosmicConcoction" or "CrystallineEuphoria"
            or "CunningPotion" or "CureAll" or "GlowwaterPotion" or "PotOfGhouls" or "SneckoOil" or "SwiftPotion",
        "ClarityPower" => model is "Clarity",
        "Damage" => model is "ExplosiveAmpoule" or "FirePotion" or "FoulPotion" or "PotionShapedRock",
        "Demise" => model is "PowderedDemise",
        "DexterityPower" => model is "DexterityPotion" or "FyshOil" or "SpeedPotion",
        "DoomPower" => model is "PotionOfDoom",
        "Energy" => model is "CureAll" or "EnergyPotion" or "RadiantTincture",
        "FocusPower" => model is "FocusPotion",
        "Forge" => model is "KingsCourage",
        "Gold" => model is "FoulPotion",
        "HealPercent" => model is "Ambergris" or "BloodPotion",
        "MaxHp" => model is "FruitJuice",
        "PlatingPower" => model is "HeartOfIron",
        "PoisonPower" => model is "PoisonPotion",
        "RadiancePower" => model is "RadiantTincture",
        "RegenPower" => model is "RegenPotion",
        "Repeat" => model is "BeetleJuice" or "DistilledChaos" or "StableSerum",
        "RitualPower" => model is "MazalethsGift",
        "Stars" => model is "StarPotion",
        "StrengthPower" => model is "FlexPotion" or "FyshOil" or "ShacklingPotion" or "StrengthPotion",
        "Summon" => model is "BoneBrew",
        "ThornsPower" => model is "LiquidBronze",
        "VulnerablePower" => model is "PotionOfBinding" or "VulnerablePotion",
        "WeakPower" => model is "PotionOfBinding" or "WeakPotion",
        _ => false
    };
}
