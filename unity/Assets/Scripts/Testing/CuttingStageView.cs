using System.Collections;
using System.Collections.Generic;
using Omamagoto.Events;
using Omamagoto.Kitchen;
using Omamagoto.SliceTest;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Omamagoto.Testing
{
    /// <summary>
    /// 野菜を切る画面（2026-12-08 ユーザー「野菜を切るモードを作って、野菜だけ映して、そこで野菜を浮かせて切る画面を作ってみて」）。
    ///
    /// - G キー（テストのボタンでも）で開く / 閉じる。開いているあいだは、キッチンの上に、この画面だけを全部に出す
    /// - 野菜が 1 つ、まん中に浮かんで、ゆっくり回っている。マウスで野菜の上をなぞると、なぞった線のとおりに切れる
    ///   （野菜に入った所と出た所を結んだ線と、カメラの向きでできる面で切る。少し速くなぞったときだけ切る）
    /// - 切れたかけらは、切り口と直角の向きに飛んで離れ、また浮かぶ。かけらも、また切れる（maxPieces 個まで）
    /// - スペース：次の野菜を出す
    /// - **カメラで映った野菜を出す**（12-08 ユーザー「カメラで映った野菜に対して同じように切れるようにしたい」→「映った種類を出して、マウスで切る」）：
    ///   カメラ（サーバー経由の position）が、まな板の上に野菜を見つけたら、その種類の野菜をこの画面に出す。
    ///   同じ種類が cameraStableSeconds 秒つづいたら出す（見まちがいで、ころころ変わらないように）。
    ///   同じ野菜を見ているあいだは出し直さない（切っている途中で丸ごとにもどらない）。cameraGoneSeconds 秒見えなくなってから、また見えたら、新しい野菜として出し直す
    ///
    /// 野菜のモデルと切る仕組みは、まな板の部品（BoardVegetableView）から借りる（まな板で切るのと同じ、前の PR の自作の切断。別スレッド）。
    /// キッチンから遠い所（stageOffset）に、この画面だけのカメラ・明かりを作る。閉じたら全部消す。
    /// 今はマウスの仮（中間発表用）。本番の包丁で切るときは、まな板の部品が切る。
    /// </summary>
    public class CuttingStageView : MonoBehaviour
    {
        /// <summary>今、野菜を切る画面を出しているか（出しているあいだ、キッチンのマウスの操作は止める）</summary>
        public static bool IsOpen { get; private set; }

        // 調整用の値（シーンに保存された値で上書きされないように const にする）
        static readonly Vector3 StageOffset = new Vector3(0, -200, 0); // キッチンのカメラに映らない、遠い所
        const float VegetableSize = 0.55f;      // 丸ごとの野菜の、いちばん長い所の長さ（m。画面の高さのおよそ半分）
        const float CameraDistance = 1.8f;
        const float CameraFieldOfView = 35f;
        const int MaxPieces = 24;
        const float MinPieceRadius = 0.035f;    // これより小さいかけらは、もう切らない
        const float MaxCutOffsetRatio = 0.6f;   // 切る線が真ん中から外れていても、半径のこれだけまでに寄せる（はしを細く切りすぎない）
        const float MaxStrokeSeconds = 0.6f;    // 入ってから出るまでが、これより長いと切らない（ゆっくり動かしただけ）
        const float MinStrokePixels = 12f;      // 入った所と出た所が、これより近いと切らない（1080 の高さのとき）
        const float FlyApartSpeed = 0.9f;       // 切れたかけらが離れる速さ（m/秒）
        const float TrailSeconds = 0.12f;
        const float TrailMinSpeed = 300f;       // これより速く動かしたときだけ、刃の線を出す（ピクセル/秒。1080 の高さのとき）

        const float MaxCameraDistance = 4f;     // かけらが広がったら、ここまで引いて全部を映す
        const string StageName = "CuttingStage";

        const float CameraStableSeconds = 0.5f; // カメラが同じ種類を、これだけ見つづけたら出す
        const float CameraGoneSeconds = 1.5f;   // これだけ見えなくなってから、また見えたら、新しい野菜として出し直す

        static readonly Color Background = new Color(0.10f, 0.12f, 0.18f);

        /// <summary>浮かんでいる野菜 1 つ（丸ごと・かけら）</summary>
        sealed class Piece
        {
            public Transform Root;
            public MeshFilter[] Filters;
            public Vector3 Base;          // 浮き沈みを足す前の位置
            public Vector3 Velocity;
            public Vector3 Spin;          // 回る速さ（度/秒。世界の軸）
            public float Phase;
            public float Radius;
            public Vector3 FullScale;
            public float Grow = 1;        // 出てくるときに大きくなる（0〜1）
            public bool Slicing;
            public bool Inside;           // なぞっている線が、今この上にある
            public Vector2 EnterPointer;
            public float EnterTime;
        }

        readonly List<Piece> pieces = new List<Piece>();
        readonly List<(Vector3 point, float time)> trail = new List<(Vector3, float)>();
        BoardVegetableView board;
        List<string> items = new List<string>();
        int itemIndex;
        string currentItem;
        int cutCount;
        Transform stageRoot;
        Camera stageCamera;
        LineRenderer trailLine;
        Material trailMaterial;
        float cameraDistance;
        Vector2 lastPointer;
        bool hasLastPointer;
        Rect buttonsRect;
        GUIStyle titleStyle, textStyle, buttonStyle;

        // カメラで映った野菜
        EventRouter router;
        string cameraItem;        // 今カメラが見ている野菜（見えていなければ null）
        float cameraItemSince;    // cameraItem を見はじめた時刻
        float cameraLostAt = -100; // 最後に見えなくなった時刻
        string cameraShown;       // カメラの野菜として、この画面に出した野菜（同じ野菜を見ているあいだは出し直さない）

        Vector3 Center => StageOffset;

        void Update()
        {
            var keyboard = Keyboard.current;
            if (keyboard != null && keyboard.gKey.wasPressedThisFrame) Toggle();
            if (!IsOpen) return;
            if (stageRoot == null) { Close(); return; } // 再生中にスクリプトを読み直した など
            if (keyboard != null && keyboard.spaceKey.wasPressedThisFrame) NextVegetable();

            ShowCameraItem();
            HandleMouse();
            MovePieces(Time.deltaTime);
            FitCamera(Time.deltaTime);
            UpdateTrail();
        }

        void OnEnable()
        {
            // 再生中にスクリプトを読み直すと、開いていた画面の物だけが残る（カメラがキッチンの上をおおったまま）。それを片づける
            if (!IsOpen) CleanUpLeftovers();
            router = GetComponent<EventRouter>();
            if (router != null) router.OnPosition += HandlePosition;
        }

        void OnDisable()
        {
            if (router != null) router.OnPosition -= HandlePosition;
            if (IsOpen) Close();
        }

        // ---------------- カメラで映った野菜 ----------------

        /// <summary>
        /// 物の位置が届いた。カメラ（サーバー経由）が見つけた、まな板の上の野菜を覚える。
        /// この PC の中で作った位置（マウス・デモ・キー）は見ない
        /// </summary>
        void HandlePosition(ScreenEvent e)
        {
            if (e.Device == "mouse" || e.Device == "demo" || e.Device == "keyboard") return;
            if (string.IsNullOrEmpty(e.Item) || e.Item == "knife") return;
            if (e.Visible == false)
            {
                if (e.Item == cameraItem)
                {
                    cameraItem = null;
                    cameraLostAt = Time.time;
                }
                return;
            }
            if (board == null) board = FindAnyObjectByType<BoardVegetableView>();
            if (board == null || !board.TryGetWholeModel(e.Item, out _, out _)) return; // モデルがない物
            if (e.Item == cameraItem) return;
            // 前の野菜が見えなくなってから時間がたっていれば、同じ種類でも新しい野菜
            if (cameraItem == null && Time.time - cameraLostAt >= CameraGoneSeconds) cameraShown = null;
            cameraItem = e.Item;
            cameraItemSince = Time.time;
        }

        /// <summary>カメラが同じ野菜を少し見つづけたら、その野菜を出す（もう出していれば何もしない）</summary>
        void ShowCameraItem()
        {
            if (cameraItem == null && Time.time - cameraLostAt >= CameraGoneSeconds) cameraShown = null;
            if (cameraItem == null || cameraItem == cameraShown) return;
            if (Time.time - cameraItemSince < CameraStableSeconds) return;
            cameraShown = cameraItem;
            int index = items.IndexOf(cameraItem);
            if (index >= 0) itemIndex = index;
            Spawn(cameraItem);
            Debug.Log($"[野菜を切る画面] カメラが {cameraItem} を見つけたので出しました");
        }

        static void CleanUpLeftovers()
        {
            var leftover = GameObject.Find(StageName);
            if (leftover != null) Destroy(leftover);
            foreach (var mark in FindObjectsByType<HiddenByCuttingStage>(FindObjectsSortMode.None))
            {
                if (mark.TryGetComponent(out Canvas canvas)) canvas.enabled = true;
                Destroy(mark);
            }
        }

        /// <summary>開く / 閉じる（G キー・テストのボタン）</summary>
        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            if (IsOpen) return;
            board = FindAnyObjectByType<BoardVegetableView>();
            items = board != null ? board.WholeModelItems() : new List<string>();
            if (items.Count == 0)
            {
                Debug.LogWarning("[野菜を切る画面] 野菜のモデルが見つかりません（まな板の部品 BoardVegetableView の models が空）");
                return;
            }
            IsOpen = true;
            BuildStage();
            // カメラが野菜を見ていれば、その野菜から。なければ、今まな板にある野菜からはじめる
            string first = cameraItem ?? board.Item;
            if (cameraItem != null) cameraShown = cameraItem;
            int start = first != null ? items.IndexOf(first) : -1;
            itemIndex = start >= 0 ? start : 0;
            Spawn(items[itemIndex]);
            Debug.Log("[野菜を切る画面] 開きました（マウスでなぞると切れる・スペースで次の野菜・G でもどる）");
        }

        public void Close()
        {
            IsOpen = false;
            StopAllCoroutines(); // 切っている途中の計算は捨てる
            ClearPieces();
            trail.Clear();
            if (stageRoot != null) Destroy(stageRoot.gameObject);
            if (trailMaterial != null) Destroy(trailMaterial);
            stageRoot = null;
            stageCamera = null;
            trailLine = null;
            CleanUpLeftovers(); // 消した表示を元にもどす
            hasLastPointer = false;
        }

        /// <summary>次の野菜を出す（スペース・画面のボタン）</summary>
        public void NextVegetable()
        {
            if (!IsOpen || items.Count == 0) return;
            itemIndex = (itemIndex + 1) % items.Count;
            Spawn(items[itemIndex]);
        }

        /// <summary>今の野菜を、丸ごとにもどす</summary>
        public void Again()
        {
            if (!IsOpen || currentItem == null) return;
            Spawn(currentItem);
        }

        // ---------------- 画面を作る ----------------

        void BuildStage()
        {
            CleanUpLeftovers();
            stageRoot = new GameObject(StageName).transform;
            stageRoot.position = Center;

            // この画面だけのカメラ。キッチンのカメラより後に、画面全部をぬりつぶして描く
            var cameraObject = new GameObject("CuttingStageCamera");
            cameraObject.transform.SetParent(stageRoot, false);
            cameraObject.transform.position = Center + new Vector3(0, 0.25f, -CameraDistance);
            cameraObject.transform.LookAt(Center);
            stageCamera = cameraObject.AddComponent<Camera>();
            stageCamera.clearFlags = CameraClearFlags.SolidColor;
            stageCamera.backgroundColor = Background;
            stageCamera.fieldOfView = CameraFieldOfView;
            stageCamera.nearClipPlane = 0.05f;
            stageCamera.farClipPlane = 8f; // キッチンは映さない
            cameraDistance = CameraDistance;
            var main = Camera.main;
            stageCamera.depth = (main != null ? main.depth : 0) + 50;
            if (main != null) stageCamera.targetDisplay = main.targetDisplay;

            // 明かり（前から・横から）。届く距離を短くして、キッチンには当てない
            AddLight("KeyLight", new Vector3(0.7f, 1.0f, -1.3f), 3.0f, new Color(1f, 0.97f, 0.92f));
            AddLight("RimLight", new Vector3(-1.0f, 0.4f, 0.9f), 2.0f, new Color(0.7f, 0.8f, 1f));

            // なぞった刃の線
            var trailObject = new GameObject("KnifeTrail");
            trailObject.transform.SetParent(stageRoot, false);
            trailLine = trailObject.AddComponent<LineRenderer>();
            trailMaterial = new Material(Shader.Find("Sprites/Default"));
            trailLine.material = trailMaterial;
            trailLine.useWorldSpace = true;
            trailLine.numCapVertices = 4;
            trailLine.widthCurve = new AnimationCurve(new Keyframe(0, 0), new Keyframe(1, 0.012f));
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(new Color(0.8f, 0.9f, 1f), 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(0.9f, 1) });
            trailLine.colorGradient = gradient;
            trailLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trailLine.positionCount = 0;

            // キッチンの画面の上に出す表示（火の強さ など）は、この画面の上にも出てしまうので、開いているあいだは消す
            foreach (var canvas in FindObjectsByType<Canvas>(FindObjectsSortMode.None))
            {
                if (canvas.enabled && canvas.renderMode == RenderMode.ScreenSpaceOverlay)
                {
                    canvas.enabled = false;
                    canvas.gameObject.AddComponent<HiddenByCuttingStage>();
                }
            }
        }

        void AddLight(string name, Vector3 offset, float intensity, Color color)
        {
            var lightObject = new GameObject(name);
            lightObject.transform.SetParent(stageRoot, false);
            lightObject.transform.position = Center + offset;
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 4f;
            light.intensity = intensity;
            light.color = color;
            light.shadows = LightShadows.None;
        }

        // ---------------- 野菜を出す ----------------

        void Spawn(string item)
        {
            StopAllCoroutines();
            ClearPieces();
            cutCount = 0;
            currentItem = item;
            if (board == null || !board.TryGetWholeModel(item, out GameObject prefab, out bool lieDown)) return;

            var holder = new GameObject(item).transform;
            holder.SetParent(stageRoot, false);
            holder.position = Center;
            var model = Instantiate(prefab, holder);
            model.transform.localPosition = Vector3.zero;
            if (lieDown) model.transform.localRotation = Quaternion.Euler(0, 0, -90) * model.transform.localRotation;
            foreach (var body in model.GetComponentsInChildren<Rigidbody>()) Destroy(body); // 浮かせる（落とさない）
            foreach (var collider in model.GetComponentsInChildren<Collider>()) Destroy(collider);

            // 大きさをそろえて、形の真ん中を holder の原点にする（回すと、その場で回る）
            Bounds bounds = WorldBounds(holder);
            float longest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            if (longest > 0.0001f) holder.localScale = Vector3.one * (VegetableSize / longest);
            Recenter(holder);
            holder.position = Center;

            var piece = MakePiece(holder);
            piece.Grow = 0;
            piece.Spin = new Vector3(8f, 35f, 0);
            pieces.Add(piece);
        }

        Piece MakePiece(Transform root)
        {
            Bounds bounds = WorldBounds(root);
            return new Piece
            {
                Root = root,
                Filters = root.GetComponentsInChildren<MeshFilter>(),
                Base = root.position,
                Phase = Random.Range(0f, Mathf.PI * 2),
                Radius = Mathf.Max(bounds.extents.x, bounds.extents.y, bounds.extents.z),
                FullScale = root.localScale,
            };
        }

        void ClearPieces()
        {
            foreach (var piece in pieces)
            {
                if (piece.Root == null) continue;
                var owner = piece.Root.GetComponent<SliceModel>();
                if (owner != null) owner.DestroyWithMeshes(); // 切って作った Mesh もいっしょに消す
                else Destroy(piece.Root.gameObject);
            }
            pieces.Clear();
        }

        // ---------------- 浮かせる ----------------

        void MovePieces(float dt)
        {
            float time = Time.time;
            for (int i = 0; i < pieces.Count; i++)
            {
                var a = pieces[i];
                if (a.Root == null) continue;
                // かけらどうしが重ならないように、おし合う
                for (int j = i + 1; j < pieces.Count; j++)
                {
                    var b = pieces[j];
                    if (b.Root == null) continue;
                    Vector3 between = a.Base - b.Base;
                    float distance = between.magnitude;
                    float want = (a.Radius + b.Radius) * 0.85f;
                    if (distance >= want) continue;
                    Vector3 push = (distance > 0.0001f ? between / distance : Random.onUnitSphere) * (want - distance) * 6f * dt;
                    a.Velocity += push;
                    b.Velocity -= push;
                }
                // まん中へ、ゆっくりもどる（画面から出ていかない）。奥行きは強めにもどす
                Vector3 fromCenter = a.Base - Center;
                fromCenter.z *= 3f;
                a.Velocity -= fromCenter * 2.5f * dt;
                a.Velocity *= Mathf.Exp(-2.2f * dt);
                a.Base += a.Velocity * dt;

                float bob = Mathf.Sin(time * 1.6f + a.Phase) * 0.025f;
                a.Root.position = a.Base + Vector3.up * bob;
                a.Root.Rotate(a.Spin * dt, Space.World);
                // 切ったときの速い回りは、だんだん、ゆっくりな回りにもどる
                Vector3 idle = new Vector3(0, a.Spin.y >= 0 ? 30f : -30f, 0);
                a.Spin = Vector3.Lerp(a.Spin, idle, 1 - Mathf.Exp(-1.2f * dt));

                if (a.Grow < 1)
                {
                    a.Grow = Mathf.Min(1, a.Grow + dt / 0.35f);
                    float t = a.Grow;
                    float pop = 1 + Mathf.Sin(t * Mathf.PI) * 0.12f; // 少しはずむ
                    a.Root.localScale = a.FullScale * (t * t * (3 - 2 * t)) * pop;
                }
            }
        }

        /// <summary>かけらが全部映るように、カメラを前後させる（かけらが増えて広がると引く。少ないときは近づく）</summary>
        void FitCamera(float dt)
        {
            if (stageCamera == null) return;
            float tanY = Mathf.Tan(CameraFieldOfView * 0.5f * Mathf.Deg2Rad);
            float tanX = tanY * Mathf.Max(stageCamera.aspect, 0.1f);
            Transform view = stageCamera.transform;
            float want = CameraDistance;
            foreach (var piece in pieces)
            {
                if (piece.Root == null) continue;
                Vector3 offset = piece.Root.position - Center;
                float x = Mathf.Abs(Vector3.Dot(offset, view.right)) + piece.Radius;
                float y = Mathf.Abs(Vector3.Dot(offset, view.up)) + piece.Radius;
                float z = Vector3.Dot(offset, view.forward); // 手前に来たかけらは、そのぶん引く
                want = Mathf.Max(want, x / tanX * 1.1f - z, y / tanY * 1.1f - z);
            }
            want = Mathf.Min(want, MaxCameraDistance);
            cameraDistance = Mathf.Lerp(cameraDistance, want, 1 - Mathf.Exp(-2.5f * dt));
            Vector3 back = new Vector3(0, 0.25f, -CameraDistance).normalized;
            view.position = Center + back * cameraDistance;
            view.LookAt(Center);
        }

        // ---------------- なぞって切る ----------------

        void HandleMouse()
        {
            var mouse = Mouse.current;
            if (mouse == null || stageCamera == null) return;
            Vector2 pointer = mouse.position.ReadValue();
            if (!hasLastPointer)
            {
                lastPointer = pointer;
                hasLastPointer = true;
                return;
            }
            float scale = Screen.height / 1080f;
            float dt = Mathf.Max(Time.unscaledDeltaTime, 0.0001f);
            float speed = (pointer - lastPointer).magnitude / dt;
            bool overUi = TestButtonPanel.IsOverPanel(pointer) || buttonsRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));

            if (speed >= TrailMinSpeed * scale && !overUi)
            {
                Ray trailRay = stageCamera.ScreenPointToRay(pointer);
                trail.Add((trailRay.GetPoint(1.0f), Time.time)); // 野菜より手前に出す
            }

            if (!overUi)
            {
                // 前のフレームの位置から今の位置までを、細かく区切って見る（速く動かしても、小さいかけらを飛ばさない）
                float length = (pointer - lastPointer).magnitude;
                int steps = Mathf.Clamp(Mathf.CeilToInt(length / (8f * scale)), 1, 60);
                var cuts = new List<(Piece piece, Vector2 from, Vector2 to)>();
                for (int s = 1; s <= steps; s++)
                {
                    Vector2 sample = Vector2.Lerp(lastPointer, pointer, s / (float)steps);
                    Ray ray = stageCamera.ScreenPointToRay(sample);
                    foreach (var piece in pieces)
                    {
                        if (piece.Root == null || piece.Slicing) continue;
                        bool hit = RayHits(piece, ray);
                        if (hit && !piece.Inside)
                        {
                            piece.Inside = true;
                            piece.EnterPointer = sample;
                            piece.EnterTime = Time.time;
                        }
                        else if (!hit && piece.Inside)
                        {
                            piece.Inside = false;
                            bool quick = Time.time - piece.EnterTime <= MaxStrokeSeconds;
                            bool long_ = (sample - piece.EnterPointer).magnitude >= MinStrokePixels * scale;
                            if (quick && long_) cuts.Add((piece, piece.EnterPointer, sample));
                        }
                    }
                }
                foreach (var (piece, from, to) in cuts) TryCut(piece, from, to);
            }
            lastPointer = pointer;
        }

        /// <summary>画面の線（from → to）で、かけらを切る。線とカメラの向きでできる面で切る</summary>
        void TryCut(Piece piece, Vector2 from, Vector2 to)
        {
            if (pieces.Count >= MaxPieces || piece.Radius < MinPieceRadius) return;
            if (board == null || currentItem == null) return;
            Vector3 center = WorldBounds(piece.Root).center;
            float depth = Vector3.Dot(center - stageCamera.transform.position, stageCamera.transform.forward);
            Vector3 a = stageCamera.ScreenToWorldPoint(new Vector3(from.x, from.y, depth));
            Vector3 b = stageCamera.ScreenToWorldPoint(new Vector3(to.x, to.y, depth));
            Vector3 along = b - a;
            if (along.sqrMagnitude < 1e-8f) return;
            Vector3 viewDirection = (center - stageCamera.transform.position).normalized;
            Vector3 normal = Vector3.Cross(along, viewDirection).normalized;
            float offset = Mathf.Clamp(Vector3.Dot(normal, a - center), -piece.Radius * MaxCutOffsetRatio, piece.Radius * MaxCutOffsetRatio);
            var plane = new SlicePlane(center + normal * offset, normal);
            StartCoroutine(Slice(piece, plane, along.normalized));
        }

        IEnumerator Slice(Piece piece, SlicePlane plane, Vector3 along)
        {
            piece.Slicing = true;
            piece.Inside = false;
            ModelSliceResult result = null;
            // かけらそのものを切る（切れたら、元のかけらは切る仕組みが消す。切れなければ、そのまま残る）
            yield return board.SlicerOf(currentItem).SliceThreaded(piece.Root.gameObject, plane, r => result = r);
            if (result == null)
            {
                piece.Slicing = false; // 面が、かけらを通らなかった
                yield break;
            }
            pieces.Remove(piece);
            cutCount++;
            foreach (var (side, sign) in new[] { (result.UpperModel.transform, 1f), (result.LowerModel.transform, -1f) })
            {
                Recenter(side);
                var next = MakePiece(side);
                next.Velocity = piece.Velocity + plane.Normal * (FlyApartSpeed * sign);
                // 切った線を軸にして、切り口が見えるように回す
                next.Spin = Vector3.Cross(plane.Normal, along) * (sign * Random.Range(90f, 160f)) + piece.Spin;
                next.Phase = piece.Phase + sign;
                pieces.Add(next);
            }
        }

        /// <summary>レイが、かけらのどれかの部品の箱（部品の向きのままの箱）を通るか</summary>
        static bool RayHits(Piece piece, Ray ray)
        {
            foreach (var filter in piece.Filters)
            {
                if (filter == null || filter.sharedMesh == null) continue;
                var t = filter.transform;
                var local = new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformVector(ray.direction));
                if (filter.sharedMesh.bounds.IntersectRay(local)) return true;
            }
            return false;
        }

        void UpdateTrail()
        {
            if (trailLine == null) return;
            float now = Time.time;
            trail.RemoveAll(p => now - p.time > TrailSeconds);
            trailLine.positionCount = trail.Count;
            for (int i = 0; i < trail.Count; i++) trailLine.SetPosition(i, trail[i].point);
        }

        // ---------------- 形の箱 ----------------

        static Bounds WorldBounds(Transform shape)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(shape.position, Vector3.zero);
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        /// <summary>形の真ん中が root の原点にくるように、中身をずらす（root の世界の位置は、形の真ん中へ動く）</summary>
        static void Recenter(Transform root)
        {
            Vector3 delta = WorldBounds(root).center - root.position;
            foreach (Transform child in root) child.position -= delta;
            root.position += delta;
        }

        // ---------------- 画面の文字・ボタン ----------------

        void OnGUI()
        {
            if (!IsOpen) return;
            float scale = Screen.height / 1080f;
            if (titleStyle == null)
            {
                titleStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontStyle = FontStyle.Bold };
                textStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter };
                buttonStyle = new GUIStyle(GUI.skin.button);
            }
            titleStyle.fontSize = Mathf.RoundToInt(40 * scale);
            textStyle.fontSize = Mathf.RoundToInt(24 * scale);
            buttonStyle.fontSize = Mathf.RoundToInt(24 * scale);
            titleStyle.normal.textColor = Color.white;
            textStyle.normal.textColor = new Color(0.85f, 0.9f, 1f);

            GUI.Label(new Rect(0, 30 * scale, Screen.width, 60 * scale), $"野菜を切る　{JapaneseName(currentItem)}", titleStyle);
            string state = pieces.Count >= MaxPieces ? "もう切れません（スペースで次の野菜）" : $"切った回数 {cutCount}　かけら {pieces.Count} 個";
            GUI.Label(new Rect(0, 90 * scale, Screen.width, 40 * scale), state, textStyle);
            string seen = cameraItem != null ? $"カメラ：{JapaneseName(cameraItem)} を見ています" : "カメラ：野菜は見えていません";
            GUI.Label(new Rect(0, 130 * scale, Screen.width, 40 * scale), seen, textStyle);
            GUI.Label(new Rect(0, Screen.height - 60 * scale, Screen.width, 40 * scale),
                "マウスで野菜の上を、すっとなぞると切れる　スペース：次の野菜　G：キッチンにもどる", textStyle);

            float w = 220 * scale, h = 56 * scale, gap = 12 * scale;
            float x = 30 * scale, y = Screen.height - 80 * scale - h * 3 - gap * 2;
            buttonsRect = new Rect(x, y, w, h * 3 + gap * 2);
            if (GUI.Button(new Rect(x, y, w, h), "次の野菜（スペース）", buttonStyle)) NextVegetable();
            if (GUI.Button(new Rect(x, y + h + gap, w, h), "もう一度", buttonStyle)) Again();
            if (GUI.Button(new Rect(x, y + (h + gap) * 2, w, h), "もどる（G）", buttonStyle)) Close();
        }

        static string JapaneseName(string item)
        {
            switch (item)
            {
                case "carrot": return "にんじん";
                case "pepper": return "ピーマン";
                case "onion": return "玉ねぎ";
                case "napa_cabbage": return "白菜";
                case "lettuce": return "レタス";
                case "broccoli": return "ブロッコリー";
                case "corn": return "とうもろこし";
                case "eggplant": return "なす";
                case "chili": return "とうがらし";
                case "potato": return "じゃがいも";
                case "tomato": return "トマト";
                default: return item ?? "";
            }
        }
    }
}
