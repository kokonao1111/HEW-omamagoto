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
            label.text = text;
            panel.gameObject.SetActive(true);
            shownAt = Time.time;
            hideAt = seconds > 0 ? Time.time + seconds : -1;
            UpdatePosition();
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
