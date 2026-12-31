# BetterZip API v1

适用于 BetterZip 1.2.0 本地测试版。命名空间为 `ADOFAI.EditorTweaks.BetterZip`，入口是静态类 `BetterZipAPI`。接口只使用 .NET 自带类型。下载、缓存、选谱和切换场景由调用方处理。

## 可选接入

对于已有 ZIP 解压逻辑的 Mod，可以在下载线程查找已加载的程序集。下例可直接放进使用 C# 8 或以上版本的项目，无需引用 BetterZip.dll。

```csharp
using System;
using System.Reflection;
using System.Threading;

internal static class OptionalBetterZip
{
    private delegate bool ExtractZip(string archive, string destination,
        CancellationToken token, Action<long, long>? report, Func<string[], string?[]>? map);

    private static ExtractZip? Find()
    {
        const string name = "ADOFAI.EditorTweaks.BetterZip.BetterZipAPI";
        const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
        foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
        {
            if (assembly.IsDynamic) continue;
            try
            {
                var type = assembly.GetType(name, false);
                if (type == null || !Equals(type.GetProperty("ApiVersion", flags)?.GetValue(null), 1)
                    || !Equals(type.GetProperty("IsAvailable", flags)?.GetValue(null), true)) continue;
                var method = type.GetMethod("TryExtract", flags, null, new[] {
                    typeof(string), typeof(string), typeof(CancellationToken),
                    typeof(Action<long, long>), typeof(Func<string[], string[]>)
                }, null);
                if (method?.ReturnType == typeof(bool))
                    return (ExtractZip)method.CreateDelegate(typeof(ExtractZip));
            }
            catch (Exception e) { System.Diagnostics.Trace.WriteLine(e); }
        }
        return null;
    }

    public static bool TryExtract(string source, string destination, CancellationToken token,
        Action<long, long>? report = null, Func<string[], string?[]>? map = null)
    {
        var extract = Find();
        return extract != null && extract(source, destination, token, report, map);
    }
}
```

仅在返回 `false` 时调用原有解压逻辑。返回 `true` 表示文件已经写完。取消和解压错误会抛出异常，让上层处理并向用户报告。不要把调用本身放进尝试备用解压的异常处理块，否则可能重复写入，或者绕开对损坏压缩包的检查。

## 参数和边界

- `TryExtract` 用于 ZIP 和 ADOZIP 下载，在当前线程同步执行。请使用单独的空目录，避免多个任务同时写入同一位置。已有同名文件会导致解压失败，BetterZip 只回滚自己创建的文件与空目录。
- `token` 用于取消。每次开始识别或写入文件及写出数据块时都会检查取消状态。原生后端正在读取目录或单个谱面文本时，取消可能稍有延迟。
- `report(written, total)` 表示已写入字节数与预计总字节数，总量为零时可显示活动条。中途回调间隔约 75 毫秒，起止时另行通知。回调在解压线程运行，只更新线程安全的状态，由主线程绘制界面。以方法成功返回作为任务完成的依据。
- `map` 接收解码和校验后的相对路径数组，目录以 `/` 结尾。返回数组须保持原顺序和长度，用 `null` 跳过条目。保留的路径会再次校验和查重。路径映射完成后重新计算进度总量。单层上限 10,000 个条目、2,000 MiB 按映射前的完整包计算。
- 直接引用时也可用 `Extract(path, directory, token, report)` 或 `await ExtractAsync(path, directory, token, report)` 解压其他受支持的格式。后两项在不可用时抛出异常。`GetSupportedFormats()` 返回扩展名数组。`DetectEncoding(path)` 独立自动判断 ZIP 文件名编码，必要时读取少量谱面内容，不写出文件。常规解压会执行识别，无需预先调用。

## 已适配的下载流程

**AQR-Helper** 由适配版本主动接入，使用自己的目录裁剪和路径长度检查。左上角卡片显示解压进度，原生解压回退时显示活动条。成功调用后可在 UMM 日志找到「已使用 BetterZip 解压谱面」。

**TUFHelperLite** 仅匹配 Core 1.0.2.0 的下载解压方法。BetterZip 在主线程处理晚加载，保留取消、32 层路径深度、动态膨胀上限和磁盘预留策略。每写入约 64 MiB 会再检查剩余空间。TUF 原有的缓存、目录整理、加载界面和更新器不变。成功调用时日志包含 `[TUF] Extracted level ZIP with BetterZip.`

TUF 缓存命中时无需解压。版本不匹配或文件头不符合常规 ZIP 时使用 TUF 原逻辑。BetterZip 对条目数、总大小、重复路径和非法字符的限制更严格，也没有 TUF 写入失败后尝试更短路径的步骤。遇到这类包，可单独关闭 TUF 适配后重试。
