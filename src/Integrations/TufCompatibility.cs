using System;
using System.IO;
using System.Reflection;
using System.Threading;
using HarmonyLib;

namespace ADOFAI.EditorTweaks.BetterZip
{
    // TUFHelperLite loads its Core separately from the UMM launcher. Its download
    // worker expects Extract to finish synchronously before flattening the level.
    internal static class TufCompatibility
    {
        private const string CoreName = "TUFHelperLite.Core";
        private const string Downloads = "TUFHelperLite.Infrastructure.Downloads.";
        private const BindingFlags StaticMethods = BindingFlags.Static | BindingFlags.Public
            | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        private static readonly Version Supported = new Version(1, 0, 2, 0);
        private static Harmony? owner;
        private static volatile bool scanRequested;
        private static volatile Binding? binding;

        internal static void Enable(Harmony harmony)
        {
            Disable();
            owner = harmony;
            AppDomain.CurrentDomain.AssemblyLoad += OnAssemblyLoad;
            scanRequested = true;
            Update();
        }

        private static void OnAssemblyLoad(object sender, AssemblyLoadEventArgs args)
        {
            // May run under the loader lock or on a download thread.
            scanRequested = true;
        }

        internal static void Update()
        {
            if (!scanRequested || owner == null || binding != null
                || Thread.CurrentThread.ManagedThreadId != Main.UnityThreadId
                || !Main.Settings.EnableTufCompatibility) return;

            scanRequested = false;
            try
            {
                foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (assembly.IsDynamic) continue;
                    AssemblyName name = assembly.GetName();
                    if (name.Name != CoreName) continue;
                    AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                    if (name.Version != Supported)
                    {
                        Main.Log("[TUF] Keeping original extractor for unsupported Core " + name.Version);
                        return;
                    }

                    var resolved = new Binding(assembly);
                    owner.Patch(resolved.Extract, prefix: new HarmonyMethod(typeof(TufCompatibility), nameof(Prefix)));
                    binding = resolved;
                    Main.Log("[TUF] Level ZIP integration ready for Core " + name.Version);
                    return;
                }
            }
            catch (Exception e)
            {
                AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
                Main.Log("[TUF] Keeping original extractor: " + e.GetBaseException().Message);
            }
        }

        internal static void Disable()
        {
            AppDomain.CurrentDomain.AssemblyLoad -= OnAssemblyLoad;
            scanRequested = false;
            var previous = binding;
            binding = null;
            try
            {
                if (previous != null && owner != null)
                    owner.Unpatch(previous.Extract, HarmonyPatchType.Prefix, owner.Id);
            }
            catch (Exception e) { Main.Log("[TUF] Unpatch failed: " + e.GetBaseException().Message); }
            owner = null;
        }

        private static bool Prefix(string __0, string __1, CancellationToken __2)
        {
            Binding? tuf = binding;
            if (tuf == null || !Main.Settings.EnableTufCompatibility || !BetterZipAPI.IsAvailable
                || string.IsNullOrWhiteSpace(__0) || string.IsNullOrWhiteSpace(__1)) return true;

            __2.ThrowIfCancellationRequested();
            // Downloads use a .zip suffix even for RAR or 7z. Preserve TUF's own
            // diagnostics there. Hold the read share until extraction completes.
            using var input = new FileStream(__0, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (input.ReadByte() != 'P' || input.ReadByte() != 'K') return true;
            int a = input.ReadByte(), b = input.ReadByte();
            if (!(a == 3 && b == 4) && !(a == 5 && b == 6)) return true;

            long nextCheck = 0;
            void CheckDisk(long written, long total)
            {
                if (written < nextCheck) return;
                tuf.EnsureSpace(__1, Math.Max(0, total - written));
                nextCheck = checked(written + 64L * 1024 * 1024);
            }

            // Only an explicit decline before writing may invoke the original.
            // Propagate cancellation, policy violations and extraction errors to TUF.
            bool handled = BetterZipAPI.TryExtractCore(__0, __1, __2, null,
                tuf.ValidatePaths, tuf.ExpansionLimit(input.Length), CheckDisk);
            if (handled) Main.Log("[TUF] Extracted level ZIP with BetterZip.");
            return !handled;
        }

        private sealed class Binding
        {
            internal readonly MethodInfo Extract;
            internal readonly Action<string, long> EnsureSpace;
            internal readonly Func<long, long> ExpansionLimit;
            private readonly Func<string, bool, string[]> split;

            internal Binding(Assembly core)
            {
                Type extractor = core.GetType(Downloads + "ZipExtractor", true)!;
                Type paths = core.GetType(Downloads + "ZipEntryPaths", true)!;
                Extract = Require(extractor, "Extract", typeof(void),
                    typeof(string), typeof(string), typeof(CancellationToken));
                EnsureSpace = (Action<string, long>)Require(extractor, "EnsureAvailableSpace",
                    typeof(void), typeof(string), typeof(long)).CreateDelegate(typeof(Action<string, long>));
                ExpansionLimit = (Func<long, long>)Require(extractor, "ExpansionLimit",
                    typeof(long), typeof(long)).CreateDelegate(typeof(Func<long, long>));
                split = (Func<string, bool, string[]>)Require(paths, "Split", typeof(string[]),
                    typeof(string), typeof(bool)).CreateDelegate(typeof(Func<string, bool, string[]>));
            }

            private static MethodInfo Require(Type type, string name, Type result, params Type[] args)
            {
                var method = type.GetMethod(name, StaticMethods | BindingFlags.ExactBinding, null, args, null);
                if (method == null || method.ReturnType != result || method.IsGenericMethod)
                    throw new MissingMethodException(type.FullName, name);
                return method;
            }

            internal string?[] ValidatePaths(string[] names)
            {
                var mapped = new string[names.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    string[] components = split(names[i], Path.DirectorySeparatorChar == '\\');
                    if (components.Length == 0 || components.Length > 32)
                        throw new InvalidDataException("Invalid TUF archive path depth: " + names[i]);
                    mapped[i] = string.Join("/", components)
                        + (names[i].EndsWith("/", StringComparison.Ordinal) ? "/" : "");
                }
                return mapped;
            }
        }
    }
}
