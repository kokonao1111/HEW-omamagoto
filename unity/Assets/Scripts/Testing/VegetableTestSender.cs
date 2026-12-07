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
    ///   マウスの左    野菜をつかんで動かす（フライパンの上で放すと、ふちを越えて中に落ちる）。
    ///                 まな板の野菜・切ったかけら・フライパンや皿のピースも、つかんで動かせる（12-07。ピースは放すと落ちる）。
    ///                 コンロの野菜をまな板の上で放すと、まな板の野菜になって、C キー・包丁で切れる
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
        public static readonly string[] Kinds = { "pepper", "broccoli", "carrot", "eggplant", "onion", "corn", "chili", "napa_cabbage" };

        [Tooltip("つかめる距離（画面のピクセル）")]
        [SerializeField] float pickPixels = 70;
        [Tooltip("items を送る間かくの秒数（StoveItemsView は 1 秒届かないと消すので、それより短く）")]
        [SerializeField] float sendInterval = 0.1f;
        [Tooltip("持ち上げたフライパンの高さ（五徳の上から。m）")]
        [SerializeField] float panLiftHeight = 0.06f;
        [Tooltip("ホイール 1 目盛りで傾ける角度（度）")]
        [SerializeField] float panTiltPerNotch = 6f;
        [Tooltip("傾けられる角度の上限（度）")]
        [SerializeField] float panMaxTilt = 40f;

        LocalEventSender sender;
        DemoPlayer demo;
        readonly List<SeenItem> items = new List<SeenItem>();
        bool testing;
        int dragging = -1;
        int nextKind = 2;
        int boardKind;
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

        void Update()
        {
            // 再生中にスクリプトを読み直すと、ふつうのクラス（LocalEventSender）は空になる。そのときは作り直す（2026-12-01）
            if (sender == null) sender = new LocalEventSender("mouse", GetComponent<EventRouter>());
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.vKey.wasPressedThisFrame) SetTesting(!testing);
            if (keyboard != null && keyboard.bKey.wasPressedThisFrame) NextBoardVegetable();
            knobBusy = HandleKnobMouse(); // コンロのつまみは、テスト中でなくても、マウスで回せる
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
            ReleasePan();
            ReleaseGrabbed();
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
            if (knobBusy) return; // つまみを回している
            Vector2 pointer = mouse.position.ReadValue();

            if (holdingPan)
            {
                HoldPan(camera, pointer, mouse);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) ReleasePan();
                return;
            }

            if (TestButtonPanel.IsOverPanel(pointer)) return; // テストのボタンを押しているときは、野菜をつかまない
            if (heldPiece != null || draggingBoard)
            {
                if (heldPiece != null) HoldPiece(camera, pointer);
                if (draggingBoard) DragBoardVegetable(camera, pointer);
                if (mouse.leftButton.wasReleasedThisFrame || !mouse.leftButton.isPressed) ReleaseGrabbed();
                return;
            }

            if (mouse.leftButton.wasPressedThisFrame)
            {
                // つかむ順：切ったかけら・フライパンや皿のピース（マウスの下）→ いちばん近い野菜（コンロの野菜・まな板の野菜）→ フライパン
                if (TryPickPiece(camera, pointer)) return;
                dragging = Nearest(camera, pointer, out float stoveDistance);
                if (BoardVegetableDistance(camera, pointer) < Mathf.Min(stoveDistance, pickPixels))
                {
                    dragging = -1;
                    draggingBoard = true;
                    return;
                }
                if (dragging >= 0) MoveItemToShown(dragging);
                // 野菜が近くになければ、フライパンをつかむ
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

            if (!over || TestButtonPanel.IsOverPanel(pointer) || holdingPan || heldPiece != null || draggingBoard || dragging >= 0) return false;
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
            float bestDistance = pickPixels;
            distanceOut = float.PositiveInfinity;
            for (int i = 0; i < items.Count; i++)
            {
                // 野菜の真ん中あたり（のる面から 4 cm 上）を、画面の位置にする
                Vector3 world = ShownPosition(items[i]) + Vector3.up * 0.04f;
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
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null) return;

            string kind = items[index].Item;
            if (board.Item != null && !board.IsCut && board.Root != null && board.Root.childCount > 0)
            {
                // 前の丸ごとの野菜は、まな板の左どなり（台の上）へよける
                float asideX = KitchenLayout.BoardX - 45;
                float asideY = Mathf.Clamp(y, 40, KitchenLayout.BoardY + KitchenLayout.BoardDepth);
                items.Add(new SeenItem
                {
                    Item = board.Item,
                    X = (asideX - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                    Y = asideY / (KitchenLayout.StoveY + KitchenLayout.StoveDepth),
                });
            }
            else if (board.IsCut) board.ReleasePieces();

            items.RemoveAt(index);
            float u = (x - KitchenLayout.BoardX) / KitchenLayout.BoardWidth;
            float depthRatio = (y - KitchenLayout.BoardY) / KitchenLayout.BoardDepth;
            sender.VegetablePosition(kind, u, KitchenLayout.BoardYFromFront ? depthRatio : 1 - depthRatio, 0);
            sender.Items("stove", items.ToArray()); // すぐ消す（次に送るまで待つと、同じ野菜が 2 つ見える）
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
            float x = Mathf.Clamp(hit.point.x * 1000, 0, KitchenLayout.Width);
            float y = Mathf.Clamp(hit.point.z * 1000, 0, KitchenLayout.Depth);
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
            return true;
        }

        /// <summary>つまんだピースを、マウスの指す所の少し上へ</summary>
        void HoldPiece(Camera camera, Vector2 pointer)
        {
            if (!TryHitKitchen(camera.ScreenPointToRay(pointer), out RaycastHit hit)) return;
            Vector3 target = hit.point + Vector3.up * 0.05f;
            heldPiece.MovePosition(Vector3.Lerp(heldPiece.position, target, 1 - Mathf.Exp(-Time.deltaTime / 0.03f)));
        }

        /// <summary>つかんでいた物を放す。ピースは重力で落ちる（フライパンの上なら、フライパンの中の物になる＝焼ける）</summary>
        void ReleaseGrabbed()
        {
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
            if (!testing) return;
            if (textStyle == null)
            {
                textStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
                textStyle.normal.textColor = Color.white;
            }
            const string help = "野菜のテスト：左ドラッグで動かす（まな板の野菜・切ったかけらも）・右クリックで消す・N でふやす・V で終わる（まな板：B でかえる・C で切る・A で入れる）\n" +
                "フライパン：左ドラッグで持つ・持ったままホイールで傾ける・すばやく左右に振ると中が跳ねる";
            var area = new Rect(8, Screen.height - 56, 960, 48);
            GUI.Box(area, GUIContent.none);
            GUI.Label(new Rect(area.x + 6, area.y + 4, area.width - 12, 40), help, textStyle);
        }
    }
}
