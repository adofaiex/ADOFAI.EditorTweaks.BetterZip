using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using HarmonyLib;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    // Keep ZipUtils itself synchronous. Its other callers use the files as soon as it returns.
    [HarmonyPatch(typeof(scnEditor), "OpenLevelCo", new[] { typeof(string) })]
    internal static class EditorOpenPatch
    {
        private static readonly MethodInfo? sanitize = AccessTools.Method(typeof(scnEditor), "SanitizeLevelPath");
        private static readonly MethodInfo? find = AccessTools.Method(typeof(scnEditor), "FindAdofaiLevelOnDirectory");
        private static int latestRequest;

        [HarmonyPostfix]
        private static void Postfix(scnEditor __instance, string __0, ref IEnumerator __result)
        {
            int request = ++latestRequest;
            if (__0 != null || __result == null || !Main.Settings.ShowExtractionProgress) return;
            // In r342 the picker result survives a yield before the original archive branch.
            // If this is not the game's iterator, let the original synchronous flow run.
            Type iterator = __result.GetType();
            if (iterator.DeclaringType != typeof(scnEditor)) return;
            FieldInfo? picked = iterator.GetFields(BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
                .FirstOrDefault(f => f.FieldType == typeof(string)
                    && f.Name.StartsWith("<levelPath>", StringComparison.Ordinal));
            if (picked == null || sanitize == null || find == null)
            {
                Main.Log("[ArchiveIo] Unrecognized editor iterator, retaining synchronous open.");
                return;
            }
            __result = Wrap(__instance, __result, picked, request);
        }

        private static IEnumerator Wrap(scnEditor editor, IEnumerator original, FieldInfo picked, int request)
        {
            bool handled = false;
            try
            {
                while (original.MoveNext())
                {
                    yield return original.Current;
                    if (handled || !(picked.GetValue(original) is string raw) || string.IsNullOrEmpty(raw))
                        continue;
                    handled = true;
                    string source = (string)sanitize!.Invoke(editor, new object[] { raw });
                    if (!GCS.levelZipExtensions.Contains(Path.GetExtension(source).TrimStart('.'),
                        StringComparer.OrdinalIgnoreCase)) continue;

                    // r342 clears both edit stacks before showing the picker. A new edit,
                    // playtest or later open must take precedence over this pending load.
                    string oldPath = editor.customLevel.levelPath;
                    var oldLevel = editor.levelData;
                    using var job = new ExtractionJob(editor, source, Path.GetDirectoryName(source) ?? ".");
                    while (true)
                    {
                        if (editor == null || request != latestRequest || job.Progress.Cancelled) yield break;
                        if (editor.playMode || editor.customLevel.levelPath != oldPath
                            || !ReferenceEquals(editor.levelData, oldLevel)
                            || editor.undoStates.Count != 0 || editor.redoStates.Count != 0)
                        {
                            editor.ShowNotification(Localization.Text("editorChanged"));
                            yield break;
                        }
                        if (job.Done) break;
                        yield return null;
                    }
                    if (!Finish(editor, job, original, picked)) yield break;
                }
            }
            finally { (original as IDisposable)?.Dispose(); }
        }

        private static bool Finish(scnEditor editor, ExtractionJob job, IEnumerator original, FieldInfo picked)
        {
            try
            {
                if (job.Error != null) throw job.Error;
                string? level = (string?)find!.Invoke(editor, new object[] { job.Staging });
                if (string.IsNullOrEmpty(level))
                {
                    editor.ShowNotificationPopup(RDString.Get("editor.notification.levelNotFound"));
                    return false;
                }
                string relative = level!.Substring(job.Staging.Length + 1);
                string full = Path.Combine(job.Commit(), relative);
                // The resumed iterator calls Uri.UnescapeDataString on the selected path.
                picked.SetValue(original, full.Replace("%", "%25"));
                return true;
            }
            catch (Exception e)
            {
                Main.Log("[ArchiveIo] Editor extraction failed: " + e.GetBaseException());
                editor.ShowNotificationPopup(RDString.Get("editor.notification.unzipFailed"));
                return false;
            }
        }
    }

    // In r342 AddLevelToErrorSection deletes level.folderPath even when it is
    // still the player's input archive (including failures before UnzipLevelFile).
    [HarmonyPatch(typeof(ImportLevelsCLS), "AddLevelToErrorSection")]
    internal static class ProtectLocalArchivePatch
    {
        [HarmonyPrefix]
        private static void Prefix(ImportLevel __0, out string? __state)
        {
            __state = null;
            if (__0 == null || __0.isUrl || string.IsNullOrEmpty(__0.folderPath)) return;
            string path = __0.folderPath;
            try
            {
                string temp = Path.GetFullPath(scnCLS.tempLevelsFolder).TrimEnd(
                    Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                if (Directory.Exists(path) && Path.GetFullPath(path).StartsWith(
                    temp, StringComparison.OrdinalIgnoreCase)) return;
            }
            catch (Exception) { /* Unknown paths must be kept. */ }
            __state = path;
            __0.folderPath = string.Empty;
        }

        [HarmonyFinalizer]
        private static void Finalizer(ImportLevel __0, string? __state)
        {
            if (__state != null && __0 != null && __0.folderPath == string.Empty)
                __0.folderPath = __state;
        }
    }

    // The game's stop button can now be pressed during decompression. Stop the
    // parent iterator too, so it cannot look for files after the child was cancelled.
    [HarmonyPatch(typeof(ImportLevelsCLS), "InstallRoutine")]
    internal sealed class InstallBatchPatch
    {
        private static readonly FieldInfo? stopped = AccessTools.Field(typeof(ImportLevelsCLS), "stoppedInstallCoroutine");
        internal static InstallBatchPatch? Current;
        private readonly ImportLevelsCLS owner;
        private bool aborted;
        private bool stopping;
        private InstallBatchPatch(ImportLevelsCLS owner) { this.owner = owner; }

        [HarmonyPostfix]
        private static void Postfix(ImportLevelsCLS __instance, ref IEnumerator __result)
        {
            if (Current != null) Current.aborted = true;
            Current = null;
            if (stopped == null || !Main.Settings.ShowExtractionProgress || __result == null
                || (bool)stopped.GetValue(__instance)) return;
            Current = new InstallBatchPatch(__instance);
            __result = Current.Wrap(__result);
        }

        private IEnumerator Wrap(IEnumerator original)
        {
            try
            {
                while (!aborted && original.MoveNext()) yield return original.Current;
            }
            finally
            {
                (original as IDisposable)?.Dispose();
                if (Current == this) Current = null;
            }
        }

        internal bool Owns(ImportLevelsCLS instance) => owner == instance;

        // Unpatching removes the local-archive guard. Never resume a canceled
        // batch into the game's failure handler after the mod has been disabled.
        internal static void StopCurrent()
        {
            var batch = Current;
            if (batch == null) return;
            Current = null;
            batch.aborted = batch.stopping = true;
            if (batch.owner == null || !batch.owner.gameObject.activeInHierarchy) return;
            try { batch.owner.StopInstall(); }
            catch (Exception e) { Main.Log("[ArchiveIo] Stop install: " + e.Message); }
        }

        internal bool Interrupted(ImportLevel level, bool cancelled)
        {
            if (cancelled || aborted || owner == null || level == null || (bool)stopped!.GetValue(owner))
            {
                if ((!aborted || stopping) && level != null) level.StopInstallProgress();
                aborted = true;
            }
            return aborted;
        }
    }

    [HarmonyPatch(typeof(ImportLevelsCLS), "UnzipLevelFile")]
    internal static class LevelInstallPatch
    {
        [HarmonyPrefix]
        private static bool Prefix(ImportLevelsCLS __instance, ImportLevel __0, string __1,
            Action<PackageInstallerResult<string>> __3, ref IEnumerator __result)
        {
            var batch = InstallBatchPatch.Current;
            if (batch == null || !batch.Owns(__instance) || !Main.Settings.ShowExtractionProgress) return true;
            __result = Run(batch, __instance, __0, __1, __3);
            return false;
        }

        private static IEnumerator Run(InstallBatchPatch batch, ImportLevelsCLS owner, ImportLevel level, string parent,
            Action<PackageInstallerResult<string>> callback)
        {
            string source = level.folderPath;
            using var job = new ExtractionJob(owner, source, parent);
            while (!job.Done)
            {
                if (batch.Interrupted(level, job.Progress.Cancelled)) yield break;
                yield return null;
            }
            if (batch.Interrupted(level, job.Progress.Cancelled)) yield break;
            PackageInstallerResult<string> result;
            try
            {
                if (level == null || level.folderPath != source)
                    throw new OperationCanceledException("Import selection changed.");
                string directory = job.Commit();
                if (level.isUrl)
                {
                    // Failure to remove a downloaded temporary file does not invalidate the new level.
                    try
                    {
                        File.SetAttributes(source, FileAttributes.Normal);
                        File.Delete(source);
                    }
                    catch (Exception e) { Main.Log("[ArchiveIo] Download cleanup: " + e.Message); }
                }
                level.folderPath = directory;
                result = PackageInstallerResult<string>.Success(directory);
            }
            catch (Exception e)
            {
                Main.Log("[ArchiveIo] Level import failed: " + e.GetBaseException());
                result = PackageInstallerResult<string>.Failure(RDString.Get("packageInstaller.fakeZipError"));
            }
            callback?.Invoke(result);
            yield return null;
        }
    }
}
