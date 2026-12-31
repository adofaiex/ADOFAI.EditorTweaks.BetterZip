# BetterZip 补丁清单

| 目标 | 作用 |
| --- | --- |
| ZipUtils.Unzip | 同步解压、编码识别和输出路径检查 |
| ZipUtils.Zip | 保留原有标准 ZIP 导出逻辑 |
| scnEditor.OpenLevelCo | 在文件选择结束后等待后台解压，再把找到的谱面交回原协程 |
| ImportLevelsCLS.InstallRoutine | 跟踪导入批次，在停止时结束等待 |
| ImportLevelsCLS.UnzipLevelFile | 后台解压完成后在主线程回调 |
| ImportLevelsCLS.AddLevelToErrorSection | 原生错误清理期间隐藏本地原包路径，随后恢复 |
| TUFHelperLite.Infrastructure.Downloads.ZipExtractor.Extract | 仅针对 TUFHelperLite.Core 1.0.2.0 的下载 ZIP，单独记录挂接结果 |

额外接入点与基础解压分开处理。若游戏版本差异导致补丁失败，可在 UMM 日志中查看实际生效数量和失败原因。342 版预期为六个游戏补丁。TUF 可在后续加载时接入，AQR 直接调用 API，无需对 AQR 安装 Harmony 补丁。
