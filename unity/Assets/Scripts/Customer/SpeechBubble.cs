using UnityEngine;
using UnityEngine.UI;

namespace Omamagoto.Customer
{
    /// <summary>
    /// くまの頭の横に出す、ふきだし（もぐもぐ・おいしい！・しょっぱい… など）。
    /// お客さんのカメラ（2 台目のモニター）に重ねて描く（Canvas は Screen Space - Camera）。
    /// 文字は Windows の日本語のフォント（游ゴシック・メイリオ）を使う（フォントのファイルを入れなくてよい）
    /// </summary>
    public class SpeechBubble : MonoBehaviour
    {
        [SerializeField] Camera viewCamera;
        [Tooltip("ふきだしを付ける所（くまの頭）")]
        [SerializeField] Transform anchor;
        [Tooltip("頭から見て、ふきだしをずらす量（画面の点）")]
        [SerializeField] Vector2 offset = new Vector2(230, 230);
        [SerializeField] RectTransform panel;
        [SerializeField] Text label;
        [Tooltip("くまの声（2026-12-21）。なければ、同じ物についている GuestVoice を使う。声のファイルがなければ、ふきだしだけ")]
        [SerializeField] GuestVoice voice;

        /// <summary>最後に出したことばを、声で言い終わるまでの秒数（声がなければ 0）</summary>
        public float SpokenSeconds { get; private set; }

        float hideAt = -1;
        float shownAt;
        Canvas canvas;

        /// <summary>今出ている文字（出ていなければ null。テスト用）</summary>
        public string Shown => panel != null && panel.gameObject.activeSelf ? label.text : null;

        void Awake()
        {
            canvas = GetComponent<Canvas>();
            if (label != null && label.font == null)
            {
                label.font = Font.CreateDynamicFontFromOSFont(new[] { "Yu Gothic UI", "Meiryo UI", "Meiryo", "MS Gothic" }, 64);
            }
            Hide();
        }

        /// <summary>ふきだしを出す。seconds が 0 より大きければ、その秒数で消える</summary>
        public void Show(string text, float seconds = 0)
        {
            if (voice == null) voice = GetComponent<GuestVoice>();
            SpokenSeconds = voice != null ? voice.Say(text) : 0;
            // 声が長いときは、言い終わるまで、ふきだしを消さない
            if (seconds > 0) seconds = Mathf.Max(seconds, SpokenSeconds + 0.2f);
            label.text = Wrap(text);
            panel.gameObject.SetActive(true);
            shownAt = Time.time;
            hideAt = seconds > 0 ? Time.time + seconds : -1;
            UpdatePosition();
        }

        /// <summary>1 行の文字の数の目安。長い行は、ここで改行する（日本語は空白がないので、自分で折る。2026-12-21）</summary>
        public const int MaxPerLine = 9;

        /// <summary>
        /// 長い行を折る。「と・の・が・は・を・に・、」のあとで折れる所があればそこで、なければ MaxPerLine 文字で折る。
        /// 最後の 1〜2 文字（「！」など）だけが次の行にならないようにする
        /// </summary>
        public static string Wrap(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var lines = new System.Collections.Generic.List<string>();
            foreach (string raw in text.Split('\n'))
            {
                string rest = raw;
                while (rest.Length > MaxPerLine + 2)
                {
                    int cut = -1;
                    for (int i = MaxPerLine; i >= 3; i--)
                    {
                        if ("との がはをに、".IndexOf(rest[i - 1]) >= 0) { cut = i; break; }
                    }
                    if (cut < 0) cut = MaxPerLine;
                    lines.Add(rest.Substring(0, cut));
                    rest = rest.Substring(cut);
                }
                lines.Add(rest);
            }
            return string.Join("\n", lines);
        }

        public void Hide()
        {
            if (panel != null) panel.gameObject.SetActive(false);
            hideAt = -1;
        }

        void LateUpdate()
        {
            if (panel == null || !panel.gameObject.activeSelf) return;
            if (hideAt > 0 && Time.time >= hideAt)
            {
                Hide();
                return;
            }
            UpdatePosition();
            // ぽんと出る（はじめの 0.2 秒で、少し大きくなってから元の大きさ）
            float t = Mathf.Clamp01((Time.time - shownAt) / 0.2f);
            float pop = t < 1 ? Mathf.Lerp(0.6f, 1.08f, t) : 1f;
            panel.localScale = Vector3.one * pop;
        }

        void UpdatePosition()
        {
            if (anchor == null || viewCamera == null || canvas == null) return;
            Vector3 screen = viewCamera.WorldToScreenPoint(anchor.position);
            var area = (RectTransform)canvas.transform;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(area, screen, viewCamera, out Vector2 local))
            {
                panel.anchoredPosition = KeepInside(local + offset, area.rect);
            }
        }

        /// <summary>ふきだしが画面の外に出ないように、位置を内側へ寄せる（ふちから margin 点あける）</summary>
        Vector2 KeepInside(Vector2 position, Rect area)
        {
            const float margin = 24;
            Vector2 size = panel.sizeDelta;
            Vector2 pivot = panel.pivot;
            float left = position.x - pivot.x * size.x, right = position.x + (1 - pivot.x) * size.x;
            float top = position.y + (1 - pivot.y) * size.y;
            if (right > area.xMax - margin) position.x -= right - (area.xMax - margin);
            if (left < area.xMin + margin) position.x += (area.xMin + margin) - left;
            if (top > area.yMax - margin) position.y -= top - (area.yMax - margin);
            return position;
        }
    }
}
