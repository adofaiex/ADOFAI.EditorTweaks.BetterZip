using System.Collections.Concurrent;
using System.Threading;
using ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo;
using ADOFAI.EditorTweaks.BetterZip.Patching;
using UnityModManagerNet;

namespace ADOFAI.EditorTweaks.BetterZip
{
    public static class Main
    {
        public static UnityModManager.ModEntry? Mod { get; private set; }
        public static Settings Settings { get; private set; } = null!;
        internal static int UnityThreadId { get; private set; }
        private static readonly ConcurrentQueue<string> messages = new ConcurrentQueue<string>();

        public static bool Load(UnityModManager.ModEntry modEntry)
        {
            UnityThreadId = Thread.CurrentThread.ManagedThreadId;
            Mod = modEntry;
            Localization.Load(modEntry);
            Settings = Settings.Load(modEntry);
            Settings.EnsureDefaults();
            modEntry.OnToggle = OnToggle;
            modEntry.OnGUI = Settings.OnGUI;
            modEntry.OnSaveGUI = Settings.OnSaveGUI;
            modEntry.OnUpdate = (entry, dt) =>
            {
                while (messages.TryDequeue(out string message)) entry.Logger.Log(message);
                TufCompatibility.Update();
                ExtractionJob.Update(Settings.ShowThirdPartyProgress ? BetterZipAPI.CurrentProgress : null);
            };
            modEntry.Logger.Log("ADOFAI.EditorTweaks.BetterZip loaded.");
            return true;
        }

        private static bool OnToggle(UnityModManager.ModEntry modEntry, bool value)
        {
            if (value)
            {
                modEntry.Logger.Log("ADOFAI.EditorTweaks.BetterZip enabled.");
                PatchManager.ApplyAll(modEntry.Info.Id);
            }
            else
            {
                modEntry.Logger.Log("ADOFAI.EditorTweaks.BetterZip disabled.");
                ExtractionJob.Shutdown();
                PatchManager.UnpatchAll();
            }
            return true;
        }

        public static void Log(string message)
        {
            if (Thread.CurrentThread.ManagedThreadId == UnityThreadId) Mod?.Logger.Log(message);
            else messages.Enqueue(message);
        }
    }
}
