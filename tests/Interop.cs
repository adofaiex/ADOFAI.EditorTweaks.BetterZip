// Run in an isolated process with the game's Mono runtime. No Unity scene or UMM entry is started.
using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using HarmonyLib;

class Interop
{
    const string Prefix = "ADOFAI.EditorTweaks.BetterZip.";
    const BindingFlags B = BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    static MethodInfo aqr, tuf;
    static Type api;
    static int checks, diskChecks;
    static int failDiskOn;
    static object Call(Type type, string method, params object[] args)
        => type.GetMethod(method, B).Invoke(null, args);
    static string Fresh() => Path.GetFullPath(Guid.NewGuid().ToString("N"));
    static string Fixture(string file) => Path.GetFullPath(Path.Combine("fixtures", file));
    static void Check(bool ok, string name)
    {
        if (!ok) throw new Exception(name);
        Console.WriteLine("PASS " + name);
        checks++;
    }

    static void Aqr(string file, string name, bool useApi, bool success = true, string extension = null)
    {
        string destination = Fresh();
        string source = destination + (extension ?? Path.GetExtension(file));
        File.Copy(Fixture(file), source);
        long previous = -1, total = -1;
        bool tracked = false;
        Action<long, long> progress = (written, size) =>
        {
            if (written < previous || written > size) throw new Exception("Non-monotone progress");
            previous = written;
            total = size;
            tracked = api.GetProperty("CurrentProgress", B).GetValue(null) != null;
        };
        var result = Task.Run(() => aqr.Invoke(null, new object[] { source, progress })).GetAwaiter().GetResult();
        object Field(string n) => result.GetType().GetField(n).GetValue(result);
        bool actual = (bool)Field("Item1");
        if (actual != success) throw new Exception(name + " " + Field("Item3"));
        if (!success)
        {
            Check(!Directory.Exists(destination) && File.Exists(source), name + " / " + Field("Item3"));
            return;
        }
        var found = ((IEnumerable)Field("Item2")).Cast<object>().Select(item =>
            (string)item.GetType().GetProperty("RelativePath").GetValue(item)).ToList();
        bool ok = useApi ? tracked && total > 0 && previous == total : !tracked && total < 0;
        if (file == "plain.adofai") ok &= found.Count == 1 && !Directory.Exists(destination);
        else ok &= found.FirstOrDefault() == "level.adofai";
        if (file == "wrapped.zip")
            ok &= found.Count == 2 && found[1] == "extra.adofai"
                && File.Exists(Path.Combine(destination, "images", "pic.png"))
                && !Directory.Exists(Path.Combine(destination, "__MACOSX"))
                && (!useApi || total == Directory.GetFiles(destination, "*", SearchOption.AllDirectories)
                    .Sum(p => new FileInfo(p).Length));
        if (file == "gbk.zip") ok &= File.ReadAllText(Path.Combine(destination, "背景.png")) == "test";
        Check(ok, name);
    }

    static void ObserveDisk(string __0, long __1, string __2)
    {
        diskChecks++;
        if (diskChecks == failDiskOn) throw new IOException("Simulated disk reserve failure");
    }

    static void CheckReplacement(string file, bool shouldSucceed)
    {
        string dir = Directory.CreateDirectory(Fresh()).FullName;
        string previous = Directory.CreateDirectory(Path.Combine(dir, "level")).FullName;
        string marker = Path.Combine(previous, "old.txt");
        File.WriteAllText(marker, "original");
        string source = previous + ".zip";
        File.Copy(Fixture(file), source);
        var result = aqr.Invoke(null, new object[] { source, null });
        bool success = (bool)result.GetType().GetField("Item1").GetValue(result);
        Check(success == shouldSucceed && Directory.GetDirectories(dir).Length == 1 && File.Exists(source)
            && (success ? File.Exists(Path.Combine(previous, "level.adofai")) && !File.Exists(marker)
                : File.ReadAllText(marker) == "original"), "AQR replacement / " + file);
    }

    static void ApiTests()
    {
        string detected = (string)Call(api, "DetectEncoding", Fixture("gbk.zip"));
        Check(detected.StartsWith("GB"), "API encoding / " + detected);
        var formats = (string[])Call(api, "GetSupportedFormats");
        Check(formats.Contains("adozip") && formats.Contains("zip") && formats.Contains("7z"), "API extensions");
        void Reject(string label, Func<string[], string[]> map)
        {
            string dir = Fresh();
            try
            {
                Call(api, "TryExtract", Fixture("level.adozip"), dir, CancellationToken.None, null, map);
                throw new Exception("Mapping accepted");
            }
            catch (TargetInvocationException e) when (e.InnerException is InvalidDataException)
            {
                Check(!Directory.Exists(dir), label);
            }
        }
        Reject("API mapped path traversal", paths => new[] { "../escape.txt", "pic.png" });
        Reject("API mapped collision", paths => new[] { "x", "X" });
        Reject("API wrong mapping count", paths => new[] { "x" });

        var cts = new CancellationTokenSource();
        string cancelled = Fresh();
        Action<long, long> cancel = (written, total) =>
        {
            if (written > 0 && written < total) cts.Cancel();
        };
        try
        {
            Call(api, "TryExtract", Fixture("large.zip"), cancelled, cts.Token, cancel, null);
            throw new Exception("Not canceled");
        }
        catch (TargetInvocationException e) when (e.InnerException is OperationCanceledException)
        {
            Check(!Directory.Exists(cancelled), "API mid-stream cancellation and cleanup");
        }

        int complete = 0;
        string tar = Fresh();
        Action<long, long> progress = (written, total) => { if (total > 0 && written == total) complete++; };
        var task = (Task)Call(api, "ExtractAsync", Fixture("inner.tar.gz"), tar, CancellationToken.None, progress);
        task.GetAwaiter().GetResult();
        Check(complete == 1 && File.Exists(Path.Combine(tar, "level.adofai")), "API async TAR completed once");

        string first = Fresh(), second = Fresh();
        object Active() => api.GetProperty("CurrentProgress", B).GetValue(null);
        using var started = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        Action<long, long> pause = (written, total) =>
        {
            if (written != 0) return;
            started.Set();
            if (!resume.Wait(10000)) throw new TimeoutException();
        };
        var pending = (Task)Call(api, "ExtractAsync", Fixture("gbk.zip"), first, CancellationToken.None, pause);
        if (!started.Wait(10000)) throw new TimeoutException();
        object initial = Active();
        bool separate = false;
        try
        {
            Action<long, long> observe = (written, total) => separate = Active() != initial;
            Call(api, "TryExtract", Fixture("level.adozip"), second, CancellationToken.None, observe, null);
            Check(initial != null && separate && Active() == initial, "API separate concurrent progress");
        }
        finally { resume.Set(); }
        pending.GetAwaiter().GetResult();
        Check(File.Exists(Path.Combine(first, "背景.png")) && File.Exists(Path.Combine(second, "level.adofai"))
            && Active() == null, "API concurrent extraction cleanup");
    }

    static void Tuf(string file, string name, Type expectedError = null, CancellationToken token = default)
    {
        string destination = Fresh();
        diskChecks = 0;
        try
        {
            Task.Run(() => tuf.Invoke(null, new object[] { Fixture(file), destination, token }))
                .GetAwaiter().GetResult();
            bool ok = expectedError == null;
            if (file == "gbk.zip") ok &= File.ReadAllText(Path.Combine(destination, "背景.png")) == "test";
            if (file == "large.zip") ok &= diskChecks >= 2;
            if (file == "level.adozip") ok &= File.Exists(Path.Combine(destination, "level.adofai"));
            Check(ok, name);
        }
        catch (TargetInvocationException e)
        {
            if (expectedError == null || !expectedError.IsInstanceOfType(e.InnerException)) throw;
            Check(!Directory.Exists(destination) || !Directory.EnumerateFileSystemEntries(destination).Any(),
                name + " / " + e.InnerException.Message);
        }
    }

    static int Main(string[] args)
    {
        try
        {
            string game = args[0], mod = Path.GetFullPath("mod");
            AppDomain.CurrentDomain.AssemblyResolve += (s, e) =>
            {
                string file = new AssemblyName(e.Name).Name + ".dll";
                foreach (string dir in new[] { mod, game, Path.Combine(game, "UnityModManager") })
                    if (File.Exists(Path.Combine(dir, file))) return Assembly.LoadFrom(Path.Combine(dir, file));
                return null;
            };
            aqr = Assembly.LoadFrom("AQRLiteHelper.dll").GetType("AQRLiteHelper.Bridge.LevelArchiveExtractor", true)
                .GetMethod("ExtractLevel", B);
            Aqr("wrapped.zip", "AQR fallback before BetterZip loads", false);
            CheckReplacement("empty.zip", false);
            var lib = Assembly.LoadFrom(Path.Combine(mod, Prefix + "dll"));
            Type ModType(string name) => lib.GetType(Prefix + name, true);
            api = ModType("BetterZipAPI");
            var main = ModType("Main");
            var settings = Activator.CreateInstance(ModType("Settings"));
            main.GetProperty("Settings", B).SetValue(null, settings);
            main.GetProperty("UnityThreadId", B).SetValue(null, Thread.CurrentThread.ManagedThreadId);
            Call(ModType("Features.ArchiveIo.ArchiveService"), "Initialize", mod);
            Aqr("wrapped.zip", "AQR fallback while disabled", false);
            Call(api, "SetAvailable", true);
            Aqr("wrapped.zip", "AQR wrapper stripping, metadata, ranking, callback", true);
            Aqr("gbk.zip", "AQR GBK resources", true);
            Aqr("level.adozip", "AQR ADOZIP", true);
            Aqr("wrapped.zip", "AQR ZIP by signature", true, extension: ".dat");
            Aqr("plain.adofai", "AQR plain level", false);
            Aqr("bad.zip", "AQR damaged archive", true, false);
            Aqr("dup-level.zip", "AQR no unsafe fallback after provider error", true, false);
            Aqr("long.zip", "AQR MAX_PATH", true, false);
            CheckReplacement("bad.zip", false);
            CheckReplacement("empty.zip", false);
            CheckReplacement("level.adozip", true);
            ApiTests();
            Call(api, "SetAvailable", false);
            Aqr("wrapped.zip", "AQR fallback after disable", false);
            Call(api, "SetAvailable", true);

            var harmony = new Harmony("betterzip.tests.interop");
            var adapter = ModType("TufCompatibility");
            Call(adapter, "Enable", harmony);
            var core = Assembly.LoadFrom("TUFHelperLite.Core.dll");
            const string downloads = "TUFHelperLite.Infrastructure.Downloads.";
            tuf = core.GetType(downloads + "ZipExtractor", true).GetMethod("Extract", B);
            Call(adapter, "Update");
            bool Patched() => Harmony.GetPatchInfo(tuf)?.Owners.Contains(harmony.Id) ?? false;
            Check(Patched(), "TUF late load");
            var disk = core.GetType(downloads + "DiskSpacePolicy", true).GetMethod("EnsureSufficientSpace", B);
            harmony.Patch(disk, prefix: new HarmonyMethod(typeof(Interop).GetMethod("ObserveDisk", B)));
            Tuf("gbk.zip", "TUF decoding");
            Tuf("dup-level.zip", "TUF duplicate rejected", typeof(InvalidDataException));
            Tuf("deep.zip", "TUF depth check", typeof(InvalidDataException));
            Tuf("level.adozip", "TUF cancellation", typeof(OperationCanceledException), new CancellationToken(true));
            Tuf("large.zip", "TUF initial + 64 MiB disk checks");
            failDiskOn = 1;
            Tuf("level.adozip", "TUF disk error rollback", typeof(IOException));
            failDiskOn = 2;
            Tuf("large.zip", "TUF disk error during streaming", typeof(IOException));
            failDiskOn = 0;
            Tuf("notzip.zip", "TUF original 7z diagnostics", typeof(InvalidDataException));
            settings.GetType().GetField("EnableTufCompatibility").SetValue(settings, false);
            Tuf("dup-level.zip", "TUF native extractor with toggle off");
            Call(adapter, "Disable");
            Check(!Patched(), "TUF unpatch");
            settings.GetType().GetField("EnableTufCompatibility").SetValue(settings, true);
            Call(adapter, "Enable", harmony);
            Check(Patched(), "TUF already loaded on enable");
            Call(adapter, "Disable");
            harmony.UnpatchAll(harmony.Id);
            Check(api.GetProperty("CurrentProgress", B).GetValue(null) == null, "No stale progress");
            Console.WriteLine(checks + " interop checks passed");
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
    }
}
