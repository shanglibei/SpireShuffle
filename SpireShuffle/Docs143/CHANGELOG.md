# Changelog · 更新日志

## v1.4.3

### 简体中文

- 卡牌在揭晓品质前先收紧，再快速弹起回落。传说和神话改用向外飞散的火焰与余烬，品质文字同步放大，笔画上掠过一道亮光。移除这两档揭晓时的光翼和光环。
- 六档各有一段现成的无人声 [CC0 音效](THIRD_PARTY_NOTICES.md)，只在本地品质揭晓时播放一次。点击快进也会触发。降低游戏主音量或音效音量会一起降低揭晓音量。
- 在 `SpireShuffle.cfg` 中设置 `RevealSounds=false` 可单独静音。`RevealVolume` 可设为 0～100，默认 100。两项均为本地设置，保留原有品质概率、随机规则和存档格式。

### English

- Cards pull in, spring forward and settle as their quality appears. Legendary and Mythic reveals replace wings and rings with flying flames and embers. A pulse and a streak of light highlight each title.
- Each tier has its own existing [CC0 sound](THIRD_PARTY_NOTICES.md) with no voice. The cue plays once when the local player sees the tier, including on a click to reveal. It follows the game's Master and SFX levels.
- Set `RevealSounds=false` to mute the reveal or adjust `RevealVolume` from 0 to 100 in `SpireShuffle.cfg`. The default is 100. Both settings are local. Quality odds, randomization rules and save data are unchanged.

## v1.4.2

### 简体中文

- 卡牌的可调效果与正数费用、遗物和药水的可调效果均独立抽取 10%～1000% 的基础倍率。卡牌先算倍率再算品质。已按旧规则记录的卡牌数值保留。
- 永久牌入组首次抽品质时居中显示，粒子汇聚后揭晓，批量拿牌时逐张播放。传说牌出现金色翼光，神话牌出现双重光环和星焰。可点击推进，也可用本地设置 `ShowQualityReveal=false` 关闭。
- 敌人每回合的基础攻击、玩家每回合的基础能量、普通战斗金币均使用 10%～1000% 的倍率。攻击意图和实伤共用倍率，能量预告显示下一回合的基础值。追回的金币维持原数额。
- 幕末首领本体和复生形态按所在幕抽取 200～1500、300～1500 或 600～1500 血。途中首领沿用普通的 1～999 血区间，`ALLBOSS` 也适用。`20HP00000738` 的最左首战依然是 20 血。
- 新增 `RandomRelicValues`、`RandomPotionValues` 和 `BossMaxHp`。沿用旧 CFG 的玩家可手动更新 `Act1BossMinHp`、`Act2BossMinHp`、`Act3BossMinHp` 和 `MaxGold` 以采用新默认值。联机玩家使用相同版本和玩法配置。

### English

- Eligible card effects and positive costs, relic effects and potion effects each roll from 10% to 1000% of their base values. Card quality applies after the base rolls. Previously saved card rolls are preserved.
- A permanent card that rolls quality on pickup appears in the center of the screen and reveals its tier as particles converge. Batch pickups reveal one at a time. Legendary cards reveal with golden wings, and Mythic cards with two rings and star flames. Click to advance or set `ShowQualityReveal=false` to disable the local animation.
- Base enemy attacks, base turn Energy and regular battle Gold use 10% to 1000% multipliers. Enemy intent and damage share a roll. The Energy forecast shows the next turn's base roll. Recovered stolen Gold keeps its original amount.
- Act finale bosses and their revived forms roll 200–1500, 300–1500 or 600–1500 HP by act. Bosses along the way use the standard 1–999 HP range, including on `ALLBOSS`. The leftmost opening fight of `20HP00000738` still has 20 HP.
- Added `RandomRelicValues`, `RandomPotionValues` and `BossMaxHp`. Players reusing an older CFG can update `Act1BossMinHp`, `Act2BossMinHp`, `Act3BossMinHp` and `MaxGold` to adopt the new defaults. Co-op requires matching versions and gameplay settings.

## v1.4.1

### 简体中文

- 鬼祟珊瑚群的随机血量上限改为 60，外骨骼虫每只上限为 27。它们原有的限伤机制保持不变。
- 首领按战斗所在幕分别保底 20、40、60 血。跨幕首领、双目标和实验体的复生形态也适用。随从和精英沿用自己的血量规则。
- 五个新设置支持旧配置自动补用默认值，联机时参与一致性检查。建议所有玩家一起更新并新开一局。

### English

- Skulking Colony now rolls up to 60 HP and each Exoskeleton up to 27. Their original damage caps still apply.
- Bosses roll at least 20, 40 or 60 HP in Acts 1, 2 and 3. This includes visiting bosses, paired bosses and each Test Subject revival. Minions and Elites keep their own HP rules.
- Five new settings use defaults with older configuration files and participate in co-op compatibility checks. Update all players together and start a new run.

## [v1.4.0](https://github.com/shanglibei/SpireShuffle/releases/tag/v1.4.0)

### 简体中文

- 每局生成一个卡牌数值种子。生成新牌时，每项符合条件的基础数值与正数费用各自抽取 50%～200%。预览可见，同一张牌洗回再抽会保留原结果。
- 品质调整在基础数值随机之后生效。默认在选牌入组时揭晓品质，战斗中临时生成的牌也有自己的品质。
- 没有可调效果数值的牌可获得格挡或抽牌。为 18 种状态牌分别设置触发时机和奖励，保留原始效果。
- 五档非普通品质的光效沿卡面边缘流动。可切换静态显示或关闭光效。补充英文名称、品质提示、数值种子和回合能量预告。
- 首次独立发布本模组源码和手动安装包。GitHub 版沿用工坊 v1.4.0 的 DLL、清单与默认配置，另附 MITNC-1.0 许可证和第三方说明。

[完整玩法、挑战种子与配置](README-zh-CN.md) · [编译与验证](BUILD.md#简体中文)

### English

- Each run gets a card seed. When a new card appears, each eligible base value and positive cost rolls independently from 50% to 200%. Previews show the results. Redrawing the same card keeps its rolls.
- Quality applies after the base rolls. By default, a permanent card reveals its quality on pickup. Temporary combat cards also get quality.
- Cards without adjustable effect values can grant Block or extra draws. Eighteen statuses get individual triggers and bonuses while retaining their original effects.
- Moving lights follow the edges of cards in the five non-Normal tiers. Static and disabled modes are available. English text covers names, quality bonuses, the card seed and the Energy forecast.
- This standalone source release includes a manual installation package. The DLL, manifest and default configuration match Workshop v1.4.0. The GitHub package adds the MITNC-1.0 license and third-party notices.

[Gameplay, seeds and configuration](README.md) · [Build and verification](BUILD.md#english)
