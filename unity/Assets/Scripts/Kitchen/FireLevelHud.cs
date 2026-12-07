using UnityEngine;
using UnityEngine.UI;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 画面の左下に、今の火の強さ（弱火・中火・強火）を文字と 3 つの目盛りで出す。
    ///
    /// - 強さが変わった瞬間は大きく出して、すぐ元の大きさにもどす（ポンと出る）
    /// - 火を消したときは「火を消した」を少し出してから、うすくして消す
    ///
    /// 表示（Canvas）は再生したときにコードで作る。このコンポーネントは GasBurnerView と同じ物に付ける。
    ///
    /// 2026-12-07：ユーザー「この表示いらない」→ ふだんは出さない（ShowOnScreen = false）。
    /// 古いシーンにこの部品が残っていても、画面には出ない。戻すときは ShowOnScreen を true にする
    /// </summary>
    public class FireLevelHud : MonoBehaviour
    {
        [SerializeField] GasBurnerView burner;
        [Tooltip("文字の大きさ（画面の高さ 1080 のとき）")]
        [SerializeField] int fontSize = 64;
        [Tooltip("変わった瞬間に、何倍の大きさで出すか")]
        [SerializeField] float popScale = 1.5f;
        [Tooltip("大きく出たのが、元の大きさにもどるまでの時間（秒）")]
        [SerializeField] float popSeconds = 0.35f;
        [Tooltip("「火を消した」を出しておく時間（秒）。そのあと、うすくして消す")]
        [SerializeField] float offMessageSeconds = 1.5f;

        /// <summary>画面に出すか。12-07 から出さない（テストでは true にして確かめる）</summary>
        public static bool ShowOnScreen = false;

        /// <summary>火の強さ 0〜3 ごとの文字</summary>
        public static readonly string[] Names = { "火を消した", "弱火", "中火", "強火" };

        /// <summary>火の強さ 0〜3 ごとの色（弱は青、中はだいだい、強は赤）</summary>
        static readonly Color[] LevelColors =
        {
            new Color(0.75f, 0.75f, 0.75f),
            new Color(0.35f, 0.7f, 1f),
            new Color(1f, 0.62f, 0.15f),
            new Color(1f, 0.28f, 0.18f),
        };

        static readonly Color EmptyBarColor = new Color(1, 1, 1, 0.18f);

        RectTransform panel;
        CanvasGroup group;
        Text label;
        Image[] bars;
        float secondsSinceChange = float.PositiveInfinity;

        /// <summary>今出している文字（テスト用）</summary>
        public string Text => label.text;

        /// <summary>見えているか（テスト用）</summary>
        public bool IsVisible => group.alpha > 0.01f;

        void Awake()
        {
            if (burner == null) burner = GetComponent<GasBurnerView>();
            BuildUi();
            group.alpha = 0;
        }

        void OnEnable()
        {
            burner.LevelChanged += Show;
        }

        void OnDisable()
        {
            burner.LevelChanged -= Show;
        }

        /// <summary>強さが変わった：文字・色・目盛りを変えて、ポンと出す</summary>
        void Show(int level)
        {
            label.text = Names[level];
            label.color = LevelColors[level];
            for (int i = 0; i < bars.Length; i++)
                bars[i].color = i < level ? LevelColors[level] : EmptyBarColor;
            secondsSinceChange = 0;
        }

        void Update()
        {
            secondsSinceChange += Time.deltaTime;

            // ポンと出る：大きく出て、すぐ元の大きさにもどる
            float fade = Mathf.Exp(-secondsSinceChange / (popSeconds / 3));
            panel.localScale = Vector3.one * (1 + (popScale - 1) * fade);

            group.alpha = ShowOnScreen ? TargetAlpha() : 0;
        }

        /// <summary>火がついている間は出しておく。消したあとは少し出して、うすくして消す</summary>
        float TargetAlpha()
        {
            if (float.IsPositiveInfinity(secondsSinceChange)) return 0;
            if (burner.Level > 0) return 1;
            return Mathf.Clamp01(1 - (secondsSinceChange - offMessageSeconds) / 0.5f);
        }

        // ---- 表示を作る ----

        void BuildUi()
        {
            var canvasObject = new GameObject("FireLevelHud", typeof(RectTransform));
            canvasObject.transform.SetParent(transform, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay; // キッチンの画面（Display 1）
            canvas.sortingOrder = 10;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1;

            panel = NewRect("Panel", canvasObject.transform);
            panel.anchorMin = panel.anchorMax = new Vector2(0, 0);
            panel.pivot = new Vector2(0, 0);
            panel.anchoredPosition = new Vector2(40, 40);
            panel.sizeDelta = new Vector2(380, 170);
            panel.gameObject.AddComponent<Image>().color = new Color(0, 0, 0, 0.55f);
            group = panel.gameObject.AddComponent<CanvasGroup>();

            label = NewText(panel);
            bars = NewBars(panel);
        }

        Text NewText(RectTransform parent)
        {
            var rect = NewRect("Label", parent);
            rect.anchorMin = new Vector2(0, 0.42f);
            rect.anchorMax = new Vector2(1, 1);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var text = rect.gameObject.AddComponent<Text>();
            text.font = JapaneseFont(fontSize);
            text.fontSize = fontSize;
            text.fontStyle = FontStyle.Bold;
            text.alignment = TextAnchor.MiddleCenter;
            text.horizontalOverflow = HorizontalWrapMode.Overflow;
            return text;
        }

        /// <summary>弱・中・強の 3 つの目盛り（強さの数だけ色がつく）</summary>
        static Image[] NewBars(RectTransform parent)
        {
            var bars = new Image[3];
            for (int i = 0; i < bars.Length; i++)
            {
                var rect = NewRect($"Bar {i + 1}", parent);
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.22f);
                rect.sizeDelta = new Vector2(90, 26);
                rect.anchoredPosition = new Vector2((i - 1) * 105, 0);
                bars[i] = rect.gameObject.AddComponent<Image>();
                bars[i].color = EmptyBarColor;
            }
            return bars;
        }

        static RectTransform NewRect(string name, Transform parent)
        {
            var rect = new GameObject(name, typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(parent, false);
            return rect;
        }

        /// <summary>日本語が出るフォント（Windows・Mac のどちらかにあるもの）</summary>
        static Font JapaneseFont(int size)
        {
            return Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "Hiragino Sans", "Hiragino Kaku Gothic ProN", "MS Gothic" }, size);
        }
    }
}
