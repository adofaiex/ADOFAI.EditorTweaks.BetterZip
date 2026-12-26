using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.ExceptionServices;
using System.Threading;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    internal enum ExtractionStage { Inspect, DecodeNames, Unpack, Finish }

    // Written by one worker. The renderer only reads counters, never the archive or streams.
    internal sealed class ExtractionProgress
    {
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public readonly LegacyZipEncodingMode Mode;
        public volatile ExtractionStage Stage;
        public volatile bool InnerTar;
        public bool FreshStaging;
        public volatile bool Cancelled;
        public volatile bool Published;
        public CancellationToken Token { get; set; }
        public bool ZipOnly { get; set; }
        public long MaximumBytes { get; set; } = long.MaxValue;
        public Func<string[], string?[]>? MapEntries { get; set; }
        public Action<long, long>? ValidateBytes { get; set; }
        public Action<long, long>? Notify { get; set; }
        private ExceptionDispatchInfo? callbackError;
        private long nextNotification;
        private long written;
        private long total;
        public long Written => Interlocked.Read(ref written);
        public long Total => Interlocked.Read(ref total);

        public ExtractionProgress(LegacyZipEncodingMode mode) { Mode = mode; }

        public void BeginFiles(long size)
        {
            Interlocked.Exchange(ref total, size);
            Interlocked.Exchange(ref written, 0);
            Stage = ExtractionStage.Unpack;
            ValidateBytes?.Invoke(0, size);
            Notify?.Invoke(0, size);
            nextNotification = Clock.ElapsedMilliseconds + 75;
            CheckCancellation();
        }

        public void Report(long size)
        {
            if (Interlocked.Exchange(ref written, size) == size) return;
            if (ValidateBytes == null && Notify == null) return;
            try
            {
                ValidateBytes?.Invoke(size, total);
                if (Notify != null && size < total && Clock.ElapsedMilliseconds >= nextNotification)
                {
                    Notify(size, total);
                    nextNotification = Clock.ElapsedMilliseconds + 75;
                }
            }
            catch (Exception e)
            {
                // The native extractor can wrap or discard a stream callback's exception.
                callbackError = ExceptionDispatchInfo.Capture(e);
                throw;
            }
            CheckCancellation();
        }

        public void EndFiles()
        {
            CheckCancellation();
            if (Total == 0) Interlocked.Exchange(ref total, Written);
            if (Written > 0) Notify?.Invoke(Written, Total);
            CheckCancellation();
            Stage = ExtractionStage.Finish;
        }

        public void CheckCancellation()
        {
            callbackError?.Throw();
            Token.ThrowIfCancellationRequested();
            if (Cancelled) throw new OperationCanceledException();
        }
    }

    // SharpSevenZip writes buffers to this stream even for a single large file.
    // Do not use its percent event: solid archives also decode preceding entries.
    internal sealed class ExtractionStream : FileStream
    {
        private readonly long previous;
        private readonly long remaining;
        private readonly ExtractionProgress progress;

        public ExtractionStream(string path, long previous, long limit, ExtractionProgress progress)
            : base(path, FileMode.CreateNew, FileAccess.Write, FileShare.None)
        {
            this.previous = previous;
            remaining = limit - previous;
            this.progress = progress;
        }

        public override void Write(byte[] buffer, int offset, int count)
        {
            progress.CheckCancellation();
            long position = Position;
            if (count > remaining - position) throw new IOException("Extraction exceeds the size limit.");
            base.Write(buffer, offset, count);
            progress.Report(previous + position + count);
        }

        public override void SetLength(long value)
        {
            if (value > remaining) throw new IOException("Extraction exceeds the size limit.");
            base.SetLength(value);
        }
    }
}
