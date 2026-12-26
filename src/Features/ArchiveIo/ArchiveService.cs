using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using HarmonyLib;
using SharpSevenZip;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    internal static class ArchiveService
    {
        private const int MaximumEntryCount = 10000;
        private const ulong MaximumUncompressedBytes = 2097152000;
        private const ushort PeMachineAmd64 = 0x8664;
        private static readonly string[] AdditionalArchiveExtensions =
        {
            "7z",
            "rar",
            "tar",
            "tgz",
            "gz",
            "gzip",
            "tbz",
            "tbz2",
            "bz2",
            "bzip2",
            "txz",
            "xz",
            "cab"
        };
        private static readonly object InitializationLock = new object();
        private static string initializedLibraryPath = string.Empty;
        private static string[]? originalLevelArchiveExtensions;
        private static string[]? originalLevelExtensions;
        private static string[]? installedLevelArchiveExtensions;
        private static string[]? installedLevelExtensions;

        public static void Initialize(string modPath)
        {
            string libraryPath = Path.GetFullPath(
                Path.Combine(modPath, "ThirdParty", "7-Zip", "x64", "7z.dll"));
            lock (InitializationLock)
            {
                if (string.Equals(
                    initializedLibraryPath,
                    libraryPath,
                    StringComparison.OrdinalIgnoreCase))
                {
                    return;
                }

                if (!Environment.Is64BitProcess)
                {
                    throw new PlatformNotSupportedException(
                        "ArchiveIo requires the 64-bit game process.");
                }

                ValidateNativeLibrary(libraryPath);
                SharpSevenZipBase.SetLibraryPath(libraryPath);
                LibraryFeature features = SharpSevenZipBase.CurrentLibraryFeatures;
                LibraryFeature requiredFeatures =
                    LibraryFeature.ExtractZip
                    | LibraryFeature.Extract7z
                    | LibraryFeature.ExtractRar
                    | LibraryFeature.ExtractGzip
                    | LibraryFeature.ExtractBzip2
                    | LibraryFeature.ExtractTar
                    | LibraryFeature.ExtractXz
                    | LibraryFeature.CompressZip;
                if ((features & requiredFeatures) != requiredFeatures)
                {
                    throw new NotSupportedException(
                        "The bundled 7z.dll does not support the required archive formats.");
                }

                initializedLibraryPath = libraryPath;
                Main.Log("[ArchiveIo] 7-Zip backend initialized: " + libraryPath);
            }
        }

        internal static string[] GetSupportedFormats()
        {
            return new[] { "zip", "adozip" }.Concat(AdditionalArchiveExtensions).ToArray();
        }

        internal static string DetectEncoding(string archivePath)
        {
            EnsureInitialized();
            if (!SharpSevenZipArchiveFormat.TryCheckFormat(archivePath, out ArchiveFormatInfo format)
                || format.Format != InArchiveFormat.Zip)
                throw new InvalidDataException("Expected a ZIP or ADOZIP archive.");
            using var extractor = new SharpSevenZipExtractor(archivePath, format);
            ValidateArchiveLimits(extractor.ArchiveFileData, (long)MaximumUncompressedBytes);
            return ZipEntryNameResolver.ResolveZip(archivePath, extractor, LegacyZipEncodingMode.Auto).EncodingName;
        }

        public static void Extract(string sourceArchive, string destinationDirectory)
        {
            Extract(sourceArchive, destinationDirectory,
                new ExtractionProgress(LegacyZipEncodingModes.Parse(Main.Settings.LegacyZipEncoding)));
        }

        internal static void Extract(string sourceArchive, string destinationDirectory,
            ExtractionProgress progress)
        {
            progress.CheckCancellation();
            progress.Stage = ExtractionStage.Inspect;
            long start = progress.Clock.ElapsedMilliseconds;
            EnsureInitialized();
            if (string.IsNullOrWhiteSpace(sourceArchive)
                || !File.Exists(sourceArchive))
            {
                throw new FileNotFoundException("Archive file was not found.", sourceArchive);
            }

            string destinationRoot = Path.GetFullPath(destinationDirectory);
            bool createdRoot = !Directory.Exists(destinationRoot);
            List<string> createdFiles = new List<string>();
            HashSet<string> createdDirectories = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            try
            {
                Directory.CreateDirectory(destinationRoot);
                if (createdRoot)
                {
                    createdDirectories.Add(destinationRoot);
                }

                if (!SharpSevenZipArchiveFormat.TryCheckFormat(
                    sourceArchive,
                    out ArchiveFormatInfo formatInfo))
                {
                    throw new InvalidDataException(
                        "The file is not a supported archive format.");
                }

                if (progress.ZipOnly && formatInfo.Format != InArchiveFormat.Zip)
                    throw new InvalidDataException("Expected a ZIP or ADOZIP archive.");

                using SharpSevenZipExtractor extractor =
                    new SharpSevenZipExtractor(sourceArchive, formatInfo);
                long limit = Math.Min((long)MaximumUncompressedBytes, progress.MaximumBytes);
                ValidateArchiveLimits(extractor.ArchiveFileData, limit);
                long decodeStart = progress.Clock.ElapsedMilliseconds;
                ZipNameResolution resolution;
                if (formatInfo.Format == InArchiveFormat.Zip)
                {
                    progress.Stage = ExtractionStage.DecodeNames;
                    resolution = ZipEntryNameResolver.ResolveZip(
                        sourceArchive,
                        extractor,
                        progress.Mode,
                        progress.Token);
                }
                else
                {
                    resolution = ZipEntryNameResolver.ResolveNative(
                        sourceArchive,
                        extractor.ArchiveFileData,
                        formatInfo.Format.ToString());
                }

                long decodeMs = progress.Clock.ElapsedMilliseconds - decodeStart;
                progress.CheckCancellation();
                var entries = progress.MapEntries == null ? resolution.Entries
                    : ZipEntryNameResolver.MapEntries(resolution.Entries, progress.MapEntries);
                long declaredTotal = entries.Sum(entry => (long)entry.Size);
                List<ExtractionTarget> targets = entries
                    .Select(entry => ResolveExtractionTarget(destinationRoot, entry))
                    .ToList();
                PreflightTargets(targets, progress.FreshStaging && !progress.InnerTar);

                long actualTotal = 0;
                long writeStart = progress.Clock.ElapsedMilliseconds;
                // A compressed TAR's outer payload is temporary. Do not signal
                // completion to a caller until the inner files are available.
                bool mayContainTar = formatInfo.Format == InArchiveFormat.GZip
                    || formatInfo.Format == InArchiveFormat.BZip2
                    || formatInfo.Format == InArchiveFormat.XZ;
                progress.BeginFiles(mayContainTar ? 0 : declaredTotal);
                foreach (ExtractionTarget target in targets)
                {
                    progress.CheckCancellation();
                    if (target.Entry.IsDirectory)
                    {
                        CreateDirectoryTracked(
                            target.FullPath,
                            destinationRoot,
                            createdDirectories);
                        continue;
                    }

                    string? parent = Path.GetDirectoryName(target.FullPath);
                    if (!string.IsNullOrEmpty(parent))
                    {
                        CreateDirectoryTracked(
                            parent,
                            destinationRoot,
                            createdDirectories);
                    }

                    using ExtractionStream output = new ExtractionStream(
                        target.FullPath, actualTotal, limit, progress);
                    // Only roll back paths we successfully opened with CreateNew.
                    createdFiles.Add(target.FullPath);
                    extractor.ExtractFile(target.Entry.Index, output);
                    actualTotal = checked(actualTotal + output.Length);
                    progress.CheckCancellation();
                    if (actualTotal > limit)
                        throw new IOException("Archive exceeds the extraction size limit.");
                    progress.Report(actualTotal);
                }

                long writeMs = progress.Clock.ElapsedMilliseconds - writeStart;
                progress.CheckCancellation();
                if (!mayContainTar || !TryExtractNestedTar(targets, destinationRoot, createdFiles, progress))
                    progress.EndFiles();

                Main.Log($"[ArchiveIo] {formatInfo.Format} | {resolution.EncodingName} | "
                    + $"{entries.Count} entries, {actualTotal} bytes | "
                    + $"names {decodeMs} ms, write {writeMs} ms, total {progress.Clock.ElapsedMilliseconds - start} ms");
            }
            catch
            {
                RollBackExtraction(createdFiles, createdDirectories);
                progress.CheckCancellation();
                throw;
            }
        }

        private static bool TryExtractNestedTar(
            IReadOnlyList<ExtractionTarget> targets,
            string destinationRoot,
            ICollection<string> createdFiles,
            ExtractionProgress progress)
        {
            List<ExtractionTarget> payloads = targets
                .Where(target => !target.Entry.IsDirectory)
                .Take(2)
                .ToList();
            if (payloads.Count != 1)
            {
                return false;
            }

            ExtractionTarget payload = payloads[0];
            if (!SharpSevenZipArchiveFormat.TryCheckFormat(
                    payload.FullPath,
                    out ArchiveFormatInfo nestedFormat)
                || nestedFormat.Format != InArchiveFormat.Tar)
            {
                return false;
            }

            progress.InnerTar = true;
            Extract(payload.FullPath, destinationRoot, progress);
            TryDeleteFile(payload.FullPath);
            if (!File.Exists(payload.FullPath))
            {
                createdFiles.Remove(payload.FullPath);
            }
            return true;
        }

        public static void CreateZip(string outputArchive, IReadOnlyList<string> files)
        {
            EnsureInitialized();
            if (files == null)
            {
                throw new ArgumentNullException(nameof(files));
            }

            string outputPath = Path.GetFullPath(outputArchive);
            string? outputDirectory = Path.GetDirectoryName(outputPath);
            if (string.IsNullOrEmpty(outputDirectory))
            {
                throw new IOException("ZIP output directory is invalid.");
            }

            Directory.CreateDirectory(outputDirectory);
            List<ArchiveInput> inputs = BuildArchiveInputs(files);
            string temporaryPath = outputPath + ".tmp." + Guid.NewGuid().ToString("N");
            Dictionary<string, StreamWithAttributes> streams =
                new Dictionary<string, StreamWithAttributes>(StringComparer.Ordinal);

            try
            {
                foreach (ArchiveInput input in inputs)
                {
                    FileInfo file = new FileInfo(input.SourcePath);
                    FileStream stream = new FileStream(
                        input.SourcePath,
                        FileMode.Open,
                        FileAccess.Read,
                        FileShare.Read);
                    streams.Add(
                        input.EntryName,
                        new StreamWithAttributes(
                            stream,
                            file.CreationTime,
                            file.LastWriteTime,
                            file.LastAccessTime));
                }

                SharpSevenZipCompressor compressor = new SharpSevenZipCompressor
                {
                    ArchiveFormat = OutArchiveFormat.Zip,
                    CompressionMethod = CompressionMethod.Deflate,
                    CompressionLevel = CompressionLevel.Normal,
                    DirectoryStructure = true
                };
                compressor.CompressStreamDictionary(streams, temporaryPath);

                if (File.Exists(outputPath))
                {
                    File.Replace(temporaryPath, outputPath, null);
                }
                else
                {
                    File.Move(temporaryPath, outputPath);
                }

                Main.Log(
                    $"[ArchiveIo] Created ZIP archive with {inputs.Count} entries: "
                    + outputPath);
            }
            finally
            {
                foreach (StreamWithAttributes value in streams.Values)
                {
                    value.Stream.Dispose();
                }

                TryDeleteFile(temporaryPath);
            }
        }

        public static void EnableAdditionalArchiveExtensions()
        {
            lock (InitializationLock)
            {
                if (installedLevelArchiveExtensions != null)
                {
                    return;
                }

                ref string[] archiveField = ref GetGcsExtensionField(
                    nameof(GCS.levelZipExtensions));
                ref string[] levelField = ref GetGcsExtensionField(
                    nameof(GCS.levelExtensions));
                string[] archiveExtensions = archiveField;
                string[] levelExtensions = levelField;
                string[] expandedArchiveExtensions = archiveExtensions
                    .Concat(AdditionalArchiveExtensions)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                string[] expandedLevelExtensions = levelExtensions
                    .Concat(AdditionalArchiveExtensions)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();

                archiveField = expandedArchiveExtensions;
                try
                {
                    levelField = expandedLevelExtensions;
                }
                catch
                {
                    archiveField = archiveExtensions;
                    throw;
                }

                originalLevelArchiveExtensions = archiveExtensions;
                originalLevelExtensions = levelExtensions;
                installedLevelArchiveExtensions = expandedArchiveExtensions;
                installedLevelExtensions = expandedLevelExtensions;
                Main.Log(
                    "[ArchiveIo] Enabled level archive extensions: "
                    + string.Join(", ", expandedArchiveExtensions));
            }
        }

        public static void DisableAdditionalArchiveExtensions()
        {
            lock (InitializationLock)
            {
                if (installedLevelArchiveExtensions == null)
                {
                    return;
                }

                ref string[] archiveField = ref GetGcsExtensionField(
                    nameof(GCS.levelZipExtensions));
                ref string[] levelField = ref GetGcsExtensionField(
                    nameof(GCS.levelExtensions));
                if (ReferenceEquals(
                    archiveField,
                    installedLevelArchiveExtensions))
                {
                    archiveField = originalLevelArchiveExtensions!;
                }

                if (ReferenceEquals(
                    levelField,
                    installedLevelExtensions))
                {
                    levelField = originalLevelExtensions!;
                }

                originalLevelArchiveExtensions = null;
                originalLevelExtensions = null;
                installedLevelArchiveExtensions = null;
                installedLevelExtensions = null;
            }
        }

        private static List<ArchiveInput> BuildArchiveInputs(
            IReadOnlyList<string> files)
        {
            string levelRoot = string.IsNullOrWhiteSpace(ADOBase.levelPath)
                ? string.Empty
                : Path.GetDirectoryName(Path.GetFullPath(ADOBase.levelPath)) ?? string.Empty;
            string tempRoot = Path.GetFullPath(
                Path.Combine(Persistence.DataPath, "Temp"));
            List<ArchiveInput> inputs = new List<ArchiveInput>();
            HashSet<string> entryNames = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);

            foreach (string rawPath in files)
            {
                if (string.IsNullOrWhiteSpace(rawPath))
                {
                    continue;
                }

                string sourcePath = Path.GetFullPath(rawPath);
                if (!File.Exists(sourcePath))
                {
                    throw new FileNotFoundException(
                        "Archive input file was not found.",
                        sourcePath);
                }

                string entryName;
                string? parent = Path.GetDirectoryName(sourcePath);
                if (string.Equals(
                        Path.GetExtension(sourcePath),
                        ".adofai",
                        StringComparison.OrdinalIgnoreCase)
                    && parent != null
                    && IsWithinRoot(parent, tempRoot))
                {
                    entryName = Path.GetFileName(sourcePath);
                }
                else if (!string.IsNullOrEmpty(levelRoot)
                    && IsWithinRoot(sourcePath, levelRoot))
                {
                    entryName = MakeRelativePath(levelRoot, sourcePath);
                }
                else
                {
                    entryName = Path.GetFileName(sourcePath);
                }

                entryName = NormalizeArchiveEntryName(entryName);
                if (!entryNames.Add(entryName))
                {
                    throw new IOException(
                        "Archive contains duplicate output entry: " + entryName);
                }

                inputs.Add(new ArchiveInput(sourcePath, entryName));
            }

            return inputs;
        }

        private static ref string[] GetGcsExtensionField(string name)
        {
            return ref AccessTools.StaticFieldRefAccess<GCS, string[]>(name);
        }

        private static void ValidateArchiveLimits(
            IReadOnlyList<ArchiveFileInfo> entries, long maximumBytes)
        {
            if (entries.Count > MaximumEntryCount)
            {
                throw new IOException(
                    $"Archive extraction aborted: too many entries ({entries.Count} > {MaximumEntryCount}).");
            }

            ulong declaredTotal = 0;
            foreach (ArchiveFileInfo entry in entries)
            {
                declaredTotal = checked(declaredTotal + entry.Size);
                if (declaredTotal > (ulong)maximumBytes)
                {
                    throw new IOException(
                        $"Archive extraction aborted: uncompressed size exceeds {maximumBytes / 1048576} MiB.");
                }
            }
        }

        private static ExtractionTarget ResolveExtractionTarget(
            string destinationRoot,
            ResolvedZipEntry entry)
        {
            string localPath = entry.RelativePath.Replace(
                '/',
                Path.DirectorySeparatorChar);
            string fullPath = Path.GetFullPath(
                Path.Combine(destinationRoot, localPath));
            string rootPrefix = EnsureTrailingSeparator(destinationRoot);
            if (!fullPath.StartsWith(
                rootPrefix,
                StringComparison.OrdinalIgnoreCase))
            {
                throw new IOException(
                    "Archive entry resolves outside the destination directory: "
                    + entry.RelativePath);
            }

            return new ExtractionTarget(entry, fullPath);
        }

        private static void PreflightTargets(IEnumerable<ExtractionTarget> targets, bool freshStaging)
        {
            HashSet<string> files = new HashSet<string>(
                targets.Where(t => !t.Entry.IsDirectory).Select(t => t.Entry.RelativePath),
                StringComparer.OrdinalIgnoreCase);
            foreach (ExtractionTarget target in targets)
            {
                string relative = target.Entry.RelativePath;
                for (int i = relative.IndexOf('/'); i >= 0; i = relative.IndexOf('/', i + 1))
                {
                    if (files.Contains(relative.Substring(0, i)))
                        throw new IOException("File used as a directory: " + relative);
                }

                // A private directory starts empty. FileMode.CreateNew remains mandatory.
                // Reused destinations, including the inner TAR pass, need the full check.
                if (freshStaging) continue;

                if (target.Entry.IsDirectory)
                {
                    if (File.Exists(target.FullPath))
                    {
                        throw new IOException(
                            "Archive directory collides with an existing file: "
                            + target.Entry.RelativePath);
                    }
                }
                else if (File.Exists(target.FullPath)
                    || Directory.Exists(target.FullPath))
                {
                    throw new IOException(
                        "Archive file already exists at the destination: "
                        + target.Entry.RelativePath);
                }
            }
        }

        private static void CreateDirectoryTracked(
            string directory,
            string destinationRoot,
            ISet<string> createdDirectories)
        {
            if (createdDirectories.Contains(directory)
                || string.Equals(directory, destinationRoot, StringComparison.OrdinalIgnoreCase))
                return;

            Stack<string> missing = new Stack<string>();
            string? current = directory;
            while (!string.IsNullOrEmpty(current)
                && !Directory.Exists(current)
                && IsWithinRoot(current, destinationRoot))
            {
                missing.Push(current);
                current = Path.GetDirectoryName(current);
            }

            while (missing.Count > 0)
            {
                string path = missing.Pop();
                Directory.CreateDirectory(path);
                createdDirectories.Add(path);
            }
        }

        private static void RollBackExtraction(
            IEnumerable<string> createdFiles,
            IEnumerable<string> createdDirectories)
        {
            foreach (string file in createdFiles.Reverse())
            {
                TryDeleteFile(file);
            }

            foreach (string directory in createdDirectories
                .OrderByDescending(path => path.Length))
            {
                try
                {
                    if (Directory.Exists(directory)
                        && !Directory.EnumerateFileSystemEntries(directory).Any())
                    {
                        Directory.Delete(directory);
                    }
                }
                catch (Exception exception)
                {
                    Main.Log(
                        "[ArchiveIo] Failed to remove extraction directory: "
                        + exception.GetBaseException().Message);
                }
            }
        }

        private static string MakeRelativePath(string root, string file)
        {
            Uri rootUri = new Uri(EnsureTrailingSeparator(root));
            Uri fileUri = new Uri(file);
            return Uri.UnescapeDataString(
                rootUri.MakeRelativeUri(fileUri).ToString());
        }

        private static string NormalizeArchiveEntryName(string name)
        {
            string normalized = name.Replace('\\', '/').Trim('/');
            if (string.IsNullOrWhiteSpace(normalized)
                || normalized.Split('/').Any(segment =>
                    string.IsNullOrEmpty(segment)
                    || segment == "."
                    || segment == ".."))
            {
                throw new IOException("Archive output entry is invalid: " + name);
            }

            return normalized;
        }

        private static bool IsWithinRoot(string path, string root)
        {
            string fullPath = Path.GetFullPath(path);
            string fullRoot = Path.GetFullPath(root);
            return string.Equals(
                    fullPath,
                    fullRoot,
                    StringComparison.OrdinalIgnoreCase)
                || fullPath.StartsWith(
                    EnsureTrailingSeparator(fullRoot),
                    StringComparison.OrdinalIgnoreCase);
        }

        private static string EnsureTrailingSeparator(string path)
        {
            return path.EndsWith(
                Path.DirectorySeparatorChar.ToString(),
                StringComparison.Ordinal)
                ? path
                : path + Path.DirectorySeparatorChar;
        }

        private static void EnsureInitialized()
        {
            if (string.IsNullOrEmpty(initializedLibraryPath))
            {
                throw new InvalidOperationException(
                    "The 7-Zip backend has not been initialized.");
            }
        }

        private static void ValidateNativeLibrary(string libraryPath)
        {
            if (!File.Exists(libraryPath))
            {
                throw new FileNotFoundException(
                    "The bundled x64 7z.dll is missing.",
                    libraryPath);
            }

            using FileStream stream = new FileStream(
                libraryPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.Read);
            using BinaryReader reader = new BinaryReader(stream);
            if (reader.ReadUInt16() != 0x5A4D)
            {
                throw new BadImageFormatException("7z.dll is not a valid PE image.");
            }

            stream.Position = 0x3C;
            int peOffset = reader.ReadInt32();
            if (peOffset < 0 || peOffset + 6 > stream.Length)
            {
                throw new BadImageFormatException("7z.dll has an invalid PE header.");
            }

            stream.Position = peOffset;
            if (reader.ReadUInt32() != 0x00004550
                || reader.ReadUInt16() != PeMachineAmd64)
            {
                throw new BadImageFormatException(
                    "7z.dll is not the required x64 build.");
            }
        }

        private static void TryDeleteFile(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    File.SetAttributes(path, FileAttributes.Normal);
                    File.Delete(path);
                }
            }
            catch (Exception exception)
            {
                Main.Log(
                    "[ArchiveIo] Failed to delete temporary file: "
                    + exception.GetBaseException().Message);
            }
        }

        private sealed class ExtractionTarget
        {
            public ExtractionTarget(ResolvedZipEntry entry, string fullPath)
            {
                Entry = entry;
                FullPath = fullPath;
            }

            public ResolvedZipEntry Entry { get; }

            public string FullPath { get; }
        }

        private sealed class ArchiveInput
        {
            public ArchiveInput(string sourcePath, string entryName)
            {
                SourcePath = sourcePath;
                EntryName = entryName;
            }

            public string SourcePath { get; }

            public string EntryName { get; }
        }
    }
}
