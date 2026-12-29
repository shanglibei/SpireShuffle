# Third-party notices · 第三方说明

[English](#english) · [简体中文](#简体中文)

## English

SpireShuffle is an unofficial mod for Slay the Spire 2. Mega Crit owns the game and its associated materials. This project is independent of Mega Crit. The [project license](LICENSE) covers the original contributions to SpireShuffle. It grants no rights in the game, its artwork, trademarks or third-party libraries.

- A local game installation provides `sts2.dll`, `GodotSharp.dll` and `0Harmony.dll`. The GitHub repository and manual installation package exclude these assemblies. See [Mega Crit's content policy](https://megacrit.com/content-policy/), [Godot](https://github.com/godotengine/godot) and [Harmony](https://github.com/pardeike/Harmony).
- The optional API checker uses [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/0.11.6). The optional lighting tools use [@napi-rs/canvas](https://www.npmjs.com/package/@napi-rs/canvas) and [sharp](https://sharp.pixelplumbing.com/). These tools and their dependencies have their own licenses. Install them separately for development.
- The included lighting textures are overlays generated for the mod. Card artwork remains in the game. Please keep the mod and its content freely available under Mega Crit's content policy.

## 简体中文

SpireShuffle 是《杀戮尖塔 2》的非官方模组，由作者独立制作。游戏及其相关内容的权利归 Mega Crit 所有。[本项目许可证](LICENSE) 适用于本模组的原创部分，不授予游戏本体、美术素材、商标或第三方库的使用权。

- 请从自己的游戏安装目录引用 `sts2.dll`、`GodotSharp.dll` 和 `0Harmony.dll`。GitHub 仓库和手动安装包均不包含这些程序集。可查阅 [Mega Crit 内容政策](https://megacrit.com/content-policy/)、[Godot](https://github.com/godotengine/godot) 与 [Harmony](https://github.com/pardeike/Harmony)。
- 可选的接口检查工具使用 [Mono.Cecil](https://www.nuget.org/packages/Mono.Cecil/0.11.6)。可选的光效制作工具使用 [@napi-rs/canvas](https://www.npmjs.com/package/@napi-rs/canvas) 和 [sharp](https://sharp.pixelplumbing.com/)。这些工具及其依赖各有自己的许可条款，开发时可单独安装。
- 仓库里的光效纹理是为本模组生成的叠加层。卡面插图由游戏提供。请遵守 Mega Crit 的内容政策，免费提供模组及其内容。

## Card reveal sounds · 揭晓音效

The six files in `SpireShuffle/Sounds/` are excerpts of existing [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/) sound effects. Each tier uses one recording. Edits are limited to trimming, fades, level and format conversion to 48 kHz stereo PCM. The same files are embedded in the DLL. The project license adds no restrictions to these sounds.

`SpireShuffle/Sounds/` 内的六段音效均取自已按 [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/deed.zh-hans) 发布的素材。每档使用一段录音，仅做裁切、淡入淡出、音量调整和 48 kHz 双声道 PCM 转换。DLL 内嵌相同文件，项目的代码许可证不对这些音效附加限制。

| File · 文件 | Tier · 品质 | Creator and source · 作者与出处 |
| --- | --- | --- |
| `poor.wav` | Poor · 劣质 | Kenney, [Casino Audio](https://kenney.nl/assets/casino-audio), `cardPlace2.ogg` |
| `normal.wav` | Normal · 普通 | Kenney, [Casino Audio](https://kenney.nl/assets/casino-audio), `cardPlace1.ogg` |
| `fine.wav` | Fine · 优良 | Kenney, [Casino Audio](https://kenney.nl/assets/casino-audio), `cardShove4.ogg` |
| `epic.wav` | Epic · 史诗 | florianreichelt, [Swoosh](https://freesound.org/people/florianreichelt/sounds/459999/) |
| `legendary.wav` | Legendary · 传说 | plasterbrain, [Lighting a Fire](https://freesound.org/people/plasterbrain/sounds/534702/) |
| `mythic.wav` | Mythic · 神话 | Julien Matthey, [JM_FX_Fireball 01](https://freesound.org/people/Julien_Matthey/sounds/105016/) · [OpenGameArt](https://opengameart.org/content/fireball-1) |
