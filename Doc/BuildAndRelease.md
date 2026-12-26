# 本地构建与验证

Windows x64，准备 .NET SDK、.NET Framework 4.8.1、游戏 Managed 目录和 UMM。常规工程通过 NuGet 还原 SharpSevenZip 2.0.109。以下命令在项目根目录运行，按实际位置替换游戏路径。

```powershell
$game = 'C:\Games\A Dance of Fire and Ice'
dotnet build .\ADOFAI.EditorTweaks.BetterZip.csproj -c Release "-p:GameExePath=$game\A Dance of Fire and Ice.exe" -p:UseGameMscorlib=false -p:EnableModDeployment=false -p:AutoLaunchGame=false
```

工程默认会尝试部署。以上参数将部署关闭。构建结果位于 `out`，安装包位于 `Build`。仓库内不含游戏程序集。

## 回归测试

另需 Python 3。脚本会生成独立的临时目录和合成压缩包，运行结束保留测试样本供复核。ModDirectory 指向解开的安装包根目录。

```powershell
.\tests\Run-Regression.ps1 -ModDirectory .\out -ManagedDirectory "$game\A Dance of Fire and Ice_Data\Managed"
```

Runner 加载已编译的 Mod DLL 和实际 7-Zip 后端。Flows 在模拟的游戏协程上运行 Harmony 补丁。两组分别包含 20 项和 13 项检查。

## 第三方联调

使用 Windows x64 Python 3.8 或以上版本，准备带 BetterZip 支持的 AQR-Helper DLL 和 TUFHelperLite.Core 1.0.2.0。脚本在临时目录复制测试用 DLL，在单独进程加载本机游戏的 Mono 运行时。它不启动游戏，也不改 Mods 目录。只使用受信任的本地程序集。

```powershell
.\tests\Run-Interop.ps1 -ModDirectory .\out -GameDirectory $game -AqrAssembly .\AQRLiteHelper.dll -TufAssembly "$game\Mods\TUFHelperLite\TUFHelperLite.Core.dll"
```

Interop 覆盖真实 Mod 的解压入口、API 取消、错误回滚和 Harmony 挂接。窗口位置、网页下载和游戏实际加载仍需进游戏验证。

## 游戏内检查

1. 查看 UMM 日志确认六个补丁生效，旧编码设置保留。
2. 用编辑器文件选择框打开一份小 ZIP，确认没有进度闪烁。再打开解压超过半秒的测试副本，检查文字、进度、鼠标穿透和加载顺序。
3. 在自定义关卡列表导入 ZIP 副本，检查停止、重复导入和导入失败时原包保留。
4. 关闭「显示解压进度」重试一次，验证同步回退。
5. 通过 AQR 打开解压时间超过半秒的谱面，观察下载卡片从下载切换到解压。打开「显示第三方 Mod 的解压进度」再试一次，确认底部卡片不会挡住选谱操作。
6. 使用 TUF 打开未缓存的 ZIP，检查 UMM 日志中的 `[TUF]`。关闭 TUF 适配后再试一次，确认不经过 BetterZip。
