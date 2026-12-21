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
    ///   V             野菜のテストを始める / 終わる（ピーマンとブロッコリーが、コンロの手前に出る）。
    ///                 12-07 から、再生したときに始まっている（testingAtStart）。カメラから野菜の位置が届いたら、自動でやめる
    ///   マウスの左    野菜をつかんで動かす（フライパンの上で放すと、ふちを越えて中に落ちる）。
    ///                 まな板の野菜・切ったかけら・フライパンや皿のピースも、つかんで動かせる（12-07。ピースは放すと落ちる）。
    ///                 コンロの野菜をまな板の上で放すと、まな板の野菜になって、C キー・包丁で切れる（まな板には何個でも置ける。
    ///                 切れるのは、最後に置いた・さわった野菜。前の野菜は、その場に残る。12-07）
    ///   皿・塩・こしょう・電子レンジ  左ドラッグで、台の上を動かせる（12-07）
    ///   電子レンジの扉  つかんで引くと、手で開けるように、マウスの向きまで開く（途中で止められる）
    ///   つまみ        コンロのつまみをつかんで、まわりを回すようにドラッグすると回る（右回りで強く）。ホイールでも回せる。
    ///                 テスト中でなくても使える（2026-12-07）
    ///   マウスの右    野菜を消す
    ///   N             次の種類の野菜を 1 つふやす（8 種類を順に）
    ///   B             まな板の上の野菜を、次の種類にかえる（いつでも使える。C で切る・A でフライパンへ は KeyboardEventSender）
    ///   フライパン    野菜のないところで、フライパン（柄でもよい）を左ドラッグすると、持ち上げて動かせる（2026-12-07）。
    ///                 持っているあいだ、ホイールで傾ける。すばやく左右に振ると、中の野菜が跳ねる。
    ///                 はなすと、コンロの近くなら五徳の上へ吸いよせて置く。ほかの所なら、まっすぐにしてゆっくり下ろし、
    ///                 ふれたら物理にまかせる（皿にかかれば斜め・台からはみ出せば落ちる。床まで落ちたら五徳にもどる）
    ///
    /// 野菜は、台の上のどこへでも動かせる（12-07。前はコンロの範囲の中だけ）。
    /// </summary>
    [RequireComponent(typeof(EventRouter))]
    public class VegetableTestSender : MonoBehaviour
    {
        /// <summary>出せる野菜の名前（items の item。Art/Models/Food の 8 種類）</summary>
        // 12-07：napa_cabbage（白菜。本物の大きさ）→ lettuce（レタス。白菜のモデルを、おもちゃの大きさ 0.5 倍で出す。カメラと同じ名前）
        public static readonly string[] Kinds = { "pepper", "broccoli", "carrot", "eggplant", "onion", "corn", "chili", "lettuce" };

        [Tooltip("つかめる距離（画面のピクセル）")]
        [SerializeField] float pickPixels = 70;
        [Tooltip("items を送る間かくの秒数（StoveItemsView は 1 秒届かないと消すので、それより短く）")]
        [SerializeField] float sendInterval = 0.1f;
        [Tooltip("再生したときから、マウスで動かせるようにする（V キーを押さなくてよい）。カメラから野菜の位置が届いたら、自動でやめる")]
        [SerializeField] bool testingAtStart = true;
        [Tooltip("持ち上げたフライパンの高さ（五徳の上から。m）")]
        [SerializeField] float panLiftHeight = 0.06f;
        [Tooltip("ホイール 1 目盛りで傾ける角度（度）")]
        [SerializeField] float panTiltPerNotch = 6f;
        /// <summary>傾けられる角度の上限（度）。12-07：40 → 75（皿に流しこめる・こぼせる）。シーンに保存しない（古い値が残らないように）</summary>
        const float panMaxTilt = PanView.MaxTilt;

        LocalEventSender sender;
        DemoPlayer demo;
        readonly List<SeenItem> items = new List<SeenItem>();
        bool testing;
        int dragging = -1;
        int nextKind = 2;
        int boardKind = -1; // 野菜を出す（B）で、はじめはピーマン（Kinds[0]）
        float lastSent = -999;
        GUIStyle textStyle;

        // フライパンを持つ（2026-12-07）
        PanView pan;
        bool holdingPan;
        Vector3 panGrabOffset; // つかんだ所から、フライパンの底の真ん中まで（横だけ）
        float panTilt;         // 傾き（度。前から見て、奥へ傾けると +）

        /// <summary>テスト中か</summary>
        public bool IsTesting => testing;

        void Awake()
        {
            sender = new LocalEventSender("mouse", GetComponent<EventRouter>());
            demo = GetComponent<DemoPlayer>(); // なくてもよい
        }

        // 2026-12-07 ユーザー「最初からカーソルで動かす前提で」：再生したときから、マウスで動かせる（自動のデモは流さない）
        void Start()
        {
            // 最初は、まな板にも何も出さない（12-07 ユーザー「最初は野菜が何もなくて」）。まな板の部品が Start で出すので、次のフレームで消す
            clearBoardNextFrame = testingAtStart;
            // 動かした電子レンジ・皿の位置の、はじめの位置（動いた分を KitchenLayout に知らせる）
            KitchenLayout.MicrowaveMovedMm = Vector2.zero;
            KitchenLayout.PlateMovedMm = Vector2.zero;
            KitchenLayout.MicrowaveDoorOpen = false;
            var microwave = GameObject.Find("Microwave");
            if (microwave != null) microwaveStart = microwave.transform.position;
            var plateObject = GameObject.Find("Plate");
            if (plateObject != null) plateStart = plateObject.transform.position;
            if (testingAtStart) SetTesting(true);
        }

        Vector3 microwaveStart, plateStart;
        bool clearBoardNextFrame;

        /// <summary>リセット：マウスのテスト中は、何もない状態にもどす（まな板の部品がリセットで野菜を出し直すので、次のフレームで消す）</summary>
        void HandleResetForTesting(ScreenEvent e)
        {
            if (!testing) return;
            items.Clear();
            clearBoardNextFrame = true;
        }

        void OnEnable()
        {
            GetComponent<EventRouter>().OnItems += HandleItemsFromOthers;
            GetComponent<EventRouter>().OnReset += HandleResetForTesting;
        }

        void OnDisable()
        {
            GetComponent<EventRouter>().OnItems -= HandleItemsFromOthers;
            GetComponent<EventRouter>().OnReset -= HandleResetForTesting;
        }

        /// <summary>
        /// カメラ（マウスではない所）から、コンロの野菜の位置が届いた：本番なので、マウスで動かすのをやめる
        /// （両方が送ると、野菜がマウスの位置とカメラの位置を行ったり来たりする）
        /// </summary>
        void HandleItemsFromOthers(ScreenEvent e)
        {
            if (!testing || (e.Zone != "stove" && e.Zone != StoveItemsView.SharedZone) || e.Device == "mouse") return;
            testing = false;
            dragging = -1;
            items.Clear();
            ReleasePan();
            ReleaseGrabbed();
            draggingProp = null;
            grabbedDoor = null;
            Debug.Log("[野菜のテスト] カメラから野菜の位置が届いたので、マウスで動かすのをやめました（V キーで、また始められます）");
        }

        void Update()
        {
            // 再生中にスクリプトを読み直すと、ふつうのクラス（LocalEventSender）は空になる。そのときは作り直す（2026-12-01）
            if (sender == null) sender = new LocalEventSender("mouse", GetComponent<EventRouter>());
            if (clearBoardNextFrame)
            {
                clearBoardNextFrame = false;
                if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
                if (board != null) board.RemoveWhole();
            }
            // 野菜を切る画面（CuttingStageView）を出しているあいだは、キッチンをマウス・キーで動かさない（見えていないので）
            if (CuttingStageView.IsOpen)
            {
                knobBusy = false;
                return;
            }
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.vKey.wasPressedThisFrame) SetTesting(!testing);
            if (keyboard != null && keyboard.bKey.wasPressedThisFrame) NextBoardVegetable();
            if (keyboard != null && keyboard.xKey.wasPressedThisFrame) RemoveLastVegetable();
            if (keyboard != null && keyboard.tKey.wasPressedThisFrame) ToggleKnifeMode();
            knobBusy = HandleKnobMouse(); // コンロのつまみは、テスト中でなくても、マウスで回せる
            if (!testing) return;

            if (keyboard != null && keyboard.nKey.wasPressedThisFrame) AddNext();
            HandleMouse();

            if (Time.time - lastSent >= sendInterval)
            {
                sender.Items("stove", items.ToArray());
                lastSent = Time.time;
            }
            ApplyPendingDoneness();
        }

        /// <summary>まな板の野菜を、次の種類にかえる（B キー・テストのボタン）</summary>
        public void NextBoardVegetable()
        {
            // 2026-12-07 ユーザー「野菜をかえる、じゃなくて、野菜を出すにして」：前の野菜は取りかえずに残し、
            // まな板の空いている所に、次の種類の野菜を 1 つ出す（ピーマン → ブロッコリー → にんじん …）
            if (demo != null) demo.StopByUser();
            boardKind = (boardKind + 1) % Kinds.Length;
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();

            // 今の丸ごとの野菜・かけらは残す（まな板の野菜は 1 つだけなので、今のは、その場で動かせる野菜にする）
            bool hadWhole = board != null && board.Item != null && !board.IsCut && board.Root != null && board.Root.childCount > 0;
            string oldItem = hadWhole ? board.Item : null;
            Vector3 oldPosition = hadWhole ? board.Root.position : default;
            float oldDoneness = hadWhole ? board.WholeDoneness : 0;
            if (board != null && board.IsCut) board.ReleasePieces();

            Vector2 spot = FreeBoardSpot(hadWhole ? (Vector3?)oldPosition : null);
            float u = (spot.x * 1000 - KitchenLayout.BoardX) / KitchenLayout.BoardWidth;
            float depthRatio = (spot.y * 1000 - KitchenLayout.BoardY) / KitchenLayout.BoardDepth;
            sender.VegetablePosition(Kinds[boardKind], u, KitchenLayout.BoardYFromFront ? depthRatio : 1 - depthRatio, 0);

            if (hadWhole && sender != null)
            {
                var aside = new SeenItem
                {
                    Item = oldItem,
                    X = (oldPosition.x * 1000 - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                    Y = oldPosition.z * 1000 / (KitchenLayout.StoveY + KitchenLayout.StoveDepth),
                };
                items.Add(aside);
                if (oldDoneness > 0) pendingDoneness.Add((KitchenLayout.StoveAreaToWorld(aside.X, aside.Y), oldDoneness, Time.time + 1f));
                if (testing)
                {
                    sender.Items("stove", items.ToArray());
                    lastSent = Time.time;
                }
            }
        }

        /// <summary>
        /// まな板の上の、ほかの野菜（コンロの野菜・前の丸ごと・かけら）と重ならない所（m。横・奥行き）。
        /// 真ん中から順に、まな板の上の何か所かをためして、空いている所。なければ真ん中
        /// </summary>
        Vector2 FreeBoardSpot(Vector3? oldWhole)
        {
            const float radius = 0.035f;
            var obstacles = ShakerFeet(null);
            foreach (var other in items)
            {
                Vector3 o = ShownPosition(other);
                obstacles.Add(Foot.Circle(new Vector2(o.x, o.z), 0.03f));
            }
            if (oldWhole.HasValue) obstacles.Add(Foot.Circle(new Vector2(oldWhole.Value.x, oldWhole.Value.z), 0.04f));
            foreach (var piece in FindObjectsByType<CookablePiece>(FindObjectsSortMode.None))
            {
                if (piece.GetComponentInParent<StoveItemsView>() != null) continue;
                if (board != null && piece.transform == board.Root) continue;
                if (TryBounds(piece.transform, out Bounds b)) obstacles.Add(Foot.FromBounds(b, rect: false));
            }
            float left = (KitchenLayout.BoardX + 40) / 1000f, right = (KitchenLayout.BoardX + KitchenLayout.BoardWidth - 40) / 1000f;
            float front = (KitchenLayout.BoardY + 40) / 1000f, back = (KitchenLayout.BoardY + KitchenLayout.BoardDepth - 40) / 1000f;
            Vector2 center = new Vector2((left + right) / 2, (front + back) / 2);
            var candidates = new List<Vector2> { center };
            for (int row = 0; row < 3; row++)
                for (int column = 0; column < 4; column++)
                    candidates.Add(new Vector2(Mathf.Lerp(left, right, column / 3f), Mathf.Lerp(front, back, row / 2f)));
            foreach (var candidate in candidates)
            {
                var foot = Foot.Circle(candidate, radius);
                bool free = true;
                foreach (var obstacle in obstacles)
                {
                    if (Separation(foot, obstacle).sqrMagnitude > 1e-10f)
                    {
                        free = false;
                        break;
                    }
                }
                if (free) return candidate;
            }
            return center;
        }

        /// <summary>
        /// 野菜を減らす（X キー・テストのボタン。12-07 ユーザー「逆に野菜を減らすのも」）。新しく出したほうから 1 つ消す：
        /// まな板の丸ごとの野菜 → コンロの野菜（あとから出した物）→ 切ったかけら
        /// </summary>
        public void RemoveLastVegetable()
        {
            if (demo != null) demo.StopByUser();
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board != null && !board.IsCut && board.Root != null && board.Root.childCount > 0)
            {
                board.RemoveWhole();
                return;
            }
            if (items.Count > 0)
            {
                items.RemoveAt(items.Count - 1);
                if (testing && sender != null)
                {
                    sender.Items("stove", items.ToArray());
                    lastSent = Time.time;
                }
                return;
            }
            if (board != null) board.RemoveLastPiece();
        }

        /// <summary>切ったかけらを消す（フライパンの中の物からも外す）</summary>
        void RemovePiece(Rigidbody piece)
        {
            if (piece == null) return;
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            if (pan != null && piece.TryGetComponent(out CookablePiece cookable)) pan.Forget(cookable);
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board != null && board.RemovePiece(piece.transform)) return;
            Destroy(piece.gameObject);
        }

        // ---------------- マウスの包丁（2026-12-08） ----------------
        // ユーザー「出てきた野菜に、カーソルが通ったら、その方向に向けて切るアニメーションが出るように。ボタンでオンオフも」。
        // オンのあいだ、カーソルが包丁になる（包丁の位置を送り続ける。刃は動かした向き）。野菜の上にすばやく入ったら、
        // 刃の線がその野菜を通るように包丁を置いて、振り下ろす（swing）。まな板の野菜は、刃の線にそって切れる（本物のカメラと同じ流れ）。
        // コンロの野菜は、通ったら、その場でまな板の野菜に変えてから切る。切ったかけらも、もう一度切れる

        bool knifeMode;
        Vector3 knifeDirection = Vector3.left; // 刃の向き（柄 → 刃先。上から見て）
        Vector3? knifeLastPoint;
        Vector2 knifeLastPointer;
        float knifeLastCut = -999;
        readonly HashSet<string> knifeInside = new HashSet<string>(); // 今カーソルが上にある野菜（入った瞬間だけ切る）

        /// <summary>マウスの包丁がオンか</summary>
        public bool KnifeMode => knifeMode;

        /// <summary>マウスの包丁をオン・オフする（T キー・テストのボタン）</summary>
        public void ToggleKnifeMode()
        {
            knifeMode = !knifeMode;
            knifeLastPoint = null;
            knifeInside.Clear();
            dragging = -1;
            ReleasePan();
            ReleaseGrabbed();
            draggingProp = null;
            grabbedDoor = null;
            if (!knifeMode && sender != null) sender.KnifeHidden();
            if (knifeMode && demo != null) demo.StopByUser();
        }

        /// <summary>包丁をカーソルの所へ。野菜の上にすばやく入ったら切る</summary>
        void MoveMouseKnife(Camera camera, Vector2 pointer)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            Vector3 point;
            if (TryHitKitchen(ray, out RaycastHit hit)) point = hit.point;
            else if (!TryPointOnPlane(camera, pointer, KitchenLayout.BoardCenter.y, out point)) return;

            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            bool hadLast = knifeLastPoint.HasValue;
            Vector2 lastPointer = hadLast ? knifeLastPointer : pointer;
            float speed = hadLast ? Vector2.Distance(pointer, lastPointer) / dt : 0; // 画面の上の速さ（ピクセル/秒）
            Vector3 swipe = Vector3.zero; // このフレームに動いた向き（上から見て）
            if (hadLast)
            {
                swipe = point - knifeLastPoint.Value;
                swipe.y = 0;
                if (swipe.magnitude > 0.002f) knifeDirection = Vector3.Slerp(knifeDirection, swipe.normalized, 0.5f).normalized;
            }
            knifeLastPoint = point;
            knifeLastPointer = pointer;

            // 切っている途中に通した分は、覚えておいて、終わったらすぐ切る（前は、まな板の部品が捨てていた。12-08）
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (pendingKnifeCut.HasValue)
            {
                var (center, direction, until) = pendingKnifeCut.Value;
                if (Time.time > until) pendingKnifeCut = null;
                else if (board == null || !board.IsSlicing)
                {
                    pendingKnifeCut = null;
                    CutAt(center, direction);
                    return;
                }
            }
            SendKnifeAt(point);

            // 野菜の上を通ったか。前のフレームのカーソルの位置から今の位置までを、細かく区切って全部調べる
            // （すばやく動かすと 1 フレームで 100 ピクセル以上進み、半分になった小さなかけらを飛びこえていた。12-08）。
            // カーソルの光線が、野菜の形を囲む箱を通ったかで見る（まな板に当たった点で見ると、野菜の奥を通ったことになる）
            int steps = Mathf.Clamp(Mathf.CeilToInt(Vector2.Distance(pointer, lastPointer) / 10f), 1, 40);
            var rays = new List<Ray>();
            for (int i = 1; i <= steps; i++) rays.Add(camera.ScreenPointToRay(Vector2.Lerp(lastPointer, pointer, (float)i / steps)));
            var nowInside = new HashSet<string>();
            string enteredKey = null;
            System.Action cutTarget = null;
            Vector3 targetCenter = point;
            foreach (var (key, bounds, prepare) in KnifeTargets())
            {
                var grown = bounds;
                grown.Expand(new Vector3(0.01f, 0.01f, 0.01f)); // 少しだけ広く（細い野菜でも当てやすく）
                bool crossed = false;
                foreach (var r in rays) if (grown.IntersectRay(r)) { crossed = true; break; }
                if (!crossed) continue;
                bool insideNow = grown.IntersectRay(ray);
                if (insideNow) nowInside.Add(key);
                // 入った（または、このフレームで通りぬけた）物。最初の 1 つの真ん中に刃の線を通す。
                // 刃の線にふれたかけらは、まな板の部品が全部いっしょに切る
                if (!knifeInside.Contains(key) && enteredKey == null)
                {
                    enteredKey = key;
                    cutTarget = prepare;
                    targetCenter = new Vector3(bounds.center.x, point.y, bounds.center.z);
                }
            }
            knifeInside.Clear();
            knifeInside.UnionWith(nowInside);

            float fast = 400f * Mathf.Max(1f, Screen.height / 1080f); // ゆっくりボタンへ動かしても切れないように
            if (enteredKey == null || speed < fast || Time.time - knifeLastCut < 0.25f) return;
            Vector3 cutDirection = swipe.magnitude > 0.002f ? swipe.normalized : knifeDirection; // その瞬間の動きの向きで切る
            cutTarget?.Invoke(); // コンロの野菜なら、まな板の野菜に変える
            if (board != null && board.IsSlicing)
            {
                pendingKnifeCut = (targetCenter, cutDirection, Time.time + 1.5f); // 切っている途中：終わったら切る
                return;
            }
            CutAt(targetCenter, cutDirection);
        }

        (Vector3 center, Vector3 direction, float until)? pendingKnifeCut;

        /// <summary>刃の線が center を通り、向きが direction になるように包丁を置いて、振り下ろす（刃の線にそって切れる）</summary>
        void CutAt(Vector3 center, Vector3 direction)
        {
            knifeDirection = direction;
            SendKnifeAt(center);
            sender.Swing(); // 振り下ろす → 刃の線にそって切れる（包丁がトンと下りる）
            knifeLastCut = Time.time;
        }

        /// <summary>刃の真ん中が point、刃の向きが knifeDirection になるように、包丁の位置（刃先・柄）を送る</summary>
        void SendKnifeAt(Vector3 point)
        {
            Vector3 origin = KitchenLayout.BoardToWorld(0, 0);
            Vector3 alongU = KitchenLayout.BoardToWorld(1, 0) - origin;
            Vector3 alongV = KitchenLayout.BoardToWorld(0, 1) - origin;
            Vector2 Uv(Vector3 p) => new Vector2(Vector3.Dot(p - origin, alongU) / alongU.sqrMagnitude, Vector3.Dot(p - origin, alongV) / alongV.sqrMagnitude);
            Vector2 tip = Uv(point + knifeDirection * 0.06f), grip = Uv(point - knifeDirection * 0.09f);
            sender.KnifePosition(tip.x, tip.y, grip.x, grip.y);
        }

        /// <summary>包丁で切れる物：(見分ける名前, 形を囲む箱, 切る前にすること)</summary>
        IEnumerable<(string key, Bounds bounds, System.Action prepare)> KnifeTargets()
        {
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board != null && !board.IsCut && board.Root != null && board.Root.childCount > 0 && TryBounds(board.Root, out Bounds whole))
                yield return ("board", whole, null);
            if (board != null && board.IsCut)
            {
                foreach (var half in board.Halves)
                {
                    if (half == null || !TryBounds(half, out Bounds b)) continue;
                    yield return ("piece" + half.GetInstanceID(), b, null);
                }
            }
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            for (int i = 0; i < items.Count; i++)
            {
                Vector3 shown = ShownPosition(items[i]);
                if (pan != null && pan.IsOverPan(shown)) continue; // フライパンの中の野菜は切らない
                int index = i;
                SeenItem item = items[i];
                if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
                Vector3 center = stoveItems != null ? stoveItems.ShownCenter(KitchenLayout.StoveAreaToWorld(item.X, item.Y)) : shown;
                yield return ("item" + i + item.Item, new Bounds(center, Vector3.one * 0.06f), () =>
                {
                    // まな板の野菜（切れる野菜）にする。ShownPosition は物理で動いた今の位置
                    int now = items.IndexOf(item);
                    if (now >= 0) MakeBoardVegetable(now, ShownPosition(item));
                });
            }
        }

        /// <summary>今まな板に出している野菜の名前</summary>
        public string BoardVegetable => boardKind >= 0 ? Kinds[boardKind] : null;

        /// <summary>コンロの野菜のテストを始める / やめる（V キー・テストのボタン）</summary>
        public void ToggleTesting() => SetTesting(!testing);

        void SetTesting(bool on)
        {
            testing = on;
            dragging = -1;
            ReleasePan();
            ReleaseGrabbed();
            items.Clear();
            if (!on)
            {
                sender.Items("stove"); // 空の一覧 → 全部消える
                return;
            }
            if (demo != null) demo.StopByUser();
            // はじめは何も出さない（12-07 ユーザー「最初は野菜が何もなくて」）。野菜は「野菜を出す（B）」・N キーで出す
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
            if (knobBusy) return; // つまみを回している
            Vector2 pointer = mouse.position.ReadValue();
            if (knifeMode)
            {
                if (!TestButtonPanel.IsOverPanel(pointer)) MoveMouseKnife(camera, pointer);
                return;
            }

            if (holdingPan)
            {
                HoldPan(camera, pointer, mouse);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) ReleasePan();
                return;
            }

            if (TestButtonPanel.IsOverPanel(pointer)) return; // テストのボタンを押しているときは、野菜をつかまない
            if (grabbedDoor != null)
            {
                DragDoor(camera, pointer);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) grabbedDoor = null;
                return;
            }

            if (draggingProp != null)
            {
                DragProp(camera, pointer);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) ReleaseProp(pointer);
                return;
            }

            if (heldPiece != null || draggingBoard)
            {
                if (heldPiece != null) HoldPiece(camera, pointer);
                if (draggingBoard) DragBoardVegetable(camera, pointer);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) ReleaseGrabbed();
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                // つかむ順：マウスの真下のかけら・ピース → いちばん近い野菜（コンロの野菜・まな板の野菜・かけら・ピース。
                // 横になっていても、どこにあっても、近くをクリックすればつかめる。12-07）→ 電子レンジの扉など → フライパン
                if (TryPickPiece(camera, pointer)) return;
                dragging = Nearest(camera, pointer, out float stoveDistance);
                float boardDistance = BoardVegetableDistance(camera, pointer);
                float pieceDistance = NearestPieceDistance(camera, pointer, out Rigidbody nearPiece);
                float pick = PickRadius;
                if (pieceDistance < pick && pieceDistance < stoveDistance && pieceDistance < boardDistance)
                {
                    dragging = -1;
                    StartHoldingPiece(nearPiece);
                    return;
                }
                if (boardDistance < Mathf.Min(stoveDistance, pick))
                {
                    dragging = -1;
                    draggingBoard = true;
                    return;
                }
                if (dragging >= 0) MoveItemToShown(dragging);
                // 野菜が近くになければ、電子レンジの扉 → 皿・塩・こしょう・電子レンジ → フライパン
                if (dragging < 0 && TryGrabDoor(camera, pointer)) return;
                if (dragging < 0 && TryGrabProp(camera, pointer)) return;
                if (dragging < 0 && PointsAtPan(camera, pointer))
                {
                    StartHoldingPan(camera, pointer);
                    return;
                }
            }
            if (mouse.leftButton.wasReleasedThisFrame)
            {
                if (dragging >= 0 && dragging < items.Count) HandOverIfOnBoard(dragging);
                dragging = -1;
            }
            if (mouse.rightButton.wasPressedThisFrame)
            {
                // 右クリック：いちばん近い野菜を消す（コンロの野菜・まな板の野菜・切ったかけら。12-07 から全部）
                int index = Nearest(camera, pointer, out float stoveDistance);
                float boardDistance = BoardVegetableDistance(camera, pointer);
                float pieceDistance = NearestPieceDistance(camera, pointer, out Rigidbody nearPiece);
                float pick = PickRadius;
                if (pieceDistance < pick && pieceDistance < stoveDistance && pieceDistance < boardDistance) RemovePiece(nearPiece);
                else if (boardDistance < pick && boardDistance < stoveDistance) board.RemoveWhole();
                else if (index >= 0) items.RemoveAt(index);
                dragging = -1;
            }

            if (dragging >= 0 && dragging < items.Count && TryPointOnKitchen(camera, pointer, out Vector2 uv))
            {
                // 塩・こしょうの入れ物の中・ほかの野菜（まな板の野菜も）には入らない（すり抜けない。12-07）
                Vector3 world = KitchenLayout.StoveAreaToWorld(uv.x, uv.y);
                var obstacles = ShakerFeet(null);
                AddBoardWholeFoot(obstacles);
                for (int i = 0; i < items.Count; i++)
                {
                    if (i == dragging) continue;
                    Vector3 other = ShownPosition(items[i]);
                    obstacles.Add(Foot.Circle(new Vector2(other.x, other.z), 0.03f));
                }
                Vector2 flat = PushOut(Foot.Circle(new Vector2(world.x, world.z), 0.03f), obstacles).Center;
                var item = items[dragging];
                item.X = (flat.x * 1000 - KitchenLayout.StoveX) / KitchenLayout.StoveWidth;
                item.Y = flat.y * 1000 / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
                items[dragging] = item;
            }
        }

        // ---------------- 皿・塩・こしょう・電子レンジを動かす（2026-12-07） ----------------
        // 中間発表（12-08）用：本物のおもちゃとの同期ができるまで、マウスで台の上を動かす。
        // 台の上をすべらせて動かす（高さはそのまま）。皿は、のっている料理もいっしょに動く。塩・こしょうは、振ったあと動かした先にもどる。
        // 電子レンジは、動かさずにクリックだけすると、扉が開く・閉まる（M キーと同じ door を送る）

        Transform draggingProp;
        bool propLocked;     // 動かせない（描画がまとめられている）。クリックだけ受けつける
        string notice;       // 画面に少しのあいだ出すお知らせ
        float noticeUntil;
        Vector3 propGrabOffset;
        Vector2 propPressPointer;
        bool propMoved;

        /// <summary>マウスの下の、皿・塩・こしょう・電子レンジ（形を囲む箱で見る）をつかむ</summary>
        bool TryGrabProp(Camera camera, Vector2 pointer)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            Transform best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (var prop in Props())
            {
                if (prop == null) continue;
                var shaker = prop.GetComponent<ShakerView>();
                if (shaker != null && !shaker.IsHome) continue; // 振っている途中
                if (!TryBounds(prop, out Bounds bounds) || !bounds.IntersectRay(ray, out float distance)) continue;
                if (distance < bestDistance)
                {
                    best = prop;
                    bestDistance = distance;
                }
            }
            if (best == null) return false;
            if (IsStaticBatched(best))
            {
                // 「描画をまとめる」印のついたシーンのまま再生している：動かすと、見た目が一部だけ元の場所に残るので動かさない
                notice = "電子レンジ・皿を動かすには、再生を止めて、シーン（SampleScene）を開き直してください（保存はしない）。扉はつかんで開けられます";
                noticeUntil = Time.time + 5f;
                propPressPointer = pointer;
                propMoved = false;
                propLocked = true;
                return true;
            }
            if (!TryPointOnPlane(camera, pointer, best.position.y, out Vector3 point)) return false;
            if (demo != null) demo.StopByUser();
            propLocked = false;
            draggingProp = best;
            propGrabOffset = new Vector3(best.position.x - point.x, 0, best.position.z - point.z);
            // つかんだ物の、上から見た形（電子レンジは長方形、ほかは円）。扉を開けていても、本体の大きさで
            TryBounds(best, out Bounds grabbed, skipDoor: true);
            propFootOffset = new Vector2(grabbed.center.x - best.position.x, grabbed.center.z - best.position.z);
            propFootHalf = new Vector2(grabbed.extents.x, grabbed.extents.z);
            propFootIsRect = best.name == "Microwave";
            propPressPointer = pointer;
            propMoved = false;
            return true;
        }

        /// <summary>つかんだ物を、マウスの所へ（台の上をすべらせる）</summary>
        void DragProp(Camera camera, Vector2 pointer)
        {
            if (propLocked) return;
            if (Vector2.Distance(pointer, propPressPointer) > 6f) propMoved = true;
            if (!propMoved || !TryPointOnPlane(camera, pointer, draggingProp.position.y, out Vector3 point)) return;
            Vector3 next = point + propGrabOffset;
            // ほかの物（コンロ・まな板・フライパン・ほかの皿や入れ物・野菜）に重ならない所まで押しもどす（すり抜けない。12-07）
            Vector2 center = new Vector2(next.x, next.z) + propFootOffset;
            Foot moving = propFootIsRect ? Foot.Rect(center, propFootHalf) : Foot.Circle(center, Mathf.Max(propFootHalf.x, propFootHalf.y));
            moving = PushOut(moving, PropObstacles(draggingProp));
            next.x = moving.Center.x - propFootOffset.x;
            next.z = moving.Center.y - propFootOffset.y;
            // 台からはみ出さない
            Vector2 half = propFootIsRect ? propFootHalf : Vector2.one * Mathf.Max(propFootHalf.x, propFootHalf.y);
            next.x = Mathf.Clamp(next.x, half.x - propFootOffset.x, KitchenLayout.Width / 1000f - half.x - propFootOffset.x);
            next.z = Mathf.Clamp(next.z, half.y - propFootOffset.y, KitchenLayout.Depth / 1000f - half.y - propFootOffset.y);
            Vector3 delta = next - draggingProp.position;
            if (delta.sqrMagnitude < 1e-10f) return;

            var shaker = draggingProp.GetComponent<ShakerView>();
            if (shaker != null)
            {
                shaker.MoveHome(delta);
                return;
            }
            draggingProp.position = next;
            if (draggingProp.name == "Plate")
            {
                MovePlatePieces(delta);
                KitchenLayout.PlateMovedMm = new Vector2(next.x - plateStart.x, next.z - plateStart.z) * 1000;
            }
            if (draggingProp.name == "Microwave")
                KitchenLayout.MicrowaveMovedMm = new Vector2(next.x - microwaveStart.x, next.z - microwaveStart.z) * 1000;
        }

        Vector2 propFootOffset; // つかんだ物の、上から見た形の真ん中（物の原点から。m）
        Vector2 propFootHalf;   // 上から見た形の、半分の大きさ（m）
        bool propFootIsRect;

        // ---------------- すり抜けない（上から見た形で、重ならないように押しもどす。2026-12-07） ----------------
        // マウスで動かす物は、位置を直接書きかえるので、物理ではぶつからない。だから、上から見た形（円・長方形）どうしが
        // 重ならないように、重なった分だけ押しもどす。何回かくり返して、いくつもの物にはさまれても、重ならない所を見つける

        /// <summary>上から見た形（円か、向きがそろった長方形）。単位は m</summary>
        struct Foot
        {
            public Vector2 Center;
            public bool IsCircle;
            public float Radius;
            public Vector2 Half;

            public static Foot Circle(Vector2 center, float radius) => new Foot { Center = center, IsCircle = true, Radius = radius };
            public static Foot Rect(Vector2 center, Vector2 half) => new Foot { Center = center, IsCircle = false, Half = half };
            public static Foot FromBounds(Bounds b, bool rect) => rect
                ? Rect(new Vector2(b.center.x, b.center.z), new Vector2(b.extents.x, b.extents.z))
                : Circle(new Vector2(b.center.x, b.center.z), Mathf.Max(b.extents.x, b.extents.z));
        }

        /// <summary>moving を、obstacles のどれとも重ならない所まで押しもどす</summary>
        static Foot PushOut(Foot moving, List<Foot> obstacles)
        {
            for (int pass = 0; pass < 6; pass++)
            {
                bool pushed = false;
                foreach (var obstacle in obstacles)
                {
                    Vector2 push = Separation(moving, obstacle);
                    if (push.sqrMagnitude < 1e-12f) continue;
                    moving.Center += push;
                    pushed = true;
                }
                if (!pushed) break;
            }
            return moving;
        }

        /// <summary>a を、b と重ならないようにするために動かす分（重なっていなければ 0）</summary>
        static Vector2 Separation(Foot a, Foot b)
        {
            const float gap = 0.001f;
            if (a.IsCircle && b.IsCircle)
            {
                Vector2 d = a.Center - b.Center;
                float need = a.Radius + b.Radius + gap;
                if (d.magnitude >= need) return Vector2.zero;
                Vector2 direction = d.magnitude > 1e-5f ? d.normalized : Vector2.right;
                return direction * (need - d.magnitude);
            }
            if (a.IsCircle) return CircleOutOfRect(a.Center, a.Radius + gap, b.Center, b.Half);
            if (b.IsCircle) return -CircleOutOfRect(b.Center, b.Radius + gap, a.Center, a.Half);
            // 長方形どうし：重なりの少ない向きへ
            Vector2 delta = a.Center - b.Center;
            float overlapX = a.Half.x + b.Half.x + gap - Mathf.Abs(delta.x);
            float overlapY = a.Half.y + b.Half.y + gap - Mathf.Abs(delta.y);
            if (overlapX <= 0 || overlapY <= 0) return Vector2.zero;
            return overlapX < overlapY
                ? new Vector2(delta.x >= 0 ? overlapX : -overlapX, 0)
                : new Vector2(0, delta.y >= 0 ? overlapY : -overlapY);
        }

        /// <summary>円（中心 c・半径 r）を、長方形（中心 rc・半分の大きさ half）から出すために、円を動かす分</summary>
        static Vector2 CircleOutOfRect(Vector2 c, float r, Vector2 rc, Vector2 half)
        {
            Vector2 local = c - rc;
            Vector2 nearest = new Vector2(Mathf.Clamp(local.x, -half.x, half.x), Mathf.Clamp(local.y, -half.y, half.y));
            Vector2 d = local - nearest;
            if (d.sqrMagnitude > 1e-10f)
            {
                float distance = d.magnitude;
                return distance >= r ? Vector2.zero : d / distance * (r - distance);
            }
            // 円の真ん中が長方形の中：いちばん近いふちから外へ
            float right = half.x - local.x, left = half.x + local.x, top = half.y - local.y, bottom = half.y + local.y;
            float min = Mathf.Min(Mathf.Min(right, left), Mathf.Min(top, bottom));
            if (min == right) return new Vector2(right + r, 0);
            if (min == left) return new Vector2(-(left + r), 0);
            if (min == top) return new Vector2(0, top + r);
            return new Vector2(0, -(bottom + r));
        }

        /// <summary>まな板の丸ごとの野菜（切る前）の、上から見た形を足す</summary>
        void AddBoardWholeFoot(List<Foot> feet)
        {
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null || board.IsCut || board.Root == null || board.Root.childCount == 0) return;
            if (TryBounds(board.Root, out Bounds b)) feet.Add(Foot.FromBounds(b, rect: false));
        }

        /// <summary>塩・こしょうの入れ物の、上から見た形（except はのぞく）</summary>
        static List<Foot> ShakerFeet(Transform except)
        {
            var feet = new List<Foot>();
            foreach (var shaker in FindObjectsByType<ShakerView>(FindObjectsSortMode.None))
            {
                if (shaker.transform == except || !shaker.IsHome) continue;
                if (TryBounds(shaker.transform, out Bounds b)) feet.Add(Foot.FromBounds(b, rect: false));
            }
            return feet;
        }

        /// <summary>皿・塩・こしょう・電子レンジを動かすときに、ぶつかる物</summary>
        List<Foot> PropObstacles(Transform moving)
        {
            var feet = ShakerFeet(moving);
            // コンロ・まな板（動かない）
            feet.Add(Foot.Rect(new Vector2(KitchenLayout.StoveX + KitchenLayout.StoveWidth / 2, KitchenLayout.StoveY + KitchenLayout.StoveDepth / 2) / 1000f,
                new Vector2(KitchenLayout.StoveWidth, KitchenLayout.StoveDepth) / 2000f));
            feet.Add(Foot.Rect(new Vector2(KitchenLayout.BoardX + KitchenLayout.BoardWidth / 2, KitchenLayout.BoardY + KitchenLayout.BoardDepth / 2) / 1000f,
                new Vector2(KitchenLayout.BoardWidth, KitchenLayout.BoardDepth) / 2000f));
            // ほかの皿・電子レンジ
            foreach (string name in new[] { "Plate", "Microwave" })
            {
                var other = GameObject.Find(name);
                if (other == null || other.transform == moving) continue;
                if (TryBounds(other.transform, out Bounds b, skipDoor: true)) feet.Add(Foot.FromBounds(b, rect: name == "Microwave"));
            }
            // フライパン
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            if (pan != null) feet.Add(Foot.Circle(new Vector2(pan.transform.position.x, pan.transform.position.z), KitchenLayout.PanRadius / 1000f));
            // コンロの野菜・まな板の野菜
            if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
            if (stoveItems != null)
            {
                foreach (Transform shape in stoveItems.transform)
                    if (shape.gameObject.activeSelf && TryBounds(shape, out Bounds b)) feet.Add(Foot.FromBounds(b, rect: false));
            }
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board != null && !board.IsCut && board.Root != null && board.Root.childCount > 0 && TryBounds(board.Root, out Bounds whole))
                feet.Add(Foot.FromBounds(whole, rect: false));
            return feet;
        }

        /// <summary>皿にのっている料理（ピース）を、皿といっしょに動かす</summary>
        void MovePlatePieces(Vector3 delta)
        {
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            if (pan == null) return;
            foreach (var piece in pan.OnPlate)
            {
                if (piece == null || Flight.IsFlying(piece.gameObject)) continue;
                if (piece.TryGetComponent(out Rigidbody body))
                {
                    body.position += delta;
                    if (!body.isKinematic) body.linearVelocity = Vector3.zero;
                }
                piece.transform.position += delta;
            }
        }

        /// <summary>放す</summary>
        void ReleaseProp(Vector2 pointer)
        {
            draggingProp = null;
        }

        // ---------------- 電子レンジの扉を、つかんで開ける（2026-12-07） ----------------
        // 扉をつかんで、マウスを動かすと、手で引いたように、蝶番（左のはし）のまわりに、マウスのある向きまで扉が回る。
        // 途中で放せば、その角度のまま（ユーザー「パカッと開くんじゃなくて、ちゃんと持って開けられるように」）。
        // カメラの扉の角度と同じ door（角度つき）を送る

        MicrowaveDoorView grabbedDoor;
        float doorGrabAngle;   // つかんだときの扉の角度（度）
        float doorGrabMouse;   // つかんだときの、マウスの向き（扉の角度で表したもの。度）
        float lastSentDoor = -999;

        /// <summary>マウスの下の、電子レンジの扉（形を囲む箱で見る）をつかむ</summary>
        bool TryGrabDoor(Camera camera, Vector2 pointer)
        {
            var door = FindAnyObjectByType<MicrowaveDoorView>();
            if (door == null || !TryBounds(door.transform, out Bounds bounds)) return false;
            if (!bounds.IntersectRay(camera.ScreenPointToRay(pointer))) return false;
            if (!TryDoorMouseAngle(camera, pointer, door, out float mouseAngle)) return false;
            if (demo != null) demo.StopByUser();
            grabbedDoor = door;
            doorGrabAngle = door.Angle;
            doorGrabMouse = mouseAngle;
            return true;
        }

        /// <summary>つかんだ扉を、マウスの向きに合わせて回す</summary>
        void DragDoor(Camera camera, Vector2 pointer)
        {
            if (!TryDoorMouseAngle(camera, pointer, grabbedDoor, out float mouseAngle)) return;
            float degrees = Mathf.Clamp(doorGrabAngle + Mathf.DeltaAngle(doorGrabMouse, mouseAngle), 0, 110);
            if (Mathf.Abs(degrees - lastSentDoor) < 0.5f) return;
            lastSentDoor = degrees;
            sender.DoorAngle(degrees);
        }

        /// <summary>
        /// マウスの指す所（蝶番の高さの水平な面の上）が、蝶番から見てどの向きか。扉の角度（度。閉まった向きが 0、手前に開くと +）で返す
        /// </summary>
        static bool TryDoorMouseAngle(Camera camera, Vector2 pointer, MicrowaveDoorView door, out float angle)
        {
            angle = 0;
            Transform hinge = door.transform;
            if (!TryPointOnPlane(camera, pointer, hinge.position.y, out Vector3 point)) return false;
            Vector3 toMouse = point - hinge.position;
            if (new Vector2(toMouse.x, toMouse.z).magnitude < 0.01f) return false; // 蝶番のすぐ近くは、向きがとびやすい
            Quaternion closed = hinge.parent != null ? hinge.parent.rotation : Quaternion.identity;
            Vector3 closedDirection = closed * Vector3.right; // 閉まっているとき、蝶番から扉の先への向き
            // 上から見て右回り（Unity の Y の回転の +）が、扉が手前に開く向き
            angle = Vector3.SignedAngle(closedDirection, new Vector3(toMouse.x, 0, toMouse.z), Vector3.up);
            return true;
        }

        /// <summary>
        /// 描画がまとめられている（static batching）か。まとめられた形は、動かしても見た目が元の場所に残る。
        /// シーンの皿・電子レンジの「描画をまとめる」印は 12-07 に外したが、Unity で古いシーンを開いたままだと残っている
        /// </summary>
        static bool IsStaticBatched(Transform root)
        {
            foreach (var r in root.GetComponentsInChildren<MeshRenderer>())
                if (r.isPartOfStaticBatch) return true;
            return false;
        }

        /// <summary>動かせる物：皿・塩・こしょう・電子レンジ</summary>
        static IEnumerable<Transform> Props()
        {
            var plate = GameObject.Find("Plate");
            if (plate != null) yield return plate.transform;
            var microwave = GameObject.Find("Microwave");
            if (microwave != null) yield return microwave.transform;
            foreach (var shaker in FindObjectsByType<ShakerView>(FindObjectsSortMode.None)) yield return shaker.transform;
        }

        /// <summary>物の形を囲む箱（世界の座標）。形がなければ false。skipDoor なら、電子レンジの扉をのぞく（開けると箱が大きくなるので）</summary>
        static bool TryBounds(Transform root, out Bounds bounds, bool skipDoor = false)
        {
            bounds = default;
            bool found = false;
            foreach (var r in root.GetComponentsInChildren<Renderer>())
            {
                if (r is ParticleSystemRenderer) continue; // 塩・こしょうの粒
                if (skipDoor && r.GetComponentInParent<MicrowaveDoorView>() != null) continue;
                if (!found)
                {
                    bounds = r.bounds;
                    found = true;
                }
                else bounds.Encapsulate(r.bounds);
            }
            return found;
        }

        // ---------------- コンロのつまみを回す（2026-12-07） ----------------
        // 本物のつまみのように、つかんで、つまみのまわりを回すようにマウスを動かすと回る（前から見て右回りで強くなる）。
        // 30 度で火がつき（カチカチ・ボッ）、120 度で強火、180 度でいっぱい。カメラの angle と同じ fire（角度つき）を送るので、
        // 炎はつまみの角度に合わせて、なめらかに強くなる。つまみの上でホイールを回しても、少しずつ回せる

        GasBurnerView burner;
        bool turningKnob;
        bool knobBusy;
        float knobDegrees;
        float lastPointerAngle;
        float lastSentKnob = -999;

        /// <summary>つまみのマウスの操作。マウスを使った（ほかの操作はしない）なら true</summary>
        bool HandleKnobMouse()
        {
            var mouse = Mouse.current;
            var camera = Camera.main;
            if (mouse == null || camera == null) return false;
            if (burner == null) burner = FindAnyObjectByType<GasBurnerView>();
            if (burner == null || burner.Knob == null) return false;

            Vector3 center3 = KnobCenter(burner.Knob);
            Vector3 screen = camera.WorldToScreenPoint(center3);
            if (screen.z <= 0) return false;
            Vector2 center = screen;
            float radius = Vector2.Distance(center, camera.WorldToScreenPoint(center3 + camera.transform.right * 0.022f));
            Vector2 pointer = mouse.position.ReadValue();
            Vector2 offset = pointer - center;
            bool over = offset.magnitude < Mathf.Max(radius * 1.4f, 16f);

            if (turningKnob)
            {
                if (!mouse.leftButton.isPressed)
                {
                    turningKnob = false;
                    return true;
                }
                // つまみの真ん中のすぐ近くでは、角度がとびやすいので回さない
                if (offset.magnitude > radius * 0.25f)
                {
                    float angle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                    float delta = Mathf.DeltaAngle(lastPointerAngle, angle); // 画面で左回りが +
                    lastPointerAngle = angle;
                    knobDegrees = Mathf.Clamp(knobDegrees - delta, 0, GasBurnerShape.KnobMaxDegrees); // 右回りで強く
                }
                SendKnob();
                return true;
            }

            if (!over || TestButtonPanel.IsOverPanel(pointer) || holdingPan || heldPiece != null || draggingBoard || dragging >= 0
                || draggingProp != null || grabbedDoor != null) return false;
            if (mouse.leftButton.wasPressedThisFrame)
            {
                turningKnob = true;
                knobDegrees = burner.KnobAngle;
                lastPointerAngle = Mathf.Atan2(offset.y, offset.x) * Mathf.Rad2Deg;
                if (demo != null) demo.StopByUser();
                return true;
            }
            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f)
            {
                knobDegrees = Mathf.Clamp(burner.KnobAngle + Mathf.Sign(scroll) * 6f, 0, GasBurnerShape.KnobMaxDegrees);
                if (demo != null) demo.StopByUser();
                SendKnob();
                return true;
            }
            return false;
        }

        /// <summary>つまみの角度を送る（少し動いたときだけ）</summary>
        void SendKnob()
        {
            if (Mathf.Abs(knobDegrees - lastSentKnob) < 0.5f) return;
            lastSentKnob = knobDegrees;
            sender.FireAngle(knobDegrees);
        }

        /// <summary>つまみの形の真ん中（画面でつかむ所）</summary>
        static Vector3 KnobCenter(Transform knob)
        {
            var renderers = knob.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return knob.position;
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds.center;
        }

        // ---------------- フライパンを持つ（2026-12-07） ----------------

        /// <summary>マウスが、フライパン（器・柄）を指しているか。形を囲む箱で見る</summary>
        bool PointsAtPan(Camera camera, Vector2 pointer)
        {
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            if (pan == null) return false;
            Ray ray = camera.ScreenPointToRay(pointer);
            foreach (var meshRenderer in pan.GetComponentsInChildren<MeshRenderer>())
            {
                if (meshRenderer.bounds.IntersectRay(ray)) return true;
            }
            return false;
        }

        void StartHoldingPan(Camera camera, Vector2 pointer)
        {
            if (demo != null) demo.StopByUser();
            holdingPan = true;
            panTilt = 0;
            Vector3 start = pan.transform.position;
            panGrabOffset = TryPointOnPlane(camera, pointer, pan.RestPosition.y + panLiftHeight, out Vector3 point)
                ? new Vector3(start.x - point.x, 0, start.z - point.z)
                : Vector3.zero;
        }

        /// <summary>持っているフライパンを、マウスの位置（持ち上げた高さの面の上）へ。ホイールで傾ける</summary>
        void HoldPan(Camera camera, Vector2 pointer, Mouse mouse)
        {
            float height = pan.RestPosition.y + panLiftHeight;
            if (!TryPointOnPlane(camera, pointer, height, out Vector3 point)) return;
            Vector3 position = point + panGrabOffset;
            // 台のはしから少しはみ出すところまで動かせる（はみ出して放すと、物理で落ちる）。奥は背板まで
            float half = KitchenLayout.PanRadius / 1000f;
            position.x = Mathf.Clamp(position.x, -0.03f, KitchenLayout.Width / 1000f + 0.03f);
            position.z = Mathf.Clamp(position.z, -0.03f, KitchenLayout.Depth / 1000f - half);

            float scroll = mouse.scroll.ReadValue().y;
            if (Mathf.Abs(scroll) > 0.01f) panTilt = Mathf.Clamp(panTilt + Mathf.Sign(scroll) * panTiltPerNotch, -panMaxTilt, panMaxTilt);
            // 画面の横の向きを軸に傾ける（ホイールを奥へ回すと、奥へ傾く）
            Vector3 axis = Vector3.ProjectOnPlane(camera.transform.right, Vector3.up).normalized;
            Quaternion rotation = Quaternion.AngleAxis(panTilt, axis) * pan.RestRotation;
            pan.Hold(position, rotation);
        }

        void ReleasePan()
        {
            if (!holdingPan) return;
            holdingPan = false;
            if (pan != null) pan.Release();
        }

        /// <summary>マウスの指す所と、高さ height（m）の水平な面が交わる所</summary>
        static bool TryPointOnPlane(Camera camera, Vector2 pointer, float height, out Vector3 point)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            var plane = new Plane(Vector3.up, new Vector3(0, height, 0));
            if (plane.Raycast(ray, out float distance))
            {
                point = ray.GetPoint(distance);
                return true;
            }
            point = default;
            return false;
        }

        StoveItemsView stoveItems;

        /// <summary>届いた位置の物が、今、画面のどこにあるか（フライパンの中で物理で動いた物は、ずれている）</summary>
        Vector3 ShownPosition(SeenItem item)
        {
            Vector3 raw = KitchenLayout.StoveAreaToWorld(item.X, item.Y);
            if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
            return stoveItems != null ? stoveItems.ShownPosition(raw) : raw;
        }

        /// <summary>つかんだ野菜の位置を、今の画面の位置に合わせる（フライパンの中で転がった物を、つかんだ所から動かせるように）</summary>
        void MoveItemToShown(int index)
        {
            Vector3 shown = ShownPosition(items[index]);
            var item = items[index];
            item.X = (shown.x * 1000 - KitchenLayout.StoveX) / KitchenLayout.StoveWidth;
            item.Y = shown.z * 1000 / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
            items[index] = item;
        }

        int Nearest(Camera camera, Vector2 pointer) => Nearest(camera, pointer, out _);

        /// <summary>マウスにいちばん近い野菜（画面の上で pickPixels より遠ければ -1）。distance は画面の上の距離（ピクセル）</summary>
        int Nearest(Camera camera, Vector2 pointer, out float distanceOut)
        {
            int best = -1;
            float bestDistance = PickRadius;
            distanceOut = float.PositiveInfinity;
            for (int i = 0; i < items.Count; i++)
            {
                // 野菜の真ん中あたり（のる面から 4 cm 上）を、画面の位置にする
                // 見た目の真ん中（横になっていても、ずれない。12-07）
                Vector3 raw = KitchenLayout.StoveAreaToWorld(items[i].X, items[i].Y);
                if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
                Vector3 world = stoveItems != null ? stoveItems.ShownCenter(raw) : raw + Vector3.up * 0.04f;
                Vector3 screen = camera.WorldToScreenPoint(world);
                if (screen.z <= 0) continue;
                float distance = Vector2.Distance(pointer, screen);
                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                    distanceOut = distance;
                }
            }
            return best;
        }

        // ---------------- まな板の野菜・切ったかけら・ピースをつかむ（2026-12-07） ----------------

        BoardVegetableView board;
        bool draggingBoard;
        Rigidbody heldPiece;

        /// <summary>
        /// コンロの野菜をまな板の上で放したら、まな板の野菜にする（包丁・C キーで切れるようにする。2026-12-07）。
        /// コンロの野菜には切る仕組みがなく、切れるのはまな板の野菜（BoardVegetableView）だけなので。
        ///   - まな板に丸ごとの野菜があれば、それはコンロの野菜にもどして、まな板の左どなりによける（消さない）
        ///   - 切ったかけらがあれば、消さずに、つまめるかけらとして残す
        /// </summary>
        void HandOverIfOnBoard(int index)
        {
            Vector3 world = KitchenLayout.StoveAreaToWorld(items[index].X, items[index].Y);
            float x = world.x * 1000, y = world.z * 1000;
            bool onBoard = x >= KitchenLayout.BoardX && x <= KitchenLayout.BoardX + KitchenLayout.BoardWidth
                        && y >= KitchenLayout.BoardY && y <= KitchenLayout.BoardY + KitchenLayout.BoardDepth;
            if (!onBoard) return;
            MakeBoardVegetable(index, world);
        }

        /// <summary>
        /// コンロの野菜（items の index 番目）を、world の所で、まな板の野菜（切れる野菜）にする。
        /// 前の丸ごとの野菜は、その場に残す（動かせる野菜にもどす）。切ったかけらは残す。焼け具合は引きつぐ
        /// </summary>
        void MakeBoardVegetable(int index, Vector3 world)
        {
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null) return;
            float x = world.x * 1000, y = world.z * 1000;

            string kind = items[index].Item;
            // 焼いた野菜なら、その焼け具合をまな板の野菜に引きつぐ（12-07。前は生にもどった）
            if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
            float doneness = stoveItems != null ? stoveItems.DonenessAt(world) : 0;
            if (board.Item != null && !board.IsCut && board.Root != null && board.Root.childCount > 0)
            {
                // 前の丸ごとの野菜は、はじき出さずに、その場に残す（ふつうの動かせる野菜にもどす。焼け具合もそのまま）。
                // 12-07 ユーザー「まな板の上に 1 個しか野菜を置けない」：前は、まな板の左どなりへよけていた
                Vector3 here = board.Root.position;
                var aside = new SeenItem
                {
                    Item = board.Item,
                    X = (here.x * 1000 - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                    Y = here.z * 1000 / (KitchenLayout.StoveY + KitchenLayout.StoveDepth),
                };
                items.Add(aside);
                if (board.WholeDoneness > 0) pendingDoneness.Add((KitchenLayout.StoveAreaToWorld(aside.X, aside.Y), board.WholeDoneness, Time.time + 1f));
            }
            else if (board.IsCut) board.ReleasePieces();

            items.RemoveAt(index);
            float u = (x - KitchenLayout.BoardX) / KitchenLayout.BoardWidth;
            float depthRatio = (y - KitchenLayout.BoardY) / KitchenLayout.BoardDepth;
            sender.VegetablePosition(kind, u, KitchenLayout.BoardYFromFront ? depthRatio : 1 - depthRatio, 0);
            board.SetWholeDoneness(doneness);
            sender.Items("stove", items.ToArray()); // すぐ消す（次に送るまで待つと、同じ野菜が 2 つ見える）
            lastSent = Time.time;
        }

        // まな板からよけた焼いた野菜に、出てきたら焼け具合を入れる（位置・焼け具合・あきらめる時刻）
        readonly List<(Vector3 raw, float doneness, float until)> pendingDoneness = new List<(Vector3, float, float)>();

        void ApplyPendingDoneness()
        {
            if (pendingDoneness.Count == 0) return;
            if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
            for (int i = pendingDoneness.Count - 1; i >= 0; i--)
            {
                var (raw, doneness, until) = pendingDoneness[i];
                if ((stoveItems != null && stoveItems.SetDonenessAt(raw, doneness)) || Time.time > until) pendingDoneness.RemoveAt(i);
            }
        }

        /// <summary>つかめる距離（画面のピクセル）。pickPixels は高さ 1080 の画面のとき。大きい画面ではそれに合わせて広げる</summary>
        float PickRadius => pickPixels * Mathf.Max(1f, Screen.height / 1080f);

        /// <summary>
        /// いちばん近い、重さのある野菜のかけら・ピース（まな板で切ったかけら・フライパンや皿・こぼれた物）と、画面の上の距離。
        /// 横になって見た目が小さくても、近くをクリックすればつかめるように（12-07。前は、ぴったり当たったときだけ）
        /// </summary>
        float NearestPieceDistance(Camera camera, Vector2 pointer, out Rigidbody nearest)
        {
            nearest = null;
            float best = float.PositiveInfinity;
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            foreach (var piece in FindObjectsByType<CookablePiece>(FindObjectsSortMode.None))
            {
                if (!piece.isActiveAndEnabled) continue;
                if (piece.GetComponentInParent<StoveItemsView>() != null) continue; // コンロの野菜は Nearest で
                if (board != null && piece.transform == board.Root) continue;      // まな板の丸ごとは BoardVegetableDistance で
                if (!piece.TryGetComponent(out Rigidbody body)) continue;
                if (!TryBounds(piece.transform, out Bounds bounds)) continue;
                Vector3 screen = camera.WorldToScreenPoint(bounds.center);
                if (screen.z <= 0) continue;
                float distance = Vector2.Distance(pointer, screen);
                if (distance < best)
                {
                    best = distance;
                    nearest = body;
                }
            }
            return best;
        }

        Vector2 boardDragMm = new Vector2(-1, -1); // まな板の野菜を最後に動かした所（mm）

        /// <summary>
        /// まな板の野菜を、まな板の外（フライパン・台の上など）で放したら、ふつうの動かせる野菜に変える（2026-12-07）。
        /// ユーザー「再生したときにまな板に出てくる野菜は、フライパンに置けない」：まな板の野菜は位置だけ動く作りで、
        /// フライパンの中の物（焼ける・転がる）にならなかった。焼け具合はそのまま
        /// </summary>
        void TurnBoardVegetableIntoItemIfOffBoard()
        {
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null || board.Item == null || board.IsCut || board.Root == null || board.Root.childCount == 0) return;
            if (boardDragMm.x < 0) return;
            float x = boardDragMm.x, y = boardDragMm.y;
            boardDragMm = new Vector2(-1, -1);
            bool onBoard = x >= KitchenLayout.BoardX && x <= KitchenLayout.BoardX + KitchenLayout.BoardWidth
                        && y >= KitchenLayout.BoardY && y <= KitchenLayout.BoardY + KitchenLayout.BoardDepth;
            if (onBoard) return;
            var item = new SeenItem
            {
                Item = board.Item,
                X = (x - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                Y = y / (KitchenLayout.StoveY + KitchenLayout.StoveDepth),
            };
            items.Add(item);
            if (board.WholeDoneness > 0) pendingDoneness.Add((KitchenLayout.StoveAreaToWorld(item.X, item.Y), board.WholeDoneness, Time.time + 1f));
            board.RemoveWhole();
            sender.Items("stove", items.ToArray()); // すぐ出す（消えて見えないように）
            lastSent = Time.time;
        }

        /// <summary>まな板の丸ごとの野菜と、マウスの画面の上の距離（ピクセル）。ない・切ったあとは無限</summary>
        float BoardVegetableDistance(Camera camera, Vector2 pointer)
        {
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null || board.IsCut || board.Root == null || board.Root.childCount == 0) return float.PositiveInfinity;
            Vector3 screen = camera.WorldToScreenPoint(board.Root.position + Vector3.up * 0.03f);
            return screen.z > 0 ? Vector2.Distance(pointer, screen) : float.PositiveInfinity;
        }

        /// <summary>まな板の丸ごとの野菜を、マウスの所へ（カメラと同じ position を送る。台の上のどこへでも）</summary>
        void DragBoardVegetable(Camera camera, Vector2 pointer)
        {
            if (board == null || board.Item == null || !TryHitKitchen(camera.ScreenPointToRay(pointer), out RaycastHit hit)) return;
            // 塩・こしょう・ほかの野菜（コンロの野菜）に重ならない
            var boardObstacles = ShakerFeet(null);
            foreach (var other in items)
            {
                Vector3 o = ShownPosition(other);
                boardObstacles.Add(Foot.Circle(new Vector2(o.x, o.z), 0.03f));
            }
            Vector2 flat = PushOut(Foot.Circle(new Vector2(hit.point.x, hit.point.z), 0.035f), boardObstacles).Center;
            float x = Mathf.Clamp(flat.x * 1000, 0, KitchenLayout.Width);
            float y = Mathf.Clamp(flat.y * 1000, 0, KitchenLayout.Depth);
            boardDragMm = new Vector2(x, y);
            float u = (x - KitchenLayout.BoardX) / KitchenLayout.BoardWidth;
            float depthRatio = (y - KitchenLayout.BoardY) / KitchenLayout.BoardDepth;
            float v = KitchenLayout.BoardYFromFront ? depthRatio : 1 - depthRatio;
            if (demo != null) demo.StopByUser();
            sender.VegetablePosition(board.Item, u, v, 0);
        }

        /// <summary>マウスの下の、切ったかけら・フライパンや皿のピース（重さのある物）をつまみ上げる</summary>
        bool TryPickPiece(Camera camera, Vector2 pointer)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            Rigidbody best = null;
            float bestDistance = float.PositiveInfinity;
            foreach (var hit in Physics.RaycastAll(ray, 5f))
            {
                Rigidbody body = hit.collider.attachedRigidbody;
                if (body == null || hit.distance >= bestDistance) continue;
                if (body.GetComponentInParent<PanView>() != null) continue;        // フライパン
                if (body.GetComponentInParent<StoveItemsView>() != null) continue; // コンロの野菜（届いた位置で動かす）
                if (board != null && body.transform == board.Root) continue;      // まな板の丸ごとの野菜（position で動かす）
                if (body.GetComponentInParent<ShakerView>() != null) continue;
                best = body;
                bestDistance = hit.distance;
            }
            if (best == null) return false;
            StartHoldingPiece(best);
            return true;
        }

        /// <summary>重さのある物（かけら・ピース）をつまみ上げる</summary>
        void StartHoldingPiece(Rigidbody best)
        {
            if (demo != null) demo.StopByUser();
            Flight.Stop(best.gameObject);
            if (!best.isKinematic)
            {
                best.linearVelocity = Vector3.zero;
                best.angularVelocity = Vector3.zero;
            }
            best.isKinematic = true;
            if (pan == null) pan = FindAnyObjectByType<PanView>();
            var cookable = best.GetComponent<CookablePiece>();
            if (pan != null && cookable != null) pan.Forget(cookable);
            heldPiece = best;
        }

        /// <summary>つまんだピースを、マウスの指す所の少し上へ</summary>
        void HoldPiece(Camera camera, Vector2 pointer)
        {
            if (!TryHitKitchen(camera.ScreenPointToRay(pointer), out RaycastHit hit)) return;
            Vector2 flat = PushOut(Foot.Circle(new Vector2(hit.point.x, hit.point.z), 0.02f), ShakerFeet(null)).Center; // 塩・こしょうに入らない
            Vector3 target = new Vector3(flat.x, hit.point.y + 0.05f, flat.y);
            heldPiece.MovePosition(Vector3.Lerp(heldPiece.position, target, 1 - Mathf.Exp(-Time.deltaTime / 0.03f)));
        }

        /// <summary>つかんでいた物を放す。ピースは重力で落ちる（フライパンの上なら、フライパンの中の物になる＝焼ける）</summary>
        void ReleaseGrabbed()
        {
            if (draggingBoard) TurnBoardVegetableIntoItemIfOffBoard();
            draggingBoard = false;
            if (heldPiece == null) return;
            heldPiece.isKinematic = false;
            heldPiece.useGravity = true;
            heldPiece.linearVelocity = Vector3.zero;
            heldPiece.WakeUp();
            var cookable = heldPiece.GetComponent<CookablePiece>();
            if (pan != null && cookable != null && pan.IsOverPan(heldPiece.position)) pan.Adopt(cookable);
            heldPiece = null;
        }

        /// <summary>
        /// マウスの指す所 → items の位置（u：コンロの左 0 → 右 1、v：台の手前 0 → コンロの奥 1）。
        /// 見えている物（コンロ・フライパン・台）に当たった所を使う。当たらなければ、コンロの天板の高さの面
        /// </summary>
        static bool TryPointOnKitchen(Camera camera, Vector2 pointer, out Vector2 uv)
        {
            Ray ray = camera.ScreenPointToRay(pointer);
            Vector3 point;
            if (TryHitKitchen(ray, out RaycastHit hit)) point = hit.point;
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

            // 台の上のどこへでも動かせる（12-07。前はコンロの範囲の中だけだった）
            float xMm = point.x * 1000, yMm = point.z * 1000;
            uv = KitchenLayout.ClampToTable(
                (xMm - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                yMm / (KitchenLayout.StoveY + KitchenLayout.StoveDepth));
            return true;
        }

        /// <summary>
        /// マウスの光線が当たった、いちばん手前の物。動かしている野菜（StoveItemsView。12-07 から当たり判定がある）はのぞく
        /// （野菜の上に当たると、つかんだ野菜が少しずつ手前へずれていく）
        /// </summary>
        static bool TryHitKitchen(Ray ray, out RaycastHit nearest)
        {
            nearest = default;
            bool found = false;
            foreach (var hit in Physics.RaycastAll(ray, 5f))
            {
                // 動く物（野菜・ピース・フライパンなど、重さのある物）はのぞいて、台・まな板・コンロなどの面に当てる
                if (hit.collider.attachedRigidbody != null) continue;
                if (hit.collider.GetComponentInParent<StoveItemsView>() != null) continue;
                if (found && hit.distance >= nearest.distance) continue;
                nearest = hit;
                found = true;
            }
            return found;
        }

        void OnGUI()
        {
            if (!string.IsNullOrEmpty(notice) && Time.time < noticeUntil)
            {
                var style = new GUIStyle(GUI.skin.box) { fontSize = 18, wordWrap = true };
                style.normal.textColor = Color.yellow;
                GUI.Box(new Rect(Screen.width / 2f - 360, 20, 720, 60), notice, style);
            }
            if (!testing) return;
            if (textStyle == null)
            {
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                textStyle.normal.textColor = Color.white;
            }
            const string help = "野菜のテスト：B で野菜を出す・X で減らす・左ドラッグで動かす・右クリックで消す・N でコンロの手前に出す・T で包丁（カーソルを野菜の上にすばやく通すと切る）・V で終わる\n" +
                "フライパン：左ドラッグで持つ・持ったままホイールで傾ける・すばやく左右に振ると中が跳ねる　皿・塩・こしょう・電子レンジも動かせる　電子レンジの扉はつかんで引く　つまみは回す";
            var area = new Rect(8, Screen.height - 56, 960, 48);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 6, area.y + 4, area.width - 12, 40), help, textStyle);
        }
    }
}
