# Changelog · 更新日志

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
