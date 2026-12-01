using System.Collections.Generic;
using Omamagoto.Events;
using Omamagoto.Kitchen;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.Testing
{
    /// <summary>
    /// カメラのかわりに、マウスでコンロの上の野菜を動かす（カメラがつなげないときに、画面での出方を試す用。2026-11-30）。
    /// カメラ（camera/veg_watch.py）と同じ items（zone: "stove"）を送り続けるので、画面の動き（StoveItemsView）は本番と同じになる。
    ///
    ///   V             野菜のテストを始める / 終わる（ピーマンとブロッコリーが、コンロの手前に出る）
    ///   マウスの左    野菜をつかんで動かす（フライパンの上で放すと、ふちを越えて中に落ちる）
    ///   マウスの右    野菜を消す
    ///   N             次の種類の野菜を 1 つふやす（8 種類を順に）
    ///   B             まな板の上の野菜を、次の種類にかえる（いつでも使える。C で切る・A でフライパンへ は KeyboardEventSender）
    ///
    /// 動かせるのはカメラが見る範囲と同じ、コンロの左右のはばの中（手前は台のはしまで）。
    /// </summary>
    [RequireComponent(typeof(EventRouter))]
    public class VegetableTestSender : MonoBehaviour
    {
        /// <summary>出せる野菜の名前（items の item。Art/Models/Food の 8 種類）</summary>
        public static readonly string[] Kinds = { "pepper", "broccoli", "carrot", "eggplant", "onion", "corn", "chili", "napa_cabbage" };

        [Tooltip("つかめる距離（画面のピクセル）")]
        [SerializeField] float pickPixels = 70;
        [Tooltip("items を送る間かくの秒数（StoveItemsView は 1 秒届かないと消すので、それより短く）")]
        [SerializeField] float sendInterval = 0.1f;

        LocalEventSender sender;
        DemoPlayer demo;
        readonly List<SeenItem> items = new List<SeenItem>();
        bool testing;
        int dragging = -1;
        int nextKind = 2;
        int boardKind;
        float lastSent = -999;
        GUIStyle textStyle;

        /// <summary>テスト中か</summary>
        public bool IsTesting => testing;

        void Awake()
        {
            sender = new LocalEventSender("mouse", GetComponent<EventRouter>());
            demo = GetComponent<DemoPlayer>(); // なくてもよい
        }

        void Update()
        {
            // 再生中にスクリプトを読み直すと、ふつうのクラス（LocalEventSender）は空になる。そのときは作り直す（2026-12-01）
            if (sender == null) sender = new LocalEventSender("mouse", GetComponent<EventRouter>());
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.vKey.wasPressedThisFrame) SetTesting(!testing);
            if (keyboard != null && keyboard.bKey.wasPressedThisFrame) NextBoardVegetable();
            if (!testing) return;

            if (keyboard != null && keyboard.nKey.wasPressedThisFrame) AddNext();
            HandleMouse();

            if (Time.time - lastSent >= sendInterval)
            {
                sender.Items("stove", items.ToArray());
                lastSent = Time.time;
            }
        }

        /// <summary>まな板の野菜を、次の種類にかえる（B キー・テストのボタン）</summary>
        public void NextBoardVegetable()
        {
            if (demo != null) demo.StopByUser();
            boardKind = (boardKind + 1) % Kinds.Length;
            sender.VegetablePosition(Kinds[boardKind], 0.5f, 0.5f, 0);
        }

        /// <summary>今まな板に出している野菜の名前</summary>
        public string BoardVegetable => Kinds[boardKind];

        /// <summary>コンロの野菜のテストを始める / やめる（V キー・テストのボタン）</summary>
        public void ToggleTesting() => SetTesting(!testing);

        void SetTesting(bool on)
        {
            testing = on;
            dragging = -1;
            items.Clear();
            if (!on)
            {
                sender.Items("stove"); // 空の一覧 → 全部消える
                return;
            }
            if (demo != null) demo.StopByUser();
            // コンロの手前のはし（フライパンの外）に、左右に 1 つずつ
            items.Add(new SeenItem { Item = "pepper", X = 0.2f, Y = 0.1f });
            items.Add(new SeenItem { Item = "broccoli", X = 0.8f, Y = 0.1f });
            nextKind = 2;
            lastSent = -999;
        }

        /// <summary>コンロの野菜を 1 つ足す（N キー・テストのボタン）。テスト中でなければ、テストを始める</summary>
        public void AddNext()
        {
            if (!testing) SetTesting(true);
            AddNextKind();
        }

        void AddNextKind()
        {
            items.Add(new SeenItem { Item = Kinds[nextKind], X = 0.5f, Y = 0.1f });
            nextKind = (nextKind + 1) % Kinds.Length;
        }

        void HandleMouse()
        {
            var mouse = Mouse.current;
            var camera = Camera.main;
            if (mouse == null || camera == null) return;
            Vector2 pointer = mouse.position.ReadValue();

            if (TestButtonPanel.IsOverPanel(pointer)) return; // テストのボタンを押しているときは、野菜をつかまない
            if (mouse.leftButton.wasPressedThisFrame) dragging = Nearest(camera, pointer);
            if (mouse.leftButton.wasReleasedThisFrame) dragging = -1;
            if (mouse.rightButton.wasPressedThisFrame)
            {
                int index = Nearest(camera, pointer);
                if (index >= 0) items.RemoveAt(index);
                dragging = -1;
            }

            if (dragging >= 0 && dragging < items.Count && TryPointOnKitchen(camera, pointer, out Vector2 uv))
            {
                var item = items[dragging];
                item.X = uv.x;
                item.Y = uv.y;
                items[dragging] = item;
            }
        }

        /// <summary>マウスにいちばん近い野菜（画面の上で pickPixels より遠ければ -1）</summary>
        int Nearest(Camera camera, Vector2 pointer)
        {
            int best = -1;
            float bestDistance = pickPixels;
            for (int i = 0; i < items.Count; i++)
            {
                // 野菜の真ん中あたり（のる面から 4 cm 上）を、画面の位置にする
                Vector3 world = KitchenLayout.StoveAreaToWorld(items[i].X, items[i].Y) + Vector3.up * 0.04f;
                Vector3 screen = camera.WorldToScreenPoint(world);
                if (screen.z <= 0) continue;
                float distance = Vector2.Distance(pointer, screen);
                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// マウスの指す所 → items の位置（u：コンロの左 0 → 右 1、v：台の手前 0 → コンロの奥 1）。
        /// 見えている物（コンロ・フライパン・台）に当たった所を使う。当たらなければ、コンロの天板の高さの面
        /// </summary>
        static bool TryPointOnKitchen(Camera camera, Vector2 pointer, out Vector2 uv)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            Vector3 point;
            if (Physics.Raycast(ray, out RaycastHit hit, 5f)) point = hit.point;
            else
            {
                var plane = new Plane(Vector3.up, KitchenLayout.ToWorld(0, 0, KitchenLayout.StoveTopZ));
                if (!plane.Raycast(ray, out float distance))
                {
                    uv = default;
                    return false;
                }
                point = ray.GetPoint(distance);
            }

            float xMm = point.x * 1000, yMm = point.z * 1000;
            uv = new Vector2(
                Mathf.Clamp01((xMm - KitchenLayout.StoveX) / KitchenLayout.StoveWidth),
                Mathf.Clamp01(yMm / (KitchenLayout.StoveY + KitchenLayout.StoveDepth)));
            return true;
        }

        void OnGUI()
        {
            if (!testing) return;
            if (textStyle == null)
            {
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                textStyle.normal.textColor = Color.white;
            }
            const string help = "野菜のテスト：左ドラッグで動かす・右クリックで消す・N でふやす・V で終わる（まな板：B でかえる・C で切る・A で入れる）";
            var area = new Rect(8, Screen.height - 36, 640, 28);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 6, area.y + 4, area.width - 12, 20), help, textStyle);
        }
    }
}
