using UnityEngine;
using UnityEngine.UI;

namespace BomberRally
{
    /// <summary>
    /// 試合前の演出で画面に重ねるもの。上下の黒帯（映画のような横長の画面）と、左下のステージ名。
    /// IntroCameraDirector が実行時に作る。見た目の進み具合は 0〜1 で外から渡す。
    /// </summary>
    public class IntroOverlay : MonoBehaviour
    {
        private const float ReferenceHeight = 1080f;

        private RectTransform topBar;
        private RectTransform bottomBar;
        private RectTransform titleGroup;
        private CanvasGroup titleAlpha;
        private RectTransform accent;
        private Text title;
        private Text subtitle;
        private float barHeight;

        public static IntroOverlay Create(Transform parent, float barHeight, Color accentColor)
        {
            var go = new GameObject("IntroOverlay");
            go.transform.SetParent(parent, false);
            var overlay = go.AddComponent<IntroOverlay>();
            overlay.Build(barHeight, accentColor);
            overlay.SetBars(0f);
            overlay.SetTitle(0f);
            return overlay;
        }

        private void Build(float height, Color accentColor)
        {
            barHeight = height;
            var canvas = gameObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 500;
            var scaler = gameObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, ReferenceHeight);
            scaler.matchWidthOrHeight = 1f;

            topBar = Bar("TopBar", 1f);
            bottomBar = Bar("BottomBar", 0f);

            // 左下のステージ名。下の黒帯の少し上に出す
            titleGroup = new GameObject("Title", typeof(RectTransform)).GetComponent<RectTransform>();
            titleGroup.SetParent(transform, false);
            titleGroup.anchorMin = titleGroup.anchorMax = new Vector2(0f, 0f);
            titleGroup.pivot = new Vector2(0f, 0f);
            titleGroup.sizeDelta = new Vector2(900f, 170f);
            titleAlpha = titleGroup.gameObject.AddComponent<CanvasGroup>();

            accent = new GameObject("Accent", typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            accent.SetParent(titleGroup, false);
            accent.anchorMin = accent.anchorMax = new Vector2(0f, 0f);
            accent.pivot = new Vector2(0f, 0f);
            accent.anchoredPosition = new Vector2(0f, 8f);
            accent.sizeDelta = new Vector2(14f, 150f);
            accent.GetComponent<Image>().color = accentColor;

            title = Label("StageName", 92, FontStyle.Bold, new Vector2(40f, 58f), Color.white);
            subtitle = Label("Detail", 38, FontStyle.Bold, new Vector2(44f, 8f), accentColor);
        }

        private RectTransform Bar(string name, float anchorY)
        {
            var rt = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<RectTransform>();
            rt.SetParent(transform, false);
            rt.anchorMin = new Vector2(0f, anchorY);
            rt.anchorMax = new Vector2(1f, anchorY);
            rt.pivot = new Vector2(0.5f, anchorY);
            rt.GetComponent<Image>().color = Color.black;
            rt.GetComponent<Image>().raycastTarget = false;
            return rt;
        }

        private Text Label(string name, int size, FontStyle style, Vector2 position, Color color)
        {
            var rt = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rt.SetParent(titleGroup, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 0f);
            rt.pivot = new Vector2(0f, 0f);
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(860f, size * 1.3f);
            var text = rt.gameObject.AddComponent<Text>();
            // 実行時に作るので組み込みフォントを使う（日本語は OS のフォントで表示される）
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = size;
            text.fontStyle = style;
            text.color = color;
            text.alignment = TextAnchor.LowerLeft;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            text.raycastTarget = false;
            var shadow = rt.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.8f);
            shadow.effectDistance = new Vector2(4f, -4f);
            return text;
        }

        public void SetText(string stageName, string detail)
        {
            title.text = stageName;
            subtitle.text = detail;
        }

        /// <summary>黒帯の出具合（0 で隠れる、1 で出きる）。</summary>
        public void SetBars(float t)
        {
            float h = barHeight * Ease(t);
            topBar.sizeDelta = new Vector2(0f, h);
            bottomBar.sizeDelta = new Vector2(0f, h);
            titleGroup.anchoredPosition = new Vector2(titleGroup.anchoredPosition.x, h + 24f);
        }

        /// <summary>ステージ名の出具合。左から滑り込み、アクセントの線が伸びる。</summary>
        public void SetTitle(float t)
        {
            float e = Ease(t);
            titleAlpha.alpha = Mathf.Clamp01(t * 1.5f);
            titleGroup.anchoredPosition = new Vector2(Mathf.Lerp(-260f, 70f, e), titleGroup.anchoredPosition.y);
            accent.localScale = new Vector3(1f, Mathf.Clamp01(t * 2f), 1f);
        }

        /// <summary>少し行き過ぎてから戻る動き。</summary>
        private static float Ease(float t)
        {
            t = Mathf.Clamp01(t);
            const float c1 = 1.3f;
            const float c3 = c1 + 1f;
            return 1f + c3 * Mathf.Pow(t - 1f, 3f) + c1 * Mathf.Pow(t - 1f, 2f);
        }
    }
}
