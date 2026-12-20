using System;
using System.Collections.Generic;
using Omamagoto.Events;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.Testing
{
    /// <summary>
    /// テスト用のボタンを、画面の右に並べる（2026-12-01）。カメラ・デバイス・サーバーがなくても、マウスで押して画面を動かせる。
    /// 中身はキーの操作（KeyboardEventSender・VegetableTestSender）と同じ。ボタンには、同じことをするキーも書いてある。
    ///
    /// - エディターで再生したときは、はじめから出す。書き出したアプリ（展示）では、はじめは出さない
    /// - F2 キーで出す / 消す
    /// </summary>
    [RequireComponent(typeof(EventRouter))]
    public class TestButtonPanel : MonoBehaviour
    {
        /// <summary>ボタン 1 つ。group は見出し（同じ見出しのボタンは、ならべて出す）</summary>
        public struct Button
        {
            public string Group;
            public string Label;
            public Action Action;
        }

        [Tooltip("書き出したアプリでも、はじめから出すか（エディターでは、いつもはじめから出す）")]
        [SerializeField] bool showInBuild;

        [Tooltip("ボタンの窓の幅（1080 の高さの画面のときのピクセル。画面が大きいと、そのぶん大きくなる）")]
        [SerializeField] float panelWidth = 380;

        /// <summary>今のボタンの窓の場所（画面のピクセル。左上が原点）。消しているときは空</summary>
        static Rect panelScreenRect;

        KeyboardEventSender keyboard;
        Kitchen.BoardVegetableView board;
        VegetableTestSender vegetables;
        CuttingStageView cuttingStage;
        readonly List<Button> buttons = new List<Button>();
        bool visible;
        GUIStyle headerStyle;
        GUIStyle buttonStyle;

        /// <summary>並べるボタン（テストからも押せる）</summary>
        public IReadOnlyList<Button> Buttons => buttons;

        /// <summary>ボタンの窓を出しているか</summary>
        public bool Visible
        {
            get => visible;
            set
            {
                visible = value;
                if (!visible) panelScreenRect = Rect.zero;
            }
        }

        /// <summary>
        /// マウスの位置（Input System の位置。左下が原点）が、ボタンの窓の上か。
        /// ボタンを押したときに、うしろの野菜をつかまないようにするため（VegetableTestSender）
        /// </summary>
        public static bool IsOverPanel(Vector2 pointer)
        {
            if (panelScreenRect.width <= 0) return false;
            return panelScreenRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));
        }

        void Awake()
        {
            keyboard = GetComponent<KeyboardEventSender>();
            if (keyboard == null) keyboard = gameObject.AddComponent<KeyboardEventSender>(); // ボタンの中身は、キーの操作と同じ
            vegetables = GetComponent<VegetableTestSender>(); // なくてもよい
            cuttingStage = GetComponent<CuttingStageView>();
            if (cuttingStage == null) cuttingStage = gameObject.AddComponent<CuttingStageView>(); // 野菜を切る画面（12-08）
            Visible = Application.isEditor || showInBuild;
            MakeButtons();
        }

        void OnDisable()
        {
            panelScreenRect = Rect.zero;
        }

        void Update()
        {
            // 再生中にスクリプトを読み直すと、ボタンの一覧（Action）が空になる。そのときは作り直す
            if (buttons.Count == 0)
            {
                keyboard = GetComponent<KeyboardEventSender>();
                vegetables = GetComponent<VegetableTestSender>();
                cuttingStage = GetComponent<CuttingStageView>();
                if (cuttingStage == null) cuttingStage = gameObject.AddComponent<CuttingStageView>();
                if (keyboard != null) MakeButtons();
            }
            if (Keyboard.current != null && Keyboard.current.f2Key.wasPressedThisFrame) Visible = !Visible;
        }

        void MakeButtons()
        {
            // 包丁をその向きで野菜に当てて振り下ろす（当てた向きで切れる）。いちばん上に出す
            Add("包丁で切る（当てた向きで切れる）", "縦に切る", () => keyboard.CutWithKnife(90));
            Add("包丁で切る（当てた向きで切れる）", "横に切る", () => keyboard.CutWithKnife(0));
            Add("包丁で切る（当てた向きで切れる）", "ななめに切る", () => keyboard.CutWithKnife(45));

            if (vegetables != null) Add("まな板", "野菜を出す（B）", vegetables.NextBoardVegetable); // 12-07：かえる → 出す
            if (vegetables != null) Add("まな板", "野菜を減らす（X）", vegetables.RemoveLastVegetable); // 12-07
            if (vegetables != null) Add("まな板", "マウスの包丁 オン・オフ（T）", vegetables.ToggleKnifeMode); // 12-08
            if (cuttingStage != null) Add("まな板", "野菜を切る画面（G）", cuttingStage.Toggle); // 12-08
            Add("まな板", "フライパンへ（A）", keyboard.AddToPan);
            // 包丁を野菜に当てないので、振っても切れない（本番で、包丁が野菜からはなれた所で振ったとき）
            Add("まな板", "包丁を振るだけ（K）", keyboard.Swing);
            // 包丁の向きなしで「切った」を送る（カメラが包丁を見ていないとき）。決まった向きで割れる
            Add("まな板", "向きなしで切る（C）", keyboard.Cut);

            Add("火", "切（0）", () => keyboard.Fire(0));
            Add("火", "弱（1）", () => keyboard.Fire(1));
            Add("火", "中（2）", () => keyboard.Fire(2));
            Add("火", "強（3）", () => keyboard.Fire(3));
            // つまみを少しずつ回す（本物のように、回した分だけ強くなる。↑↓ キーでも回せる）
            Add("火", "つまみ 強く（↑）", () => keyboard.TurnKnobBy(15));
            Add("火", "つまみ 弱く（↓）", () => keyboard.TurnKnobBy(-15));

            if (vegetables != null)
            {
                Add("コンロの野菜", "マウスで動かす（V）", vegetables.ToggleTesting);
                Add("コンロの野菜", "1 つ足す（N）", vegetables.AddNext);
            }

            Add("味つけ", "塩（S）", () => keyboard.Shake("salt"));
            Add("味つけ", "こしょう（P）", () => keyboard.Shake("pepper"));

            Add("提供・お客さん", "ニンジンとたまねぎ・おいしい（F5）", () => keyboard.ServeDish(95, "good", new[] { "carrot", "onion" }, "good", "good", "none"));
            Add("提供・お客さん", "ナス・生焼け（F6）", () => keyboard.ServeDish(60, "undercooked", new[] { "eggplant" }, "undercooked", "low", "good"));
            Add("提供・お客さん", "ピーマン・しょっぱい（F7）", () => keyboard.ServeDish(45, "too_salty", new[] { "pepper", "broccoli" }, "good", "high", "good"));

            Add("そのほか", "電子レンジの扉（M）", keyboard.ToggleDoor);
            Add("そのほか", "デモ（D）", keyboard.ToggleDemo);
            Add("そのほか", "リセット（R）", keyboard.ResetAll);
        }

        void Add(string group, string label, Action action)
        {
            buttons.Add(new Button { Group = group, Label = label, Action = action });
        }

        /// <summary>名前でボタンを押す（テスト用）。見つからなければ false</summary>
        public bool Press(string label)
        {
            foreach (var button in buttons)
            {
                if (button.Label != label) continue;
                button.Action();
                return true;
            }
            return false;
        }

        void OnGUI()
        {
            if (!visible) return;
            MakeStyles();

            // 画面の大きさに合わせて、まとめて大きくする（1080 の高さで 1 倍）
            float scale = Mathf.Max(0.6f, Screen.height / 1080f);
            var oldMatrix = GUI.matrix;
            GUI.matrix = Matrix4x4.Scale(new Vector3(scale, scale, 1));

            float width = panelWidth;
            float x = Screen.width / scale - width - 12;
            float y = 12;
            // 高さは中身に合わせる：画面の高さいっぱいの場所に、中身に合わせた箱（BeginVertical）を描き、描いた大きさを覚える
            GUILayout.BeginArea(new Rect(x, y, width, Screen.height / scale - y));
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.Label("テストのボタン（F2 で消す）", headerStyle);
            float inner = width - 20;
            foreach (var (group, members) in Groups())
            {
                GUILayout.Label(GroupTitle(group), headerStyle);
                int columns = ColumnsOf(group);
                for (int i = 0; i < members.Count; i += columns)
                {
                    GUILayout.BeginHorizontal();
                    for (int j = i; j < Mathf.Min(i + columns, members.Count); j++)
                    {
                        if (GUILayout.Button(members[j].Label, buttonStyle, GUILayout.Width(inner / columns - 4))) members[j].Action();
                    }
                    GUILayout.EndHorizontal();
                }
            }
            GUILayout.EndVertical();
            if (Event.current.type == EventType.Repaint)
            {
                Rect box = GUILayoutUtility.GetLastRect();
                panelScreenRect = new Rect((x + box.x) * scale, (y + box.y) * scale, box.width * scale, box.height * scale);
            }
            GUILayout.EndArea();

            GUI.matrix = oldMatrix;
        }

        /// <summary>見出し。今の様子もそえる（まな板の野菜・扉）</summary>
        string GroupTitle(string group)
        {
            if (group == "まな板")
            {
                // 今まな板に出ている野菜（カメラから届いた物もふくむ。前はボタンの道具が覚えている野菜を出していて、画面とちがった）
                if (board == null) board = FindFirstObjectByType<Kitchen.BoardVegetableView>();
                // 12-07：まな板には何個でも置ける。ここに出すのは、C キー・包丁で切れる野菜（最後に置いた・さわった野菜）
                string shown = board != null
                    ? (board.Root != null && board.Root.childCount > 0 && !board.IsCut ? board.Item : null)
                    : vegetables != null ? vegetables.BoardVegetable : null;
                string knife = vegetables != null && vegetables.KnifeMode ? "・包丁：オン" : "";
                return $"{group}（切れる野菜：{shown ?? "なし"}{knife}）";
            }
            if (group == "コンロの野菜" && vegetables != null) return $"{group}（{(vegetables.IsTesting ? "テスト中・ドラッグで動かす・右クリックで消す" : "止まっている")}）";
            if (group == "そのほか") return $"{group}（扉：{(keyboard.DoorOpen ? "開いている" : "閉まっている")}）";
            return group;
        }

        /// <summary>ボタンを、見出しごとにまとめる（並べた順のまま）</summary>
        List<(string group, List<Button> members)> Groups()
        {
            var groups = new List<(string, List<Button>)>();
            foreach (var button in buttons)
            {
                if (groups.Count == 0 || groups[groups.Count - 1].Item1 != button.Group) groups.Add((button.Group, new List<Button>()));
                groups[groups.Count - 1].Item2.Add(button);
            }
            return groups;
        }

        /// <summary>1 段に並べるボタンの数（火は短いので 4 つ、ほかは 2 つ。提供は 3 つ）</summary>
        static int ColumnsOf(string group) => group == "火" ? 4 : group == "提供・お客さん" || group.StartsWith("包丁で切る") ? 3 : 2;

        void MakeStyles()
        {
            if (headerStyle != null) return;
            headerStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold };
            headerStyle.normal.textColor = Color.white;
            buttonStyle = new GUIStyle(GUI.skin.button) { fontSize = 13, fixedHeight = 28, wordWrap = false };
        }
    }
}
