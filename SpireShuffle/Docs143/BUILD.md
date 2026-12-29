# Build and verify SpireShuffle · 编译与验证

[English](#english) · [简体中文](#简体中文) · [Player guide](README.md) · [玩家指南](README-zh-CN.md)

## English

### Build the mod on Windows x64

Use the .NET 9 SDK, Python 3.10 or newer, and your own local copy of Slay the Spire 2. Run the commands from the repository root in PowerShell. Set `STS2_GAME_DIR` to the directory that contains `SlayTheSpire2.exe`. Change the example path to match your Steam library.

```powershell
$env:STS2_GAME_DIR = 'D:\SteamLibrary\steamapps\common\Slay the Spire 2'
dotnet build .\SpireShuffle\SpireShuffle.csproj -c Release
python .\package.py
```

The build references `sts2.dll`, `GodotSharp.dll` and `0Harmony.dll` from `data_sts2_windows_x86_64`. MSBuild also accepts `-p:GameDir=...` for the game root or `-p:Sts2DataDir=...` for a custom assembly folder. No specific game version is pinned. Check the [compatibility notes](README.md) before trying a different build.

The output for v1.4.3 is `packages/SpireShuffle-1.4.3.zip`. The packaging script verifies each file in the archive. It includes the mod DLL, JSON manifest, default CFG, license and third-party notices under `mods/SpireShuffle/`. Distribute this archive. Keep your local game libraries, test fixtures and logs private.

### Run the checks

```powershell
python .\verify.py --game-dir $env:STS2_GAME_DIR
python .\verify.py --game-dir $env:STS2_GAME_DIR --full
```

Choose one command. The quick check requests 10 battles and 10 reward trials. The full suite requests 1,000 of each and adds checks for enemy groups and Act finales. Both build the mod and test runner, package the mod, and load it in an isolated working directory. The runner uses the game's managed assemblies with test doubles for graphics, saves and networking. It does not start the game executable. Review `checks/logs/` for results. Use `--dotnet` to specify the SDK's `dotnet.exe` if it is outside PATH.

Look for `REVEAL PASS` in `checks/logs/shuffle.log`. The test checks ungraded and graded snapshots, all six animation paths, the seven light masks, flame paths, title motion and the local settings. `REVEAL AUDIO PASS` verifies six PCM resources and checks that each cue fits the shorter batch animation. For a visual check in a test run, take two cards in a row, click once during the particle pull, then click again. Confirm that the first click reveals the tier, the second dismisses it and the next card appears without an extra purchase or selection.

For an optional static API check, run this after either verification command. Only this checker needs Mono.Cecil 0.11.6 from NuGet. Use `-p:CecilPath=...` to supply an existing assembly instead. You may pass additional game assembly folders after the first one. A pass means that the checked metadata matched. Playtesting is still needed to assess gameplay and UI behavior.

```powershell
dotnet build .\VerifyApi\VerifyApi.csproj -c Release
dotnet .\VerifyApi\bin\Release\net9.0\VerifyApi.dll .\checks\fixtures\mods "$env:STS2_GAME_DIR\data_sts2_windows_x86_64"
```

### Optional lighting tools

The project embeds all ten PNGs in `SpireShuffle/Frames/` and all six WAV files in `SpireShuffle/Sounds/` into the DLL. Keep the [sound credits](THIRD_PARTY_NOTICES.md) with the release. To edit the lighting, use Node.js 24 and run the following from the repository root. Skip `npm run bake` to check the existing files without replacing them.

```powershell
Push-Location .\FrameArt
npm install
npm run bake
npm test
Pop-Location
```

## 简体中文

### 在 Windows x64 上编译

准备 .NET 9 SDK、Python 3.10 或更高版本和本机安装的《杀戮尖塔 2》。用 PowerShell 进入仓库根目录。把下面示例路径替换为本机存放 `SlayTheSpire2.exe` 的游戏目录。

```powershell
$env:STS2_GAME_DIR = 'D:\SteamLibrary\steamapps\common\Slay the Spire 2'
dotnet build .\SpireShuffle\SpireShuffle.csproj -c Release
python .\package.py
```

编译会从 `data_sts2_windows_x86_64` 引用 `sts2.dll`、`GodotSharp.dll`、`0Harmony.dll`。也可向 MSBuild 传入 `-p:GameDir=...` 指定游戏根目录，或用 `-p:Sts2DataDir=...` 指向程序集目录。项目没有锁定游戏版本，跨版本使用前请查看[兼容性说明](README-zh-CN.md)。

v1.4.3 的打包结果为 `packages/SpireShuffle-1.4.3.zip`。打包工具会逐个核对文件。压缩包里的 `mods/SpireShuffle/` 包含模组 DLL、JSON 清单、默认 CFG、许可证和第三方说明。分发时使用这个压缩包。游戏程序集、测试目录和日志留在本地。

### 静默验证

以下命令任选一条。快速验证请求 10 场战斗和 10 次奖励测试。完整验证各请求 1,000 次，另外检查群体遭遇和幕末战斗。

```powershell
python .\verify.py --game-dir $env:STS2_GAME_DIR
python .\verify.py --game-dir $env:STS2_GAME_DIR --full
```

两条命令都会编译项目并打包，在独立工作目录加载模组。验证程序使用本机游戏的托管程序集，模拟图形、存档和网络环境，不启动游戏主程序。日志写入 `checks/logs/`。如果 PATH 中没有 .NET 9 SDK，可以加上 `--dotnet` 指定 SDK 的 `dotnet.exe` 完整路径。

在 `checks/logs/shuffle.log` 中查找 `REVEAL PASS`。这项测试覆盖揭晓前后的卡牌副本、六档动效、七种光效纹理、火焰轨迹、文字动效和本地开关。`REVEAL AUDIO PASS` 检查六段 PCM 资源的格式，确保在批量入组的加速动画中也能完整播放。实际检查界面时，可连续拿两张牌，在粒子汇聚时点击一次，看到品质后再点一次。确认第一张牌关闭、第二张牌接着出现，且底层商店或奖励界面没有发生额外购买或选择。

执行上面任一命令后，还可静态核对游戏接口。只有这一步需要从 NuGet 还原 Mono.Cecil 0.11.6，也可以在编译时用 `-p:CecilPath=...` 指定本地文件。最后一个参数之后可以追加其他游戏版本的程序集目录。检查通过仅表示所检查的元数据匹配，仍需实机确认界面和玩法。

```powershell
dotnet build .\VerifyApi\VerifyApi.csproj -c Release
dotnet .\VerifyApi\bin\Release\net9.0\VerifyApi.dll .\checks\fixtures\mods "$env:STS2_GAME_DIR\data_sts2_windows_x86_64"
```

### 可选的光效工具

`SpireShuffle/Frames/` 的十张 PNG 和 `SpireShuffle/Sounds/` 的六段 WAV 会直接嵌入 DLL。请随版本一起分发[音效来源说明](THIRD_PARTY_NOTICES.md)。修改光效时可使用 Node.js 24，在仓库根目录运行以下命令。只检查现有纹理时跳过 `npm run bake`，以免覆盖文件。

```powershell
Push-Location .\FrameArt
npm install
npm run bake
npm test
Pop-Location
```
