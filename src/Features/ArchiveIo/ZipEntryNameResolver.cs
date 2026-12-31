using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using SharpSevenZip;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    internal sealed class ResolvedZipEntry
    {
        public ResolvedZipEntry(int index, string relativePath, bool isDirectory, ulong size)
        {
            Index = index;
            RelativePath = relativePath;
            IsDirectory = isDirectory;
            Size = size;
        }

        public int Index { get; }

        public string RelativePath { get; }

        public bool IsDirectory { get; }

        public ulong Size { get; }
    }

    internal sealed class ZipNameResolution
    {
        public ZipNameResolution(IReadOnlyList<ResolvedZipEntry> entries, string encodingName)
        {
            Entries = entries;
            EncodingName = encodingName;
        }

        public IReadOnlyList<ResolvedZipEntry> Entries { get; }

        public string EncodingName { get; }
    }

    internal static class ZipEntryNameResolver
    {
        private const int MaximumLevelTextBytes = 32 * 1024 * 1024;
        private static readonly Encoding StrictUtf8 =
            new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

        public static ZipNameResolution ResolveZip(
            string archivePath,
            SharpSevenZipExtractor extractor,
            LegacyZipEncodingMode mode,
            CancellationToken cancellationToken = default)
        {
            IReadOnlyList<RawZipEntry> rawEntries = ZipArchiveMetadata.Read(archivePath);
            IReadOnlyList<ArchiveFileInfo> archiveEntries = extractor.ArchiveFileData;
            if (rawEntries.Count != archiveEntries.Count)
            {
                throw new InvalidDataException(
                    $"ZIP entry table mismatch: metadata={rawEntries.Count}, 7-Zip={archiveEntries.Count}.");
            }

            List<int> legacyIndexes = rawEntries
                .Where(entry => entry.UnicodeName == null && !entry.UsesUtf8 && !IsAscii(entry.RawName))
                .Select(entry => entry.Index)
                .ToList();

            EncodingCandidate? legacyEncoding = null;
            if (legacyIndexes.Count > 0)
            {
                legacyEncoding = mode == LegacyZipEncodingMode.Auto
                    ? DetectEncoding(rawEntries, archiveEntries, extractor, legacyIndexes, cancellationToken)
                    : CreateCandidate(mode);
            }

            List<ResolvedZipEntry> resolved = new List<ResolvedZipEntry>(rawEntries.Count);
            HashSet<string> paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int index = 0; index < rawEntries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                RawZipEntry rawEntry = rawEntries[index];
                ArchiveFileInfo archiveEntry = archiveEntries[index];
                string name = DecodeName(rawEntry, legacyEncoding);
                // Some ZIP writers record the current directory as its own entry.
                // Retain the original 7-Zip indexes for all subsequent entries.
                if (archiveEntry.IsDirectory && IsArchiveRootEntry(name))
                {
                    continue;
                }

                string relativePath = NormalizeAndValidatePath(name);
                if (!paths.Add(relativePath))
                {
                    throw new InvalidDataException(
                        "ZIP contains duplicate output path: " + relativePath);
                }

                bool isDirectory = archiveEntry.IsDirectory
                    || name.EndsWith("/", StringComparison.Ordinal)
                    || name.EndsWith("\\", StringComparison.Ordinal);
                resolved.Add(new ResolvedZipEntry(
                    archiveEntry.Index,
                    relativePath,
                    isDirectory,
                    archiveEntry.Size));
            }

            return new ZipNameResolution(
                resolved,
                legacyEncoding?.DisplayName ?? "UTF-8/Unicode");
        }

        internal static IReadOnlyList<ResolvedZipEntry> MapEntries(
            IReadOnlyList<ResolvedZipEntry> entries, Func<string[], string?[]> map)
        {
            var paths = map(entries.Select(e => e.IsDirectory ? e.RelativePath + "/" : e.RelativePath).ToArray());
            if (paths == null || paths.Length != entries.Count)
                throw new InvalidDataException("Entry mapping must return one path per entry.");

            var result = new List<ResolvedZipEntry>(entries.Count);
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < paths.Length; i++)
            {
                string? path = paths[i];
                if (path == null) continue;
                var entry = entries[i];
                if (!entry.IsDirectory && (path.EndsWith("/", StringComparison.Ordinal)
                    || path.EndsWith("\\", StringComparison.Ordinal)))
                    throw new InvalidDataException("Mapped file name ends in a separator.");
                string relative = NormalizeAndValidatePath(path);
                if (!seen.Add(relative))
                    throw new InvalidDataException("Duplicate mapped path: " + relative);
                result.Add(new ResolvedZipEntry(entry.Index, relative, entry.IsDirectory, entry.Size));
            }
            return result;
        }

        public static ZipNameResolution ResolveNative(
            string archivePath,
            IReadOnlyList<ArchiveFileInfo> archiveEntries,
            string formatName)
        {
            List<ResolvedZipEntry> resolved =
                new List<ResolvedZipEntry>(archiveEntries.Count);
            HashSet<string> paths = new HashSet<string>(
                StringComparer.OrdinalIgnoreCase);
            foreach (ArchiveFileInfo archiveEntry in archiveEntries)
            {
                string nativeName = archiveEntry.FileName;
                if (archiveEntry.IsDirectory
                    && IsArchiveRootEntry(nativeName))
                {
                    continue;
                }

                if (!archiveEntry.IsDirectory
                    && archiveEntries.Count == 1
                    && (string.IsNullOrWhiteSpace(nativeName)
                        || string.Equals(
                            nativeName,
                            "[no name]",
                            StringComparison.OrdinalIgnoreCase)))
                {
                    nativeName = Path.GetFileNameWithoutExtension(archivePath);
                }

                string relativePath = NormalizeAndValidatePath(
                    nativeName);
                if (!paths.Add(relativePath))
                {
                    throw new InvalidDataException(
                        "Archive contains duplicate output path: " + relativePath);
                }

                resolved.Add(new ResolvedZipEntry(
                    archiveEntry.Index,
                    relativePath,
                    archiveEntry.IsDirectory,
                    archiveEntry.Size));
            }

            return new ZipNameResolution(
                resolved,
                "7-Zip/" + formatName);
        }

        private static bool IsArchiveRootEntry(string value)
        {
            return value == "." || value == "./" || value == ".\\";
        }

        private static EncodingCandidate DetectEncoding(
            IReadOnlyList<RawZipEntry> rawEntries,
            IReadOnlyList<ArchiveFileInfo> archiveEntries,
            SharpSevenZipExtractor extractor,
            IReadOnlyList<int> legacyIndexes,
            CancellationToken cancellationToken)
        {
            HashSet<string> levelStrings = ReadLevelStrings(rawEntries, archiveEntries, extractor, cancellationToken);
            List<EncodingCandidate> candidates = CreateAutoCandidates();
            EncodingCandidate? best = null;
            long bestScore = long.MinValue;
            foreach (EncodingCandidate candidate in candidates)
            {
                cancellationToken.ThrowIfCancellationRequested();
                long score = ScoreCandidate(candidate, rawEntries, legacyIndexes, levelStrings);
                if (score > bestScore)
                {
                    best = candidate;
                    bestScore = score;
                }
            }

            return best
                ?? throw new InvalidDataException(
                    "Unable to decode legacy ZIP filenames with the supported encodings.");
        }

        private static long ScoreCandidate(
            EncodingCandidate candidate,
            IReadOnlyList<RawZipEntry> entries,
            IReadOnlyList<int> legacyIndexes,
            HashSet<string> levelStrings)
        {
            // Prefer actual chart references, then strong UTF-8 evidence, then script hints.
            // At the 10,000 entry limit even many guesses cannot override one match.
            const long matchWeight = 2_000_000;
            long score = 0;
            bool likelyUtf8 = false;
            foreach (int index in legacyIndexes)
            {
                string decoded;
                try
                {
                    decoded = candidate.Encoding.GetString(entries[index].RawName);
                    if (!ByteArraysEqual(
                        candidate.Encoding.GetBytes(decoded),
                        entries[index].RawName))
                    {
                        return long.MinValue;
                    }

                    decoded = NormalizeAndValidatePath(decoded);
                }
                catch (Exception exception) when (
                    exception is DecoderFallbackException
                    || exception is EncoderFallbackException
                    || exception is InvalidDataException
                    || exception is ArgumentException)
                {
                    return long.MinValue;
                }

                string normalized = NormalizeReference(decoded);
                string fileName = GetPortableFileName(normalized);
                // GBK and Big5 pairs can accidentally form valid two-byte UTF-8
                // sequences. Three/four-byte sequences are stronger evidence.
                if (candidate.Mode == LegacyZipEncodingMode.UTF8
                    && !likelyUtf8 && decoded.Any(c => c >= '\u0800'))
                {
                    likelyUtf8 = true;
                }

                if (levelStrings.Contains(normalized))
                {
                    score += 4 * matchWeight;
                }
                else if (levelStrings.Contains(fileName))
                {
                    score += matchWeight;
                }

                int hint = ScoreScript(candidate.Mode, decoded)
                    - CountSuspiciousCharacters(decoded) * 8;
                score += Math.Max(-32, Math.Min(32, hint));
            }

            return likelyUtf8 ? score + matchWeight / 2 : score;
        }

        private static HashSet<string> ReadLevelStrings(
            IReadOnlyList<RawZipEntry> rawEntries,
            IReadOnlyList<ArchiveFileInfo> archiveEntries,
            SharpSevenZipExtractor extractor,
            CancellationToken cancellationToken)
        {
            HashSet<string> values = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            ulong remaining = MaximumLevelTextBytes;
            for (int index = 0; index < rawEntries.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (archiveEntries[index].IsDirectory
                    || archiveEntries[index].Size == 0
                    || archiveEntries[index].Size > remaining
                    || !EndsWithAscii(rawEntries[index].RawName, ".adofai"))
                {
                    continue;
                }

                remaining -= archiveEntries[index].Size;
                try
                {
                    // A fixed-capacity buffer also enforces the probe limit while writing.
                    using MemoryStream stream = new MemoryStream(new byte[(int)archiveEntries[index].Size]);
                    stream.SetLength(0);
                    extractor.ExtractFile(archiveEntries[index].Index, stream);
                    stream.Position = 0;
                    using StreamReader reader = new StreamReader(
                        stream,
                        new UTF8Encoding(false, true),
                        detectEncodingFromByteOrderMarks: true,
                        bufferSize: 4096,
                        leaveOpen: true);
                    object root = GDMiniJSON.Json.Deserialize(reader.ReadToEnd());
                    CollectStringValues(root, values);
                }
                catch (Exception exception)
                {
                    Main.Log(
                        "[ArchiveIo] Unable to inspect level text for filename detection: "
                        + exception.GetBaseException().Message);
                }
            }

            return values;
        }

        private static void CollectStringValues(object? value, HashSet<string> values)
        {
            if (value is string text)
            {
                // Ignore event names, tags and display text without a file extension.
                int dot = text.LastIndexOf('.');
                if (dot <= 0 || dot == text.Length - 1
                    || dot <= text.LastIndexOf('/') || dot <= text.LastIndexOf('\\'))
                {
                    return;
                }

                string normalized = NormalizeReference(text);
                if (!string.IsNullOrEmpty(normalized))
                {
                    values.Add(normalized);
                    values.Add(GetPortableFileName(normalized));
                }

                return;
            }

            if (value is Dictionary<string, object> dictionary)
            {
                foreach (object child in dictionary.Values)
                {
                    CollectStringValues(child, values);
                }

                return;
            }

            if (value is List<object> list)
            {
                foreach (object child in list)
                {
                    CollectStringValues(child, values);
                }
            }
        }

        private static string DecodeName(
            RawZipEntry entry,
            EncodingCandidate? legacyEncoding)
        {
            if (entry.UsesUtf8)
            {
                try
                {
                    return StrictUtf8.GetString(entry.RawName);
                }
                catch (DecoderFallbackException exception)
                {
                    throw new InvalidDataException(
                        "ZIP entry is marked UTF-8 but contains an invalid filename.",
                        exception);
                }
            }

            if (entry.UnicodeName != null)
            {
                return entry.UnicodeName;
            }

            if (IsAscii(entry.RawName))
            {
                return Encoding.ASCII.GetString(entry.RawName);
            }

            if (legacyEncoding == null)
            {
                throw new InvalidDataException("Legacy ZIP filename encoding was not resolved.");
            }

            try
            {
                string decoded = legacyEncoding.Encoding.GetString(entry.RawName);
                if (!ByteArraysEqual(
                    legacyEncoding.Encoding.GetBytes(decoded),
                    entry.RawName))
                {
                    throw new InvalidDataException(
                        "Legacy ZIP filename cannot be round-tripped with "
                        + legacyEncoding.DisplayName
                        + ".");
                }

                return decoded;
            }
            catch (DecoderFallbackException exception)
            {
                throw new InvalidDataException(
                    "Legacy ZIP filename is invalid for " + legacyEncoding.DisplayName + ".",
                    exception);
            }
            catch (EncoderFallbackException exception)
            {
                throw new InvalidDataException(
                    "Legacy ZIP filename is invalid for " + legacyEncoding.DisplayName + ".",
                    exception);
            }
        }

        private static List<EncodingCandidate> CreateAutoCandidates()
        {
            List<EncodingCandidate> candidates = new List<EncodingCandidate>
            {
                CreateCandidate(LegacyZipEncodingMode.UTF8)
            };
            AddCandidate(candidates, 949, LegacyZipEncodingMode.CP949, "CP949");
            AddCandidate(candidates, 54936, LegacyZipEncodingMode.GB18030, "GB18030");
            AddCandidate(candidates, 950, LegacyZipEncodingMode.Big5, "Big5");
            AddCandidate(candidates, 932, LegacyZipEncodingMode.ShiftJIS, "Shift-JIS");
            AddCandidate(candidates, 437, LegacyZipEncodingMode.CP437, "CP437");
            // Add the system code page last so it never replaces a known script's scoring rules.
            int systemCodePage = Encoding.Default.CodePage;
            AddCandidate(candidates, systemCodePage, LegacyZipEncodingMode.Auto, "System CP" + systemCodePage);
            return candidates.OrderByDescending(c => c.Encoding.CodePage == systemCodePage).ToList();
        }

        private static EncodingCandidate CreateCandidate(LegacyZipEncodingMode mode)
        {
            switch (mode)
            {
                case LegacyZipEncodingMode.CP949:
                    return CreateCandidate(949, mode, "CP949");
                case LegacyZipEncodingMode.GB18030:
                    return CreateCandidate(54936, mode, "GB18030");
                case LegacyZipEncodingMode.ShiftJIS:
                    return CreateCandidate(932, mode, "Shift-JIS");
                case LegacyZipEncodingMode.CP437:
                    return CreateCandidate(437, mode, "CP437");
                case LegacyZipEncodingMode.Big5:
                    return CreateCandidate(950, mode, "Big5");
                case LegacyZipEncodingMode.UTF8:
                    return new EncodingCandidate(mode, StrictUtf8, "UTF-8");
                default:
                    throw new ArgumentOutOfRangeException(nameof(mode), mode, null);
            }
        }

        private static void AddCandidate(
            ICollection<EncodingCandidate> candidates,
            int codePage,
            LegacyZipEncodingMode mode,
            string displayName)
        {
            if (candidates.Any(item => item.Encoding.CodePage == codePage))
            {
                return;
            }

            try
            {
                candidates.Add(CreateCandidate(codePage, mode, displayName));
            }
            catch (Exception exception) when (exception is ArgumentException
                || exception is NotSupportedException)
            {
                // A missing Mono code page must not disable the other Auto candidates.
                Main.Log("[ArchiveIo] Skipping unavailable code page: " + displayName);
            }
        }

        private static EncodingCandidate CreateCandidate(
            int codePage,
            LegacyZipEncodingMode mode,
            string displayName)
        {
            try
            {
                Encoding encoding = Encoding.GetEncoding(
                    codePage,
                    EncoderFallback.ExceptionFallback,
                    DecoderFallback.ExceptionFallback);
                return new EncodingCandidate(mode, encoding, displayName);
            }
            catch (Exception exception) when (codePage == 54936
                && (exception is ArgumentException || exception is NotSupportedException))
            {
                Main.Log("[ArchiveIo] GB18030 unavailable; trying GBK (CP936) instead.");
                return CreateCandidate(936, mode, "GBK (CP936)");
            }
        }

        private static int ScoreScript(LegacyZipEncodingMode mode, string value)
        {
            int score = 0;
            // Shared Han characters include Japanese kanji. Common asset-name
            // characters provide a weak tie-breaker when no chart refers to them.
            const string common = "背景前图片圖像音乐樂楽頻频视频視譜谱面素材裝装飾饰资源資源中文";
            foreach (char character in value)
            {
                if (mode == LegacyZipEncodingMode.CP949
                    && character >= '\uAC00'
                    && character <= '\uD7AF')
                {
                    score += 4;
                }
                else if (character >= '\u4E00'
                    && character <= '\u9FFF')
                {
                    score += common.IndexOf(character) >= 0 ? 6
                        : mode == LegacyZipEncodingMode.CP949 ? 0 : 3;
                }
                // Ignore single-byte halfwidth kana. Two of them frequently
                // represent the bytes of a single GBK character.
                else if (mode == LegacyZipEncodingMode.ShiftJIS
                    && character >= '\u3040' && character <= '\u30FF')
                {
                    score += 6;
                }
                else if (mode == LegacyZipEncodingMode.UTF8
                    && ((character >= '\u00C0' && character <= '\u00FF')
                        || (character >= '\u0400' && character <= '\u04FF')))
                {
                    score += 5;
                }
            }

            return score;
        }

        private static int CountSuspiciousCharacters(string value)
        {
            int count = 0;
            foreach (char character in value)
            {
                if ((character >= '\u0080' && character <= '\u009F')
                    || (character >= '\u2500' && character <= '\u259F')
                    || (character >= '\uE000' && character <= '\uF8FF'))
                {
                    count++;
                }
            }

            return count;
        }

        private static string NormalizeAndValidatePath(string value)
        {
            string normalized = value.Replace('\\', '/').TrimEnd('/');
            while (normalized.StartsWith("./", StringComparison.Ordinal))
            {
                normalized = normalized.Substring(2);
            }

            if (string.IsNullOrWhiteSpace(normalized)
                || normalized.StartsWith("/", StringComparison.Ordinal)
                || Path.IsPathRooted(normalized)
                || normalized.IndexOf('\0') >= 0)
            {
                throw new InvalidDataException("ZIP entry path is invalid: " + value);
            }

            string[] segments = normalized.Split('/');
            char[] invalidCharacters = Path.GetInvalidFileNameChars();
            foreach (string segment in segments)
            {
                if (string.IsNullOrEmpty(segment)
                    || segment == "."
                    || segment == ".."
                    || segment.IndexOfAny(invalidCharacters) >= 0
                    || segment.Any(char.IsControl))
                {
                    throw new InvalidDataException("ZIP entry path is invalid: " + value);
                }
            }

            return string.Join("/", segments);
        }

        private static string NormalizeReference(string value)
        {
            return value.Replace('\\', '/').TrimStart('.', '/');
        }

        private static string GetPortableFileName(string value)
        {
            int separator = value.LastIndexOf('/');
            return separator >= 0 ? value.Substring(separator + 1) : value;
        }

        private static bool IsAscii(byte[] data)
        {
            return data.All(value => value < 0x80);
        }

        private static bool ByteArraysEqual(byte[] left, byte[] right)
        {
            if (left.Length != right.Length)
            {
                return false;
            }

            for (int index = 0; index < left.Length; index++)
            {
                if (left[index] != right[index])
                {
                    return false;
                }
            }

            return true;
        }

        private static bool EndsWithAscii(byte[] data, string suffix)
        {
            if (data.Length < suffix.Length)
            {
                return false;
            }

            int offset = data.Length - suffix.Length;
            for (int index = 0; index < suffix.Length; index++)
            {
                byte value = data[offset + index];
                char expected = suffix[index];
                if (value >= 'A' && value <= 'Z')
                {
                    value = (byte)(value + ('a' - 'A'));
                }

                if (value != expected)
                {
                    return false;
                }
            }

            return true;
        }

        private sealed class EncodingCandidate
        {
            public EncodingCandidate(
                LegacyZipEncodingMode mode,
                Encoding encoding,
                string displayName)
            {
                Mode = mode;
                Encoding = encoding;
                DisplayName = displayName;
            }

            public LegacyZipEncodingMode Mode { get; }

            public Encoding Encoding { get; }

            public string DisplayName { get; }
        }
    }
}
