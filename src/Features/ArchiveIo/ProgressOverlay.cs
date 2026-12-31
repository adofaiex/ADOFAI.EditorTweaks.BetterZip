using System;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace ADOFAI.EditorTweaks.BetterZip.Features.ArchiveIo
{
    // Created lazily on the Unity thread. No raycaster, event system or per-frame file access.
    internal sealed class ProgressOverlay
    {
        private const int DelayMs = 500;
        private const int Width = 536, Height = 116, Inset = 24;
        private const int TrackWidth = Width - 2 * Inset;
        private static ProgressOverlay? view;
        private static bool unavailable;

        private GameObject root = null!;
        private CanvasGroup group = null!;
        private RectTransform panel = null!;
        private Text title = null!, percent = null!, size = null!;
        private RawImage fill = null!;
        private Texture2D rounded = null!, gradient = null!;
        private Sprite background = null!;
        private Font font = null!;
        private ExtractionProgress? last;
        private long nextRefresh;
        private float alpha;

        public static void Update(ExtractionProgress? progress)
        {
            if (unavailable) return;
            if (progress != null && progress.Clock.ElapsedMilliseconds < DelayMs) progress = null;
            if (progress == null && view == null) return;
            try
            {
                if (view == null)
                {
                    view = new ProgressOverlay();
                    view.Build();
                }
                view.Render(progress);
            }
            catch (Exception e)
            {
                Destroy();
                unavailable = true;
                Main.Log("[ArchiveIo] Progress UI disabled: " + e.GetBaseException().Message);
            }
        }

        public static void Destroy()
        {
            unavailable = false;
            if (view == null) return;
            Object.Destroy(view.root);
            Object.Destroy(view.background);
            Object.Destroy(view.rounded);
            Object.Destroy(view.gradient);
            Object.Destroy(view.font);
            view = null;
        }

        private void Build()
        {
            root = new GameObject("BetterZip · Extraction", typeof(RectTransform), typeof(Canvas), typeof(CanvasGroup));
            Object.DontDestroyOnLoad(root);
            Canvas canvas = root.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 32760;
            group = root.GetComponent<CanvasGroup>();
            group.blocksRaycasts = group.interactable = false;
            group.alpha = 0;

            panel = Child((RectTransform)root.transform, "Card", 0, 0, Width, Height);
            panel.anchorMin = panel.anchorMax = new Vector2(.5f, .08f);
            panel.pivot = new Vector2(.5f, 0f);
            rounded = new Texture2D(32, 32, TextureFormat.RGBA32, false);
            rounded.wrapMode = TextureWrapMode.Clamp;
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                float distance = Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f));
                rounded.SetPixel(x, y, new Color(1, 1, 1, Mathf.Clamp01(16f - distance)));
            }
            rounded.Apply(false, true);
            background = Sprite.Create(rounded, new Rect(0, 0, 32, 32), new Vector2(.5f, .5f),
                100, 0, SpriteMeshType.FullRect, new Vector4(15, 15, 15, 15));
            Image card = panel.gameObject.AddComponent<Image>();
            card.type = Image.Type.Sliced;
            card.sprite = background;
            card.raycastTarget = false;
            card.color = new Color32(8, 12, 20, 205);

            // Dynamic fallback keeps Chinese glyphs available with the same UI code on every locale.
            font = Font.CreateDynamicFontFromOSFont(
                new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI", "Arial" }, 24);
            title = Label("Status", Inset, 12, 374, 24, TextAnchor.MiddleLeft, Color.white);
            percent = Label("Percent", Width - Inset - 112, 12, 112, 25, TextAnchor.MiddleRight,
                new Color32(118, 220, 255, 255));
            size = Label("Bytes", Inset, 71, TrackWidth, 18, TextAnchor.MiddleLeft,
                new Color32(195, 208, 222, 255));

            RawImage track = Child(panel, "Track", Inset, 57, TrackWidth, 6).gameObject.AddComponent<RawImage>();
            track.raycastTarget = false;
            track.color = new Color(1f, 1f, 1f, .18f);
            gradient = new Texture2D(128, 1, TextureFormat.RGBA32, false);
            gradient.wrapMode = TextureWrapMode.Clamp;
            for (int x = 0; x < 128; x++)
                gradient.SetPixel(x, 0, Color.Lerp(new Color32(55, 195, 255, 255),
                    new Color32(255, 90, 77, 255), x / 127f));
            gradient.Apply(false, true);
            fill = Child(panel, "Fill", Inset, 57, 0, 6).gameObject.AddComponent<RawImage>();
            fill.texture = gradient;
            fill.raycastTarget = false;
        }

        private static RectTransform Child(RectTransform parent, string name, int x, int y, int w, int h)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            rect.pivot = rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
            return rect;
        }

        private Text Label(string name, int x, int y, int width, int points, TextAnchor alignment, Color color)
        {
            Text label = Child(panel, name, x, y, width, 38).gameObject.AddComponent<Text>();
            label.raycastTarget = false;
            label.font = font;
            label.fontSize = points;
            label.alignment = alignment;
            label.color = color;
            label.supportRichText = false;
            label.verticalOverflow = VerticalWrapMode.Overflow;
            return label;
        }

        private void Render(ExtractionProgress? p)
        {
            if (p == null && alpha == 0f) return;
            if (!root.activeSelf) root.SetActive(true);
            float delta = Mathf.Min(Time.unscaledDeltaTime, .05f);
            alpha = Mathf.MoveTowards(alpha, p == null ? 0 : 1, delta / (p == null ? .20f : .15f));
            group.alpha = alpha;
            if (p == null)
            {
                if (last != null && last.Published)
                {
                    title.text = Localization.Text("finish");
                    percent.text = "100%";
                    fill.rectTransform.anchoredPosition = new Vector2(Inset, -57);
                    fill.rectTransform.sizeDelta = new Vector2(TrackWidth, 6);
                    size.text = $"{last.Written / 1048576d:0.0} MiB";
                    last = null;
                }
                if (alpha == 0f) { root.SetActive(false); last = null; }
                return;
            }

            float scale = Mathf.Min(Mathf.Max(Screen.width / 1920f, .80f), Screen.height / 840f);
            panel.localScale = Vector3.one * Mathf.Min(scale, Screen.width * .92f / Width);
            long now = p.Clock.ElapsedMilliseconds;
            long total = p.Total;
            long written = p.Written;
            ExtractionStage stage = p.Stage;
            bool measured = stage == ExtractionStage.Unpack && total > 0;
            float fraction = measured ? Mathf.Clamp01((float)written / total) : 0f;
            if (measured || stage == ExtractionStage.Finish)
            {
                fill.rectTransform.anchoredPosition = new Vector2(Inset, -57);
                fill.rectTransform.sizeDelta = new Vector2(TrackWidth * (measured ? fraction : 1f), 6);
            }
            else
            {
                float offset = Mathf.PingPong(now / 950f, 1f) * TrackWidth * .78f;
                fill.rectTransform.anchoredPosition = new Vector2(Inset + offset, -57);
                fill.rectTransform.sizeDelta = new Vector2(TrackWidth * .22f, 6);
            }

            if (p == last && now < nextRefresh) return;
            last = p;
            nextRefresh = now + 75;
            string key = stage == ExtractionStage.Inspect ? "inspect"
                : stage == ExtractionStage.DecodeNames ? "decodeNames"
                : stage == ExtractionStage.Finish ? "finish" : p.InnerTar ? "unpackTar" : "unpack";
            title.text = Localization.Text(key);
            percent.text = measured ? Mathf.Min(99, Mathf.FloorToInt(100 * fraction)) + "%" : "";
            size.text = measured ? $"{written / 1048576d:0.0} / {total / 1048576d:0.0} MiB" : "BetterZip";
        }
    }
}
