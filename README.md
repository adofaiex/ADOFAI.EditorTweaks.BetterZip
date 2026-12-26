# BetterZip

**BetterZip 是《冰与火之舞》（ADOFAI）的谱面解压 Mod。** 它能识别旧 ZIP 里的中文、日文和韩文文件名，并让编辑器和自定义关卡列表在后台解压大谱面。

有时谱面能打开，背景图却不见了。比如谱面里写着 `背景.png`，解压后的文件名却变成了乱码。BetterZip 会参考 `.adofai` 里记录的素材名来判断编码，尽量让解压后的文件名和谱面引用一致。

**1.2.0 本地测试版** · Windows x64 · 基于游戏 342 版构建 · [更新日志](CHANGELOG.md)

## 安装与第一次使用

需要 **Unity Mod Manager（UMM）0.27.0 或更高版本**。安装包自带 7-Zip 解压组件，BetterZip 可以独立运行。

1. 退出游戏。用 UMM 安装 BetterZip 的安装包，或将包内所有文件解压到游戏目录下的 `Mods/ADOFAI.EditorTweaks.BetterZip/`。
2. 手动安装时，确认 `Info.json` 和 `ADOFAI.EditorTweaks.BetterZip.dll` 直接放在这个文件夹里，保留 `Resources` 和 `ThirdParty` 的目录结构。更新时可保留原来的 `Settings.xml`。
3. 启动游戏，在 UMM 中启用 **ADOFAI Editor Tweaks - BetterZip**。先保持「自动检测」，像平常一样在编辑器里打开压缩包，或从自定义关卡列表导入。

## 从哪里打开谱面

| 入口 | 支持的格式与行为 |
| --- | --- |
| 编辑器的本地文件选择框 | 支持 ZIP、ADOZIP、7z、RAR、TAR、GZip、BZip2、XZ 和 CAB，也能展开 `.tar.gz` 等压缩的 TAR 包。 |
| 自定义关卡列表 | 可导入通过游戏文件头检查的 ZIP 和 ADOZIP。其他格式请从编辑器打开。 |
| 编辑器网址下载、DLC 安装 | 保持同步解压，不显示底部进度条。 |

默认情况下，从前两个入口打开谱面时，如果解压超过 **0.5 秒**，画面底部中央就会出现进度条。识别文件名时会显示当前步骤，大小已知时按实际写入量显示进度。进度条不会拦截鼠标点击。

![BetterZip 底部进度条示意图，正在解压谱面，进度为 68%](Doc/Images/extraction-progress.png)

> 在等待编辑器打开压缩包时，如果你开始修改当前谱面或打开另一张谱面，BetterZip 会取消上一次待打开的任务，避免打断新操作。

## 文件名还是乱码怎么办

在 UMM 的 BetterZip 设置中找到 **「旧版 ZIP 文件名编码」**，按素材原本使用的语言选择编码，再打开一次**原压缩包**。

| 素材文件名 | 建议先试 |
| --- | --- |
| 不清楚编码 | 自动检测 |
| 简体中文、GBK 文件名 | GB18030 |
| 繁体中文 | Big5 |
| 日文 | Shift-JIS |
| 韩文 | CP949 |
| 已知为 UTF-8，但打包时漏写了编码标记 | UTF-8 |
| 旧式 DOS 压缩包 | CP437 |

手动设置只影响缺少明确编码信息的 ZIP 条目。已有 UTF-8 标记或有效 Unicode 路径的文件会优先使用包内信息。一个包混用多种旧编码时，单一选择可能无法还原全部文件名。

更改设置不会重命名已经解压的文件。确认素材能正常加载后，建议切回「自动检测」，以免影响下一张谱面。

## 与其他 Mod 一起使用

- **AQR-Helper** 需要安装[支持 BetterZip API v1 的适配版](https://github.com/AQRStudio/AQR-Helper/pull/5)。接入后，AQR 左上角的下载卡片会显示「正在使用 BetterZip 解压…」和百分比。BetterZip 未安装、未启用或接口不兼容时，AQR 仍可用内置解压。
- **TUFHelperLite 1.0.2** 默认由 BetterZip 处理新下载的 ZIP。TUF 保留原来的下载界面、缓存和目录整理逻辑。直接命中已解压缓存时不会再次解压。其他版本继续使用 TUF 自带的解压功能。

| UMM 设置 | 默认值 | 作用 |
| --- | --- | --- |
| 显示解压进度 | 开启 | 控制编辑器本地打开和自定义关卡导入的后台解压。关闭后，这两个入口改为同步解压。 |
| 使用 BetterZip 解压 TUFHelperLite 1.0.2 下载的谱面 | 开启 | 关闭后，TUF 下次解压使用自己的实现，不影响 AQR。 |
| 显示第三方 Mod 的解压进度 | 关闭 | 开启后，第三方解压任务超过半秒时，额外显示 BetterZip 底部进度条。其他 Mod 的界面保持不变。 |

## 解压失败时怎么排查

- 如果提示**路径太长**，先尝试较短的保存目录。如果只有 TUF 下载的谱面因特殊文件名而失败，可关闭 TUF 适配，改用它自带的文件名处理方式。
- 如果提示**路径冲突或体积超限**，检查包内是否有同名文件、文件与目录重名，或指向解压目录之外的路径。每层压缩包最多允许 10,000 个条目，解压后总大小上限为 2,000 MiB。
- 反馈问题时，请附上游戏与 Mod 版本、打开入口、压缩包格式、所选编码和 UMM 中的报错。遇到乱码时，最好同时给出谱面里引用的文件名和解压后的文件名。

## 开发与致谢

原作者 **memsyslizi**。游戏已有的导出功能仍生成标准 ZIP。

BetterZip 通过 [SharpSevenZip 2.0.109](ThirdParty/SharpSevenZip/README.md)（GNU LGPL 3.0 或更高版本）调用 [7-Zip](https://www.7-zip.org/) 的 `7z.dll`。该组件来自 [7-Zip 26.02](https://github.com/ip7z/7zip/releases/tag/26.02)，主要采用 GNU LGPL 2.1 或更高版本，部分代码另有 BSD 条款或 unRAR 限制。详见[第三方组件说明](ThirdParty/README.md)。

[第三方 Mod 接入示例](Doc/ThirdParty.md) · [构建与测试](Doc/BuildAndRelease.md) · [更多文档](Doc/README.md)
