using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using UnityEngine;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    // The main thread owns the job and publishes the directory only after validating it.
    // Workers see plain paths, an encoding snapshot and progress counters.
    internal sealed class ExtractionJob : IDisposable
    {
        private static readonly List<ExtractionJob> active = new List<ExtractionJob>();
        private readonly MonoBehaviour owner;
        private readonly Task worker;
        private readonly string source;
        private readonly string parent;
        private bool committed;
        private bool disposed;
        private bool ownsStaging;
        public readonly ExtractionProgress Progress;
        public readonly string Staging;
        public bool Done => worker.IsCompleted;
        public Exception? Error => worker.Exception?.GetBaseException();

        public ExtractionJob(MonoBehaviour owner, string source, string parent)
        {
            this.owner = owner;
            this.source = source;
            this.parent = parent;
            Staging = Path.Combine(parent, ".betterzip-" + Guid.NewGuid().ToString("N"));
            Progress = new ExtractionProgress(LegacyZipEncodingModes.Parse(Main.Settings.LegacyZipEncoding));
            worker = Task.Run(Run);
            active.Add(this);
        }

        private void Run()
        {
            if (Directory.Exists(Staging)) throw new IOException("Extraction directory already exists.");
            Directory.CreateDirectory(Staging);
            ownsStaging = true;
            Progress.FreshStaging = true;
            ArchiveService.Extract(source, Staging, Progress);
        }

        public string Commit()
        {
            if (disposed || committed || !Done) throw new InvalidOperationException();
            worker.GetAwaiter().GetResult();
            string name = Path.GetFileNameWithoutExtension(source);
            if (string.IsNullOrWhiteSpace(name) || name == "." || name == "..")
                name = "Level";
            string output = RDUtils.GetAvailableDirectoryName(Path.Combine(parent, name));
            Directory.Move(Staging, output);
            committed = true;
            Progress.Published = true;
            return output;
        }

        public static void Update(ExtractionProgress? external = null)
        {
            for (int i = active.Count - 1; i >= 0; i--)
            {
                ExtractionJob job = active[i];
                if (job.owner == null || !job.owner.gameObject.activeInHierarchy) job.Dispose();
            }
            ExtractionJob? current = active.Count > 0 ? active[active.Count - 1] : null;
            ProgressOverlay.Update(Main.Settings.ShowExtractionProgress && current != null && !current.Done
                ? current.Progress : external);
        }

        public static void Shutdown()
        {
            InstallBatchPatch.StopCurrent();
            foreach (ExtractionJob job in active.ToArray()) job.Dispose();
            ProgressOverlay.Destroy();
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            active.Remove(this);
            if (committed) return;
            Progress.Cancelled = true;
            // A coroutine can be stopped by a scene change while 7-Zip still owns a file.
            worker.ContinueWith(t =>
            {
                _ = t.Exception;
                if (!ownsStaging) return;
                try
                {
                    if (Directory.Exists(Staging)) Directory.Delete(Staging, true);
                }
                catch (Exception e) { Main.Log("[ArchiveIo] Temp cleanup: " + e.Message); }
            }, TaskScheduler.Default);
        }
    }
}
