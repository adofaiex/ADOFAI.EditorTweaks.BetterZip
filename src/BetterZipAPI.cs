using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo;

namespace ADOFAI.EditorTweaks.BetterZip
{
    /// <summary>Versioned integration surface. Optional clients only need BCL types.</summary>
    public static class BetterZipAPI
    {
        private static readonly List<ExtractionProgress> active = new List<ExtractionProgress>();
        private static volatile bool enabled;

        public static int ApiVersion => 1;
        public static bool IsAvailable => enabled;

        internal static void SetAvailable(bool value) => enabled = value;

        // Downloaders opt in to ZIP/ADOZIP only. False means no work was started.
        // Errors and cancellation must reach the caller without a second extraction.
        public static bool TryExtract(string archivePath, string destinationDirectory,
            CancellationToken cancellationToken = default, Action<long, long>? progress = null,
            Func<string[], string?[]>? mapEntries = null)
        {
            return TryExtractCore(archivePath, destinationDirectory, cancellationToken,
                progress, mapEntries, long.MaxValue, null);
        }

        /// <summary>Extract any supported level archive. Run on a worker thread.</summary>
        public static void Extract(string archivePath, string destinationDirectory,
            CancellationToken cancellationToken = default, Action<long, long>? progress = null)
        {
            if (!TryExtractCore(archivePath, destinationDirectory, cancellationToken,
                progress, null, long.MaxValue, null, zipOnly: false))
                throw new InvalidOperationException("BetterZip is disabled or unavailable.");
        }

        public static Task ExtractAsync(string archivePath, string destinationDirectory,
            CancellationToken cancellationToken = default, Action<long, long>? progress = null)
        {
            return Task.Run(() => Extract(archivePath, destinationDirectory, cancellationToken, progress),
                cancellationToken);
        }

        public static string[] GetSupportedFormats() => ArchiveService.GetSupportedFormats();

        public static string DetectEncoding(string archivePath)
        {
            if (!IsAvailable) throw new InvalidOperationException("BetterZip is disabled or unavailable.");
            return ArchiveService.DetectEncoding(archivePath);
        }

        internal static bool TryExtractCore(string archivePath, string destinationDirectory,
            CancellationToken cancellationToken, Action<long, long>? progress,
            Func<string[], string?[]>? mapEntries, long maximumBytes, Action<long, long>? validateBytes,
            bool zipOnly = true)
        {
            if (!IsAvailable) return false;
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(destinationDirectory))
                throw new ArgumentException("Destination directory is required.", nameof(destinationDirectory));

            var job = new ExtractionProgress(LegacyZipEncodingModes.Parse(Main.Settings.LegacyZipEncoding))
            {
                Token = cancellationToken,
                Notify = progress,
                MapEntries = mapEntries,
                MaximumBytes = maximumBytes,
                ValidateBytes = validateBytes,
                ZipOnly = zipOnly
            };
            lock (active) active.Add(job);
            try
            {
                ArchiveService.Extract(archivePath, destinationDirectory, job);
                job.Published = true;
                return true;
            }
            finally
            {
                lock (active) active.Remove(job);
            }
        }

        internal static ExtractionProgress? CurrentProgress
        {
            get
            {
                lock (active) return active.Count == 0 ? null : active[active.Count - 1];
            }
        }
    }
}
