using ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo;
using UnityModManagerNet;
using UnityEngine;

namespace ADOFAI.EditorTweaks.BetterZip
{
    public class Settings : UnityModManager.ModSettings
    {
        public string LegacyZipEncoding = LegacyZipEncodingModes.Auto;
        public bool ShowExtractionProgress = true;
        public bool ShowThirdPartyProgress;
        public bool EnableTufCompatibility = true;

        public void OnGUI(UnityModManager.ModEntry modEntry)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label(Text("archiveIoSection"));
            ShowExtractionProgress = GUILayout.Toggle(ShowExtractionProgress, Text("progressToggle"));
            GUILayout.Label(Text("progressHint"));
            EnableTufCompatibility = GUILayout.Toggle(EnableTufCompatibility, Text("tufToggle"));
            ShowThirdPartyProgress = GUILayout.Toggle(ShowThirdPartyProgress, Text("thirdPartyProgressToggle"));
            GUILayout.Label(Text("thirdPartyProgressHint"));
            GUILayout.Label(Text("legacyZipEncoding") + "  ·  " + LegacyZipEncoding);
            string[] modes = LegacyZipEncodingModes.Values;
            for (int i = 0; i < modes.Length; i += 4)
            {
                GUILayout.BeginHorizontal();
                for (int j = i; j < i + 4 && j < modes.Length; j++)
                {
                    string mode = modes[j];
                    if (GUILayout.Button(Text("legacyZipEncoding" + mode), GUILayout.Width(92f)))
                        LegacyZipEncoding = mode;
                }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        public void OnSaveGUI(UnityModManager.ModEntry modEntry) { Save(modEntry); }

        public override void Save(UnityModManager.ModEntry modEntry)
        {
            Normalize();
            Save(this, modEntry);
        }

        public void EnsureDefaults() { Normalize(); }

        public void Normalize() { LegacyZipEncoding = LegacyZipEncodingModes.Normalize(LegacyZipEncoding); }

        public void ResetAllDefaults(UnityModManager.ModEntry modEntry)
        {
            LegacyZipEncoding = LegacyZipEncodingModes.Auto;
            ShowExtractionProgress = true;
            ShowThirdPartyProgress = false;
            EnableTufCompatibility = true;
            Normalize();
        }

        public static string Text(string key) { return Localization.Text(key); }

        public static Settings Load(UnityModManager.ModEntry modEntry) { return Load<Settings>(modEntry); }
    }
}
