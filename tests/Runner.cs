using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Linq;
using System.Collections.Generic;
using SharpSevenZip;
using System.Diagnostics;
class Runner
{
    const BindingFlags B = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
    static string mod, game;
    static Assembly app;
    static Type IO(string t) => app.GetType("ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo." + t, true);
    static object Get(object o, string p) => o.GetType().GetProperty(p, B)?.GetValue(o) ?? o.GetType().GetField(p, B).GetValue(o);
    static int Main(string[] a)
    {
        mod = Path.GetFullPath(a[0]);
        game = a[1];
        AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
        {
            string file = new AssemblyName(e.Name).Name + ".dll";
            foreach (string dir in new[] { mod, game, Path.Combine(game, "UnityModManager") })
                if (File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
            return null;
        };
        app = Assembly.LoadFrom(Path.Combine(mod, "ADOFAI.EditorTweaks.BetterZip.dll"));
        var service = IO("ArchiveService");
        service.GetMethod("Initialize", B).Invoke(null, new object[] { mod });
        var ex = service.GetMethods(B).Single(m => m.Name == "Extract" && m.GetParameters().Length == 3);
        BuildSolidSample();
        int failures = 0;
        foreach (var row in File.ReadAllLines("fixtures/list.txt"))
        {
            var args = row.Split('|');
            var src = Path.GetFullPath("fixtures/" + args[0]);
            var dst = Path.GetFullPath("fixtures/" + Guid.NewGuid().ToString("N"));
            if (args[1] == "EXISTS")
            {
                Directory.CreateDirectory(dst);
                File.WriteAllText(Path.Combine(dst, "level.adofai"), "saved");
            }
            object prog = Activator.CreateInstance(IO("ExtractionProgress"), Enum.Parse(IO("LegacyZipEncodingMode"), args[2]));
            var timer = Stopwatch.StartNew();
            var t = Task.Run(() => ex.Invoke(null, new object[] { src, dst, prog }));
            long last = 0;
            int steps = 0;
            bool decrease = false;
            while (!t.IsCompleted)
            {
                long n = (long)Get(prog, "Written");
                if (n != last)
                {
                    if (n < last) decrease = true;
                    last = n;
                    steps++;
                }
                Thread.Sleep(1);
            }
            var error = t.Exception?.GetBaseException();
            if (error is TargetInvocationException) error = error.InnerException;
            bool ok;
            if (args[1] == "FAIL") ok = error != null && !(error is MissingMethodException) && !Directory.Exists(dst);
            else if (args[1] == "EXISTS") ok = error != null && File.ReadAllText(Path.Combine(dst, "level.adofai")) == "saved" && Directory.GetFiles(dst).Length == 1;
            else ok = error == null && File.Exists(Path.Combine(dst, args[1])) && (args[3] == "" || File.ReadAllText(Path.Combine(dst, args[1])) == args[3]) && (long)Get(prog, "Written") == Directory.GetFiles(dst, "*", SearchOption.AllDirectories).Sum(p => new FileInfo(p).Length);
            if (args[0] == "large.zip") ok &= steps > 0 && !decrease;
            if (!ok) failures++;
            Console.WriteLine($"{(ok ? "PASS" : "FAIL")} {args[0]} {args[2]} {timer.ElapsedMilliseconds}ms, {steps} samples, {Get(prog, "Written")} / {Get(prog, "Total")} | " + (error == null ? "" : ok ? error.Message : error.ToString()));
            if (!ok && Directory.Exists(dst)) Console.WriteLine(string.Join(", ", Directory.GetFiles(dst).Take(6).Select(x => Path.GetFileName(x))));
        }
        Console.WriteLine("Failures = " + failures);
        return failures;
    }

    static void BuildSolidSample()
    {
        var inputs = new Dictionary<string, StreamWithAttributes>();
        var random = new Random(0);
        var now = DateTime.Now;
        for (int i = 0; i < 50; i++)
        {
            var data = new byte[65536];
            random.NextBytes(data);
            inputs.Add("entry" + i + ".txt", new StreamWithAttributes(new MemoryStream(data), now, now, now));
        }
        var compressor = new SharpSevenZipCompressor { ArchiveFormat = OutArchiveFormat.SevenZip, CompressionMethod = CompressionMethod.Lzma, CompressionLevel = CompressionLevel.Normal, DirectoryStructure = true };
        string path = Path.GetFullPath("fixtures/solid.7z");
        compressor.CompressStreamDictionary(inputs, path);
        using var check = new SharpSevenZipExtractor(path);
        if (!check.IsSolid) throw new Exception("Expected a solid 7z fixture");
    }
}
