# Super Random · SpireShuffle

[简体中文](README-zh-CN.md) · [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3864292226) · [Releases](https://github.com/shanglibei/SpireShuffle/releases) · [Build guide](BUILD.md) · [Changelog](CHANGELOG.md)

A Slay the Spire 2 mod that shuffles starting decks, encounters and loot. Version 1.4.3 rolls **10% to 1000%** of eligible card, relic and potion stats, enemy attack damage, base turn Energy and regular battle Gold. Card previews show the base rolls before pickup reveals one of six quality tiers.

**Try this opening.** Start a solo Ironclad run at Ascension 0 with the default mod settings. Enter `20HP00000738` as the seed and take the leftmost fight on the first row. You'll face Aeonglass from Act 3 with 20 HP.

## Install or update on Windows

- **Steam Workshop.** Subscribe to `超级随机  ·  全塔乱斗`, enable the mod in the game, and restart if prompted. [Workshop item](https://steamcommunity.com/sharedfiles/filedetails/?id=3864292226)
- **Manual install.** Close the game and extract the `mods` folder from `SpireShuffle-1.4.3.zip` into the folder containing `SlayTheSpire2.exe`. Keep `SpireShuffle.dll`, `SpireShuffle.json`, and `SpireShuffle.cfg` together under `mods/SpireShuffle/`. Start the game and enable the mod. [Release download](https://github.com/shanglibei/SpireShuffle/releases)

SpireShuffle runs on the game's built-in mod loader without BaseLib. Keep one installed copy. Back up any changes to `SpireShuffle.cfg` before updating. Start with the new CFG and reapply the settings you want to keep. If you reuse an older CFG, update `Act1BossMinHp`, `Act2BossMinHp`, `Act3BossMinHp` and `MaxGold` to adopt the new defaults. Finish active runs before changing versions when possible. To uninstall, finish the active run, close the game, and unsubscribe or remove `mods/SpireShuffle/`.

The mod menu shows `Super Random  ·  SpireShuffle` in English. The game language also determines the card quality names, bonus text, card seed label, and Energy forecast. The CFG includes English and Chinese comments.

## How cards roll

Each run has a **Card seed**, visible at the bottom of the deck screen. A new card draws each eligible multiplier independently and uniformly from the integers **10% to 1000%**, including both endpoints. Damage, Block, hit counts, draws, and positive Energy or Star costs can all roll separately. After multiplying and rounding to the nearest integer, each positive value has a minimum of 1. A fresh run can roll different card values with the same map seed.

Reward and shop previews show the rolled base numbers. With the default settings, a permanent card rolls quality when it joins the deck. A generated combat card such as a Shiv rolls quality when it first enters a combat pile. Redrawing a card, copying it, upgrading it, or resuming a save keeps its existing roll. Generating another card with the same name gives it a separate roll.

**Example.** A Strike that starts at 1 Energy and 6 damage may roll to 3 Energy and 30 damage in the preview. If it rolls a Mythic ×3 damage multiplier and a 1 Energy discount when picked up, it becomes a 2 Energy card that deals 90 damage.

Quality can adjust the rolled stats and cost. For a card with Energy and Star costs, the quality adjustment applies to Energy first. Zero costs, X costs and live formulas such as damage equal to current Block keep their original rules. The game's rarity system still determines card pools and pricing. Cards saved with the earlier 50% to 200% rule keep those rolls, and cards generated since v1.4.2 use the wider range.

### Quality tiers

| Quality | Chance | Damage and Block quality multiplier | Chance to cost 1 less, when eligible | Standard bonus |
| --- | ---: | ---: | ---: | --- |
| Poor | 10% | 50%–80% | 0%. A 25% chance to cost 1 more, when eligible | 1 Block |
| Normal | 45% | 80%–120% | 5% | 2 Block |
| Fine | 25% | 120%–160% | 15% | 4 Block |
| Epic | 15% | 160%–220% | 30% | 6 Block |
| Legendary | 4% | 220%–300% | 55% | Draw 1 card |
| Mythic | 1% | 300%–500% | 100% | Draw 2 cards |

A card with no adjustable effect value can grant the standard bonus. `Mythic·Entrench` doubles your current Block, then draws 2 cards. An unplayable card with a standard bonus grants it the first time that copy enters your hand in a fight. Bonus draws observe the hand limit and any draw restrictions.

Five tiers have animated glows that circle the original card once every four seconds. Normal keeps the original look. Set `AnimateCardEffects=false` for static glows or `CardEffects=false` to disable the mod's glows and particles. Both settings affect local visuals.

When a permanent card gains quality on pickup, particles converge on it at the center of the screen. The card contracts and springs forward as the tier appears. Legendary cards scatter golden flames. Mythic cards send red and gold flames farther out. Both titles pulse as light sweeps across the letters. Batch pickups reveal one card at a time. Click to reveal early, then click again to dismiss the card.

Each tier has a short sound with no voice. Poor, Normal and Fine use three different card sounds. Epic uses a swoosh, Legendary an ignition and Mythic a fireball. Each cue plays once when the tier appears. Volume follows the game's Master and SFX settings. The mod includes all six sounds. See the [credits and licenses](THIRD_PARTY_NOTICES.md).

The animation and sound play only for your own newly graded permanent cards. They require `CardQuality`, `QualityOnPickup`, `ShowQualityReveal`, `CardEffects` and `AnimateCardEffects` to be on. Previews, temporary cards, redraws and loading a save do not trigger the reveal.

### Status card bonuses

Statuses retain their original effects. Numbers run from Poor through Mythic. A first-hand-entry bonus triggers once per copy in each combat, including cards placed directly into your hand. Vigor adds damage to your next Attack.

| Card | When | Bonus |
| --- | --- | --- |
| Wound | First hand entry | Standard bonus |
| Dazed | First hand entry | Next turn, gain 1/2/4/6 Block at the first four tiers or draw 1/2 cards at Legendary/Mythic |
| Soot | First hand entry | Standard bonus and 1 Vigor |
| Sadness | First hand entry | Standard bonus and 1/1/2/2/3/3 Block next turn |
| Burn | First hand entry | Gain Block equal to its damage adjusted by −2/−1/0/+1/+2/+3, minimum 1 |
| Infection | First hand entry | Gain 1/2/3/4/5/6 Block now and 1/1/2/2/3/3 next turn |
| Wither | First hand entry | Vigor equal to its damage plus 1/2/3/4/5/6 |
| Void | First hand entry | Gain 1/2 Block at Poor/Normal or 1 Energy at Fine and above. Next turn, gain 1 Energy at Legendary/Mythic and 2 Block at Epic/Mythic |
| Debris | Played | Standard bonus and 1/1/2/2/3/3 Vigor |
| Slimed | Played | Gain 1/2/4/6/8/10 Block and 1 Energy at Legendary/Mythic |
| Toxic | Played | Apply 1/2/3/4/5/6 Poison to all targetable enemies |
| Beckon | Played | Next turn, gain 1/2/4/6/8/10 Block and 1 Energy at Epic and above |
| Frantic Escape | Played | Standard bonus and 1/2/3/4/5/6 Block next turn |
| Amnesia | Chosen | Next turn, draw 1/1/1/2/2/2 extra cards and gain 1/2/3/4/5/6 Block |
| Disintegration | Chosen | Gain 2/4/6/8/10/12 Block next turn |
| Mind Rot | Chosen | Draw 1/1/2/2/3/3 extra cards next turn. Gain 1 Vigor at Normal, Epic, and Mythic |
| Sloth | Chosen | Gain 2/4/6/8/10/12 Vigor |
| Waste Away | Chosen | Next turn, gain 1/1/1/1/2/2 Energy and 1/2/3/4/5/6 Block |

For example, drawing a `Fine·Void` normally still costs the Energy shown on the card. Its first-hand-entry bonus then gives back 1 Energy. Drawing that same Void in a later turn still costs Energy.

## Encounters, rewards, and turn Energy

- **Encounters.** Outside Act finales, eligible map fights roll 60% regular encounters, 20% Elites, and 20% bosses. A standard Act finale still draws a boss from across the tower. The mod picks complete encounters, so enemy groups and phases stay together.
- **Enemies.** Each enemy rolls HP separately. Lower rolls are more common early on. In eligible map fights, each enemy rolls 10% to 1000% of its base attack damage each round. Its intent, hits and targets use the same multiplier. Round each hit before applying Strength, Weak, Block and other combat effects.
- **Decks and loot.** Starting decks, card rewards, and potions mix character pools. The starting deck keeps its original size and includes at least one direct attack and one direct Block card. Normal merchants, chests, events, Gold, and relic rewards also vary. Story encounters and scripted rewards retain their rules.
- **Energy.** Each player rolls 10% to 1000% of their base Energy every turn, including the first. A base of 3 yields **1–30 Energy**. The display forecasts the next **base** roll. Additions and retained Energy apply separately, so a forecast of 6 can become 7 with a +1 bonus.
- **Gold.** The game generates the regular map-combat Gold reward first. SpireShuffle multiplies that amount by 10% to 1000%, rounds it, and applies the `MinGold` and `MaxGold` limits, which default to 1 and 9999. Recovered stolen Gold keeps its original amount.

### Relic and potion values

Each new relic or potion independently rolls 10% to 1000% for each supported effect value. This can change damage, Block, healing or the number of cards drawn. Supported offers show the rolled values before pickup. The item keeps its rolls when acquired, used or saved. Fixed choice sizes, item slots, scripted limits and tracking counters retain their original rules. Toggle new rolls separately with `RandomRelicValues` and `RandomPotionValues`.

On game version v0.113.1, the supported effects cover 222 values on 185 relics and 52 values on 46 potions.

### Enemy HP

| Enemy | Act 1 | Act 2 | Act 3 |
| --- | ---: | ---: | ---: |
| Skulking Colony | 1–60 | 1–60 | 1–60 |
| Exoskeleton, per enemy | 1–27 | 1–27 | 1–27 |
| Bosses in Act finale rooms, including revived forms | **200–1500** | **300–1500** | **600–1500** |
| Bosses encountered along the way, including on `ALLBOSS` | 1–999 | 1–999 | 1–999 |
| Other enemies, including minions | 1–999 | 1–999 | 1–999 |

In solo play, Skulking Colony can lose up to 20 HP per turn and Exoskeleton can take up to 9 damage per hit. At the highest default HP, that works out to three full turns of damage or three full hits, respectively. The original damage caps are unchanged.

The original map room determines eligibility for the Act finale range. The current act sets the floor, including when a boss comes from another act. Both halves of a paired boss get the floor. Minions and Elites in an `ALLELITE` finale use their own ranges.

Set `SkulkingColonyMaxHp` and `ExoskeletonMaxHp` to change the two ceilings. Set `Act1BossMinHp`, `Act2BossMinHp` and `Act3BossMinHp` to change finale floors, and `BossMaxHp` to change the finale ceiling. Each enemy uses the lower applicable ceiling and the higher applicable floor. The ceiling wins if these conflict. With default weighted HP, finale bosses have a 5%, 10% or 15% chance of rolling at least 1000 HP in Acts 1, 2 and 3, respectively. `WeightedHp=false` gives each integer in the effective range equal odds.

### Challenge seeds

Enter these in a standard run with a custom seed. Challenge encounters take priority over encounter percentages. Shops, rest sites, and map progression keep their usual roles. Dread mode keeps its dedicated rules.

| Seed | Effect |
| --- | --- |
| `ALLBOSS` | Bosses in every eligible map fight, including the opening fight |
| `ALLELITE` | Elites in every eligible map fight, including Act finales |
| `QUQUQU` | One Phrog Parasite per fight, with no split on death |
| `QUQUQU2` | One Phrog Parasite per fight, which splits into four Wrigglers on death |
| `20HP00000738` | With the default settings, the leftmost opening fight in solo Ironclad at Ascension 0 is a 20 HP Aeonglass |

The game may display `ALLB0SS` and `ALLEL1TE` because it normalizes O to 0 and I to 1. The demo seed uses five zeros after `HP`, followed by `738`.

## Settings

Edit [SpireShuffle.cfg](SpireShuffle/SpireShuffle.cfg), restart the game, and start a new run. For a Workshop install, the CFG is under `steamapps/workshop/content/2868840/3864292226/` in your Steam library. Updates can replace the shipped CFG. Co-op players need matching gameplay mods, versions, and settings. Card glows, animations, sound and volume are local settings.

| Setting | Effect |
| --- | --- |
| `QualityOnPickup=false` | Reveal permanent card quality in eligible previews |
| `RandomCardValues=false` | Disable new per-value base rolls |
| `RandomRelicValues=false` | Disable new relic effect rolls |
| `RandomPotionValues=false` | Disable new potion effect rolls |
| `CardQuality=false` | Disable new quality rolls. Saved qualities are retained |
| `StatusEffects=false` | Disable the Status bonuses in the table |
| `RandomEnergy=false` | Restore standard turn Energy |
| `ShowNextEnergy=false` | Hide the next turn's base Energy forecast |
| `WeightedHp=false` | Roll HP uniformly within the configured range |
| `Act1MaxHp=80` | Lower the Act 1 HP ceiling for regular enemies, roaming bosses and minions |
| `BossMaxHp=1000` | Lower the Act finale boss ceiling to 1000 |
| `RandomEnemyAttack=false` | Restore standard enemy attacks |
| `RandomGold=false` | Restore standard Gold amounts from battle rewards |
| `ShuffleStartingDeck=false` | Restore the original starting deck's card types |
| `FreshDeckEachRun=false` | Keep starting card types and qualities for the same seed and character. Also disable `RandomCardValues` to fix their numbers |
| `FreshHpEachRun=false` | Keep HP rolls for the same seed, room, and enemy |
| `MixedCards=false` | Restore the card reward pool |
| `BossPercent` and `ElitePercent` | Adjust the encounter mix. The remainder are regular encounters |
| `BonusRelicPercent=0` | Skip the extra relic in eligible fights that normally lack a relic |
| `AnimateCardEffects=false` | Use static quality glows |
| `ShowQualityReveal=false` | Skip the local pickup animation and its sound |
| `RevealSounds=false` | Mute the reveal and keep the animation |
| `RevealVolume=50` | Set reveal volume to half. Range 0–100, default 100 |
| `CardEffects=false` | Disable added glows and particles |

## Compatibility and development

The mod detects game APIs at runtime and logs the name of any feature group it disables when an expected interface is missing. The runtime checks and the reference builds cover different things. See [the build guide](BUILD.md) for .NET 9, local game assembly references, and verification commands.

Headless tests for v1.4.3 used the Windows x64 v0.113.1 game assemblies. They covered 80 encounters, Act finales for four challenge seeds, save round trips, item pickup and the Energy forecast. On that build, the mod rolls 274 effects across 185 relics and 46 potions. Co-op was simulated in memory.

An isolated Godot 4.5.1 project loaded the native card scene and the mod to render all six reveals. English and Chinese checks covered consecutive pickups, clicks to reveal and dismiss, local-player filtering and centering across aspect ratios. A silent virtual audio device verified all six cues, playback timing and mute settings. The full game client and physical audio output were not used for these tests. The table below records the earlier v1.4.0 results.

| Game version | Verification |
| --- | --- |
| v0.113.1, Windows x64 | Game mod loading and gameplay checks. Isolated real-game runs used solo Ironclad at Ascension 0, with 8 turns against Axebot and 10 turns against the Phrog Parasite on `QUQUQU`. All 16 turn transitions matched the base Energy forecast after accounting for Charge Battery. In two cases the forecast of 6 plus its +1 bonus gave 7 Energy. |
| v0.110.0-beta, v0.111.0-beta, v0.111.1, v0.113.0, v0.114.0, v0.115.0 | Reference builds and static API checks. |

## License

The original portions of this project are source-available under the **MIT + NO CLAUDE License (MITNC-1.0)**, identified as `LicenseRef-MITNC-1.0`. Game content and third-party materials remain subject to their respective terms. [License text](LICENSE) · [Third-party notices](THIRD_PARTY_NOTICES.md)

SpireShuffle is an unofficial Slay the Spire 2 mod. Mega Crit's policy allows voluntary donations and requires free access to the mod and its content. [Mega Crit content policy](https://megacrit.com/content-policy/)
