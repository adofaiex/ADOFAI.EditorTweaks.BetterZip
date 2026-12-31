// Stand-in game UI and coroutine owners. Patches and 7-Zip run unmodified.
using System;
using System.Linq;
using System.IO;
using System.Threading;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using UnityEngine;
using HarmonyLib;
using ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo;
#nullable disable
class Main
{
    public static void Log(string s)
    {
    }
    public static class Settings
    {
        public static string LegacyZipEncoding = "Auto";
        public static bool ShowExtractionProgress = true;
    }
}
class GCS
{
    public static string[] levelExtensions = { };
    public static string[] levelZipExtensions = { "zip", "7z", "adozip" };
}
class ADOBase
{
    public static string levelPath = "level.adofai";
}
class Persistence
{
    public static string DataPath = ".";
}
namespace GDMiniJSON
{
    class Json
    {
        public static object Deserialize(string s) => new System.Web.Script.Serialization.JavaScriptSerializer().DeserializeObject(s);
    }
}
namespace UnityEngine
{
    public class MonoBehaviour
    {
        public bool activeInHierarchy = true;
        public MonoBehaviour gameObject => this;
    }
}
class ProgressOverlay
{
    public static void Destroy()
    {
    }
    public static void Update(ExtractionProgress p)
    {
    }
}
class Localization
{
    public static string Text(string s) => s;
}
class RDString
{
    public static string Get(string s) => s;
}
class RDUtils
{
    public static string GetAvailableDirectoryName(string s)
    {
        var k = s;
        int i = 0;
        while (Directory.Exists(k) || File.Exists(k)) k = s + (i++);
        return k;
    }
}
class scnCLS
{
    public static string tempLevelsFolder;
}
class scnEditor : MonoBehaviour
{
    public string levelPath = "current.adofai", chosen, opened, error;
    public scnEditor customLevel => this;
    public bool playMode = false;
    public object levelData = new object();
    public List<int> undoStates = new List<int>(), redoStates = new List<int>();
    public void ShowNotification(string text)
    {
        error = text;
    }
    public void ShowNotificationPopup(string text)
    {
        error = text;
    }
    private string SanitizeLevelPath(string p) => Uri.UnescapeDataString(p);
    private string FindAdofaiLevelOnDirectory(string p) => Directory.GetFiles(p, "*.adofai", SearchOption.AllDirectories).FirstOrDefault();
    [MethodImpl(MethodImplOptions.NoInlining)]
    public IEnumerator OpenLevelCo(string definedLevelPath = null)
    {
        undoStates.Clear();
        redoStates.Clear();
        if (definedLevelPath == null)
        {
            string levelPath = chosen;
            yield return null;
            opened = SanitizeLevelPath(levelPath);
        }
        else opened = definedLevelPath;
    }
}
class ImportLevel : MonoBehaviour
{
    public string folderPath;
    public bool isUrl = false;
    public bool stopped = false;
    public void StopInstallProgress()
    {
        stopped = true;
    }
}
class PackageInstallerResult<T>
{
    public bool ok;
    public static PackageInstallerResult<T> Success(T a) => new PackageInstallerResult<T>
    {
        ok = true
    };
    public static PackageInstallerResult<T> Failure(string e) => new PackageInstallerResult<T>();
}
class ImportLevelsCLS : MonoBehaviour
{
    public ImportLevel level = new ImportLevel();
    public bool stoppedInstallCoroutine = false, proceeded = false;
    public int callbacks = 0;
    public string deleted;
    public void StopInstall() { stoppedInstallCoroutine = true; }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public void AddLevelToErrorSection(ImportLevel level, string text)
    {
        deleted = level.folderPath;
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public IEnumerator UnzipLevelFile(ImportLevel item, string parent, bool zip, Action<PackageInstallerResult<string>> cb)
    {
        throw new Exception("unexpected synchronous flow");
    }
    [MethodImpl(MethodImplOptions.NoInlining)]
    public IEnumerator InstallRoutine()
    {
        yield return UnzipLevelFile(level, scnCLS.tempLevelsFolder, true, r =>
        {
            callbacks++;
            if (!r.ok) AddLevelToErrorSection(level, "failed");
        });
        proceeded = true;
    }
}
class Test
{
    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS " : "FAIL ") + name);
        if (!ok) throw new Exception(name);
    }
    static void Pump(IEnumerator seq)
    {
        int i = 0;
        while (seq.MoveNext())
        {
            if (seq.Current is IEnumerator e) Pump(e);
            Thread.Sleep(1);
            if (i++ > 12000) throw new Exception("timeout");
        }
    }
    static int Main(string[] a)
    {
        try
        {
            Run(a);
            return 0;
        }
        catch (Exception e)
        {
            Console.WriteLine(e);
            return 1;
        }
    }
    static void Run(string[] a)
    {
        var h = new Harmony("tests.flow");
        foreach (var type in new[] {
typeof(EditorOpenPatch), typeof(InstallBatchPatch), typeof(LevelInstallPatch), typeof(ProtectLocalArchivePatch) }) h.CreateClassProcessor(type).Patch();
        ArchiveService.Initialize(a[0]);
        var dir = Path.GetFullPath("fixtures/" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        scnCLS.tempLevelsFolder = dir;
        var src = Path.Combine(dir, "case%20.adozip");
        File.Copy("fixtures/level.adozip", src);
        var editor = new scnEditor()
        {
            chosen = src.Replace("%", "%25")
        };
        Pump(editor.OpenLevelCo());
        Check("editor path, literal %20", editor.opened == Path.Combine(dir, "case%20", "level.adofai") && File.Exists(editor.opened));
        Pump(editor.OpenLevelCo());
        Check("repeat open", editor.opened == Path.Combine(dir, "case%200", "level.adofai"));
        var normal = new scnEditor()
        {
            chosen = "normal.adofai"
        };
        Pump(normal.OpenLevelCo());
        Check("normal file", normal.opened == "normal.adofai");
        var other = new scnEditor()
        {
            chosen = src
        };
        global::Main.Settings.ShowExtractionProgress = false;
        Pump(other.OpenLevelCo());
        Check("disable switch", other.opened.EndsWith(".adozip"));
        global::Main.Settings.ShowExtractionProgress = true;
        var interrupted = new scnEditor()
        {
            chosen = Path.GetFullPath("fixtures/large.zip")
        };
        var co = interrupted.OpenLevelCo();
        co.MoveNext();
        co.MoveNext();
        interrupted.undoStates.Add(1);
        Pump(co);
        Check("edit while loading", interrupted.opened == null && interrupted.error == "editorChanged");
        var interrupted2 = new scnEditor()
        {
            chosen = Path.GetFullPath("fixtures/large.zip")
        };
        co = interrupted2.OpenLevelCo();
        co.MoveNext();
        co.MoveNext();
        Pump(interrupted2.OpenLevelCo("newer.adofai"));
        Pump(co);
        Check("later request wins", interrupted2.opened == "newer.adofai" && interrupted2.error == null);
        var missing = new scnEditor()
        {
            chosen = Path.GetFullPath("fixtures/empty.zip")
        };
        Pump(missing.OpenLevelCo());
        Check("no level", missing.opened == null && missing.error.EndsWith("levelNotFound"));
        var good = new ImportLevelsCLS();
        good.level.folderPath = src;
        Pump(good.InstallRoutine());
        Check("one import callback", good.proceeded && good.callbacks == 1 && Directory.Exists(good.level.folderPath) && File.Exists(src));
        var bad = new ImportLevelsCLS();
        bad.level.folderPath = Path.GetFullPath("fixtures/bad.zip");
        Pump(bad.InstallRoutine());
        Check("error callback hides original", bad.callbacks == 1 && bad.deleted == "" && File.Exists(bad.level.folderPath));
        bad.level.folderPath = src;
        bad.AddLevelToErrorSection(bad.level, "before extraction");
        Check("early failure original protected", bad.deleted == "" && bad.level.folderPath == src);
        var stop = new ImportLevelsCLS();
        stop.level.folderPath = Path.GetFullPath("fixtures/large.zip");
        var parent = stop.InstallRoutine();
        parent.MoveNext();
        var child = (IEnumerator)parent.Current;
        child.MoveNext();
        stop.stoppedInstallCoroutine = true;
        Pump(child);
        Pump(parent);
        Check("stop both iterators", !stop.proceeded && stop.level.stopped && stop.callbacks == 0);
        var disable = new ImportLevelsCLS();
        disable.level.folderPath = Path.GetFullPath("fixtures/large.zip");
        parent = disable.InstallRoutine();
        parent.MoveNext();
        child = (IEnumerator)parent.Current;
        child.MoveNext();
        ExtractionJob.Shutdown();
        h.UnpatchAll(h.Id);
        Pump(child);
        Pump(parent);
        Check("disable during import keeps source", disable.stoppedInstallCoroutine && disable.level.stopped
            && !disable.proceeded && disable.callbacks == 0 && File.Exists(disable.level.folderPath));
        Check("no temp residue", SpinWait.SpinUntil(() => !Directory.EnumerateDirectories("fixtures", ".betterzip-*", SearchOption.AllDirectories).Any(), 5000));
    }
}
