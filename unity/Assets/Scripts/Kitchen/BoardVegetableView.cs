using System;
using System.Collections;
using System.Collections.Generic;
using Omamagoto.Events;
using Omamagoto.SliceTest;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// まな板の上の野菜（本番の 3D モデル）。切ると、二つに割れて、切り口を上にして左右に開く（2026-11-30）。
    ///
    /// - position（item が models にある野菜）：その野菜をまな板の上に出す。位置（0〜1）と向き（度）に合わせる
    /// - cut：二つに割る（1 回目だけ。2 回目からは見た目は変えない）
    /// - 包丁を当てた向きで切る（2026-12-01）：包丁の position（tip・grip）の刃の線が野菜の上を通っているときに swing が来たら、
    ///   その刃の線で切る。cut が来たときも、直前（knifeMemorySeconds 秒以内）に当てていた刃の線で切る。
    ///   freeCutItems の野菜（今は全部）は、その場でメッシュを刃の線どおりに切る（SliceTest の自作の切断。別スレッド）。
    ///   切ったあとのかけらも、刃が当たったものを、また刃の線で切れる（縦に切ってから、ななめに など。maxPieces 個まで）。
    ///   本物では「振り下ろし（swing）ですぐ切る」と「おもちゃが本当に割れた（cut）で切る」の両方で切れる。
    ///   振り下ろしで切ってから sameCutSeconds 秒以内の cut は、同じ 1 回とみなして切らない（ユーザーと決めた。12-01）
    ///   はじめは切り口がきれいな 5 つ（にんじん・ピーマン・玉ねぎ・白菜・レタス）だけにしていたが、ほかの野菜が縦にしか割れず
    ///   「縦に切っても横に切れる」とユーザーに言われたので、全部にした（12-01）。なすは片方の切り口がふさがらない（GLB の作りのため）。
    ///   freeCutItems にない野菜は、二つに切った版の GLB を使う（丸い野菜は刃の向きに回して割る。長い野菜は縦にしか割れない）
    /// - add（zone: pan / plate）：半分（切る前なら丸ごと）を、フライパンか皿へ飛ばす
    /// - reset：丸ごとに戻して、まな板の真ん中に置く
    ///
    /// cut・add の item は見ない（サーバーやキーは今 "carrot" と送るので、まな板の上の野菜に何でも効くようにした）。
    /// 二つに切った版の GLB は、半分が 2 つ左右に並んで立ち、どちらも切り口がモデルの +Z を向いている（8 種類とも。11-30 に確かめた）。
    /// </summary>
    public class BoardVegetableView : MonoBehaviour
    {
        /// <summary>野菜の名前と、丸ごと版・二つに切った版のモデル</summary>
        [Serializable]
        public struct VegetableModels
        {
            public string item;
            public GameObject whole;
            public GameObject halves;
            [Tooltip("丸ごと版を横に寝かせる（長い野菜。モデルは立った向きで入っている）")]
            public bool lieDown;
            [Tooltip("この野菜だけの大きさの倍率（0 なら 1）。代わりのモデルを使う野菜を、おもちゃの大きさに合わせる（レタス＝白菜のモデル）")]
            public float scale;
        }

        [SerializeField] EventRouter router;
        [SerializeField] PanView pan;
        [SerializeField] VegetableModels[] models = new VegetableModels[0];
        [Tooltip("はじめにまな板に出しておく野菜（空なら、position が届くまで出さない）")]
        [SerializeField] string startItem = "pepper";
        [Tooltip("モデルの大きさ（1 = 本物の野菜の大きさ）。コンロの野菜（StoveItemsView）と同じにする")]
        [SerializeField] float modelScale = 0.5f;
        [Tooltip("割れて開くまでの秒数")]
        [SerializeField] float openSeconds = 0.35f;
        [Tooltip("開いた半分どうしのすき間（m。大きさの倍率をかける前）")]
        [SerializeField] float openGap = 0.02f;
        [Tooltip("位置に追いつく速さ（大きいほど速い）")]
        [SerializeField] float followSpeed = 10f;
        [Tooltip("フライパン・皿へ飛ばすとき、次の物が飛ぶまでの秒数")]
        [SerializeField] float secondsBetweenPieces = 0.12f;

        [Header("包丁を当てた向きで切る")]
        [Tooltip("その場でメッシュを切る野菜。ここにない野菜は、二つに切った版で割る（決まった向きでしか割れない）。" +
                 "切り口のきれいさは docs/検証_メッシュ切断.md の 10.4（なすは片方の切り口がふさがらない）")]
        [SerializeField] string[] freeCutItems = { "carrot", "pepper", "onion", "napa_cabbage", "lettuce", "broccoli", "corn", "eggplant", "chili" };
        [Tooltip("包丁の位置を、何秒まで覚えておくか（KnifeView が見えなくなって消すまでと同じ）")]
        [SerializeField] float knifeMemorySeconds = 3f;
        [Tooltip("刃が野菜のふちから、これだけ（m）外れていても「当たっている」とする")]
        [SerializeField] float knifeTouchMargin = 0.01f;
        [Tooltip("切ったあと、2 つをそれぞれ刃と直角の向きに離す距離（m）")]
        [SerializeField] float sliceOpenDistance = 0.012f;
        [Tooltip("刃の線が真ん中からずれているとき、どこまでずらして切るか（野菜の半径の何倍。はしを細く切りすぎないように）")]
        [SerializeField] float maxCutOffsetRatio = 0.35f;
        [Tooltip("まな板の上のかけらが、これより多くなったら、もう切らない（細かくしすぎると重くなる）")]
        [SerializeField] int maxPieces = 16;
        [Tooltip("振り下ろし（swing）で切ってから、この秒数のあいだに来た cut（おもちゃが割れた）は、同じ 1 回とみなして切らない")]
        [SerializeField] float sameCutSeconds = 4f;

        Transform wholeRoot;                              // 丸ごと（まな板の上の位置・向きで動く入れ物）
        readonly List<Transform> halves = new List<Transform>(); // 割れた半分（それぞれ、底の真ん中が原点の入れ物）
        readonly List<Transform> flying = new List<Transform>(); // フライパン・皿へ行った物（リセットで消す）
        string item;
        bool isCut;
        float openProgress = 1;
        Vector3 targetPosition;
        float targetYaw;

        // 包丁（最後に届いた刃の線。まな板の上の世界の位置）
        Vector3 bladeTip, bladeGrip;
        float knifeSeenAt = -999;
        bool knifeKnown;
        int cutVersion;        // 出し直す・リセットするたびに増やす（切っている途中で野菜が変わったら、切った結果を捨てる）
        int slicingCount;      // 別スレッドで切っている途中の数
        float swingCutAt = -999; // 振り下ろしで切った時刻（そのあと来た cut を、同じ 1 回として数えないため）
        readonly Dictionary<string, Material> capMaterials = new Dictionary<string, Material>();

        // 半分ごとの、開く前（立って、切り口を合わせた）と、開いたあと（寝て、切り口が上）の位置・向き（まな板の上の野菜の入れ物の中）
        readonly List<Pose> closedPoses = new List<Pose>();
        readonly List<Pose> openPoses = new List<Pose>();

        /// <summary>まな板の上の野菜の名前（出ていなければ null）</summary>
        public string Item => item;
        /// <summary>切ったか</summary>
        public bool IsCut => isCut;
        /// <summary>まな板の上に残っている半分（テスト用）</summary>
        public IReadOnlyList<Transform> Halves => halves;
        /// <summary>まな板の上の野菜の入れ物（テスト用）</summary>
        public Transform Root => wholeRoot;
        /// <summary>割れた半分・かけらが、開いている（離れている）途中か（テスト用）</summary>
        public bool IsOpening => openProgress < 1;
        /// <summary>別スレッドで切っている途中か（テスト用）</summary>
        public bool IsSlicing => slicingCount > 0;
        /// <summary>最後に切った刃の向き（まな板の上の水平な向き。決まった向きで割ったときは null。テスト用）</summary>
        public Vector3? LastCutDirection { get; private set; }
        /// <summary>最後に、その場でメッシュを切ったか（false なら二つに切った版の GLB で割った。テスト用）</summary>
        public bool LastCutWasFree { get; private set; }

        void Awake()
        {
            wholeRoot = new GameObject("OnBoard").transform;
            wholeRoot.SetParent(transform, false);
            targetPosition = KitchenLayout.BoardCenter;
            wholeRoot.position = targetPosition;
        }

        bool sharedItems;

        void Start()
        {
            if (!sharedItems && !string.IsNullOrEmpty(startItem)) Show(startItem);
        }

        void OnEnable()
        {
            router.OnItems += HandleItems;
            router.OnPosition += HandlePosition;
            router.OnCut += HandleCut;
            router.OnAdd += HandleAdd;
            router.OnReset += HandleReset;
            router.OnSwing += HandleSwing;
        }

        void OnDisable()
        {
            router.OnItems -= HandleItems;
            router.OnPosition -= HandlePosition;
            router.OnCut -= HandleCut;
            router.OnAdd -= HandleAdd;
            router.OnReset -= HandleReset;
            router.OnSwing -= HandleSwing;
        }

        void OnDestroy()
        {
            foreach (var material in capMaterials.Values) if (material != null) Destroy(material);
        }

        // ---------------- イベント ----------------

        void HandleItems(ScreenEvent e)
        {
            if (e.Zone != StoveItemsView.SharedZone || e.Device != "server") return;
            sharedItems = true;
            if (item == null) return;
            // 台全体は StoveItemsView が担当。起動時の野菜や直前の単体表示を残さない。
            Clear(false);
            item = null;
            isCut = false;
            goneAt = -1;
        }

        void HandlePosition(ScreenEvent e)
        {
            if (e.Item == "knife")
            {
                RememberKnife(e);
                return;
            }
            if (e.Item == null || Find(e.Item) == null) return;
            if (e.Visible == false)
            {
                // センターのカメラに見えなくなった（まな板・空いている所から、コンロのほうなどへ動かした）：少し待って、丸ごとを消す。
                // 前は残したままで、コンロのカメラが出す同じ野菜と 2 つになった（12-15）。手で一瞬かくれただけなら、待つあいだにまた見える
                if (e.Item == item) goneAt = Time.time;
                return;
            }
            goneAt = -1;
            bool changed = e.Item != item || wholeRoot.childCount == 0;
            if ((changed || !isCut) && e.X != null && e.Y != null)
            {
                targetPosition = KitchenLayout.BoardToWorld(e.X.Value, e.Y.Value);
                // まな板の外（マウスのテストで動かしたとき）は、その下の物の上にのせる（12-07。前はまな板の高さのまま浮いた）
                targetPosition.y = KitchenLayout.ToWorld(0, 0, KitchenLayout.StoveSurfaceZ(targetPosition.x * 1000, targetPosition.z * 1000)).y;
            }
            if (changed)
            {
                Show(e.Item); // ちがう野菜がのった → 切り直し（届いた位置に出す）
            }
            if (isCut) return; // 切ったあとは、半分をその場に残す
            if (e.Rotation != null) targetYaw = -e.Rotation.Value; // カメラの角度は左回り、Unity の Y 回転は右回り
        }

        void HandleCut(ScreenEvent e)
        {
            if (item == null) return;
            // 振り下ろしで切った直後に、おもちゃが割れて cut が来た：同じ 1 回なので、もう切らない（画面だけ 2 回切れないように）。
            // 振り下ろしをカメラが見のがしたとき（ゆっくり押して割った など）は、ここで切る
            if (Time.time - swingCutAt <= sameCutSeconds)
            {
                swingCutAt = -999; // 次の cut（もう一度割った）は数える
                return;
            }
            if (IsSlicing) return;
            if (isCut)
            {
                CutPiecesAlongKnife(); // 切ったあと：包丁を当てていたかけらを、また切る（当てていなければ何もしない）
                return;
            }
            // 直前に包丁を当てていたら、その刃の線で。当てていなければ（キー・カメラが包丁を見ていない）決まった向きで
            if (KnifeTouching(out Vector3 direction, out Vector3 linePoint)) CutAlong(direction, linePoint);
            else
            {
                LastCutDirection = null;
                CutInHalf();
            }
        }

        /// <summary>包丁を振り下ろした：刃が野菜（切ったあとなら、かけら）に当たっていれば、その刃の線で切る</summary>
        void HandleSwing(ScreenEvent e)
        {
            if (item == null || IsSlicing) return;
            if (isCut)
            {
                if (CutPiecesAlongKnife()) swingCutAt = Time.time;
                return;
            }
            if (KnifeTouching(out Vector3 direction, out Vector3 linePoint))
            {
                CutAlong(direction, linePoint);
                swingCutAt = Time.time;
            }
        }

        /// <summary>包丁の刃の線を覚える（tip = 刃先、grip = 柄。まな板の上の 0〜1）</summary>
        void RememberKnife(ScreenEvent e)
        {
            if (e.Visible == false)
            {
                knifeKnown = false;
                return;
            }
            if (e.Tip == null || e.Grip == null || e.Tip.Length < 2 || e.Grip.Length < 2) return;
            bladeTip = KitchenLayout.BoardToWorld(e.Tip[0], e.Tip[1]);
            bladeGrip = KitchenLayout.BoardToWorld(e.Grip[0], e.Grip[1]);
            knifeSeenAt = Time.time;
            knifeKnown = true;
        }

        /// <summary>
        /// 包丁の刃の線が、今まな板の上の野菜に当たっているか（上から見て、刃の線分と野菜の真ん中の近さで決める）。
        /// 当たっていれば、刃の向き（水平）と、刃の線の上の 1 点を返す
        /// </summary>
        public bool KnifeTouching(out Vector3 direction, out Vector3 linePoint)
        {
            direction = Vector3.zero;
            linePoint = Vector3.zero;
            if (wholeRoot.childCount == 0) return false;
            return BladeTouches(Footprint(), out direction, out linePoint);
        }

        /// <summary>覚えている包丁の刃の線分が、上から見て footprint（世界の箱）に当たっているか</summary>
        bool BladeTouches(Bounds footprint, out Vector3 direction, out Vector3 linePoint)
        {
            direction = Vector3.zero;
            linePoint = Vector3.zero;
            if (!knifeKnown || Time.time - knifeSeenAt > knifeMemorySeconds) return false;
            Vector3 a = Flat(bladeTip), b = Flat(bladeGrip);
            Vector3 along = b - a;
            if (along.sqrMagnitude < 1e-8f) return false;
            Vector3 center = Flat(footprint.center);
            float radius = Mathf.Max(footprint.extents.x, footprint.extents.z);
            float t = Mathf.Clamp01(Vector3.Dot(center - a, along) / along.sqrMagnitude);
            Vector3 closest = a + along * t; // 刃の線分の上で、野菜の真ん中にいちばん近い点
            if (Vector3.Distance(closest, center) > radius + knifeTouchMargin) return false;
            direction = (a - b).normalized;
            linePoint = a + along * Vector3.Dot(center - a, along) / along.sqrMagnitude; // 刃の線（のばした直線）の上の点
            return true;
        }

        static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        /// <summary>まな板の上の丸ごとの野菜を囲む箱（世界の位置）</summary>
        Bounds Footprint()
        {
            var renderers = wholeRoot.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(wholeRoot.position, Vector3.zero);
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        StoveItemsView stoveItems;

        /// <summary>コンロのカメラが今動いているか（12-15。add はたまにしか来ないので、なければ毎回さがす）</summary>
        bool StoveCameraWatching()
        {
            if (stoveItems == null) stoveItems = FindAnyObjectByType<StoveItemsView>();
            return stoveItems != null && stoveItems.CameraWatchingStove;
        }

        void HandleAdd(ScreenEvent e)
        {
            if (item == null || pan == null) return;
            bool toPlate = e.Zone == "plate";
            // コンロのカメラが動いていれば、コンロの上の物はそのカメラが本物の場所に出す（StoveItemsView）。
            // ここでも飛ばすと、同じ野菜が 2 つになった（12-15 ユーザー）ので、まな板の物を消すだけにする
            if (!toPlate && StoveCameraWatching())
            {
                Clear(false);
                return;
            }
            var pieces = new List<Transform>();
            if (isCut)
            {
                pieces.AddRange(halves);
                halves.Clear();
            }
            else if (wholeRoot.childCount > 0)
            {
                // 丸ごとを飛ばす：入れ物ごと飛ばすと、次に出すときに困るので、中身だけ取り出す
                var whole = wholeRoot.GetChild(0);
                var carrier = new GameObject($"{item} whole").transform;
                carrier.SetParent(transform, false);
                carrier.SetPositionAndRotation(wholeRoot.position, wholeRoot.rotation);
                carrier.localScale = wholeRoot.localScale;
                whole.SetParent(carrier, true);
                AddCookedBody(carrier, wholeDoneness);
                pieces.Add(carrier);
            }

            // フライパンでは、手前から奥へ、すき間をあけて並べる（ばらばらの所に落とすと、半分どうしが重なってしまう）
            var depths = new List<float>();
            float total = 0;
            foreach (var piece in pieces)
            {
                float depth = LocalBounds(piece).size.z * piece.lossyScale.z;
                depths.Add(depth);
                total += depth;
            }
            const float panGap = 0.008f;
            total += panGap * Mathf.Max(0, pieces.Count - 1);
            float z = -total / 2;

            for (int i = 0; i < pieces.Count; i++)
            {
                pieces[i].SetParent(transform, true);
                flying.Add(pieces[i]);
                float center = z + depths[i] / 2;
                z += depths[i] + panGap;
                if (toPlate) pan.PutOnPlate(pieces[i].gameObject, i * secondsBetweenPieces, slot: i);
                else pan.Receive(pieces[i].gameObject, i * secondsBetweenPieces, new Vector2(0, center));
            }
        }

        /// <summary>
        /// 今まな板にある、切ったかけらを、消さずに「ばらばらの物」（重さで動く・マウスでつまめる）として残す（2026-12-07）。
        /// マウスのテストで、別の野菜をまな板にのせるときに使う（ちがう野菜がのると、ふつうは前のかけらを消して切り直すので）。
        /// 残したかけらは、リセットで消す
        /// </summary>
        public void ReleasePieces()
        {
            foreach (var half in halves)
            {
                if (half == null) continue;
                half.SetParent(transform, true); // まな板の野菜の入れ物から出す（次の野菜を出すときに、いっしょに消されないように）
                if (half.TryGetComponent(out Rigidbody body))
                {
                    body.isKinematic = false;
                    body.useGravity = true;
                    body.WakeUp();
                }
                flying.Add(half);
            }
            halves.Clear();
        }

        /// <summary>
        /// まな板の丸ごとの野菜を消す（マウスのテストで、まな板の外へ持っていって、ふつうの動かせる野菜に変えたとき。2026-12-07）。
        /// 切ったかけらは、消さずに残す。同じ野菜の position がまた届けば、また出る
        /// </summary>
        public void RemoveWhole()
        {
            if (isCut) return;
            foreach (Transform child in wholeRoot) DestroyPiece(child);
            wholeRoot.DetachChildren();
            wholeDoneness = 0;
        }

        /// <summary>まな板で切ったかけら（まな板の上・フライパン・皿・残したかけら）を 1 つ消す（マウスのテストで「減らす」。12-07）。消せたら true</summary>
        public bool RemovePiece(Transform piece)
        {
            if (piece == null) return false;
            int index = halves.IndexOf(piece);
            if (index >= 0)
            {
                halves.RemoveAt(index);
                if (index < closedPoses.Count) closedPoses.RemoveAt(index);
                if (index < openPoses.Count) openPoses.RemoveAt(index);
            }
            else if (!flying.Remove(piece)) return false;
            DestroyPiece(piece);
            return true;
        }

        /// <summary>まな板で切ったかけらを、新しいほうから 1 つ消す。なければ false</summary>
        public bool RemoveLastPiece()
        {
            for (int i = flying.Count - 1; i >= 0; i--)
                if (flying[i] != null) return RemovePiece(flying[i]);
            for (int i = halves.Count - 1; i >= 0; i--)
                if (halves[i] != null) return RemovePiece(halves[i]);
            return false;
        }

        void HandleReset(ScreenEvent e)
        {
            targetPosition = KitchenLayout.BoardCenter;
            targetYaw = 0;
            goneAt = -1;
            if (item != null) Show(item, clearAll: true);
        }

        // ---------------- 野菜を切る画面（CuttingStageView・2026-12-08）に貸す ----------------

        /// <summary>丸ごと版のモデルがある野菜の名前（models の順）</summary>
        public List<string> WholeModelItems()
        {
            var names = new List<string>();
            foreach (var entry in models)
            {
                if (entry.whole != null && !names.Contains(entry.item)) names.Add(entry.item);
            }
            return names;
        }

        /// <summary>その野菜の丸ごと版のモデル（なければ false）。lieDown は、横に寝かせる長い野菜</summary>
        public bool TryGetWholeModel(string name, out GameObject whole, out bool lieDown)
        {
            var found = Find(name);
            whole = found?.whole;
            lieDown = found?.lieDown ?? false;
            return whole != null;
        }

        /// <summary>その野菜の切り口の色で、メッシュを切る仕組み（まな板で切るのと同じ）</summary>
        public ModelSlicer SlicerOf(string name) => SlicerFor(name);

        // ---------------- 出す・割る ----------------

        VegetableModels? Find(string name)
        {
            foreach (var entry in models)
            {
                if (entry.item == name && entry.whole != null) return entry;
            }
            return null;
        }

        /// <summary>丸ごとの 1 つを、まな板の上に出す（まな板の上の前のものは消す。フライパン・皿へ行った物は、clearAll のときだけ消す）</summary>
        void Show(string name, bool clearAll = false)
        {
            var found = Find(name);
            if (found == null) return;
            Clear(clearAll);
            item = name;
            isCut = false;
            openProgress = 1;

            wholeRoot.localScale = Vector3.one * modelScale * (found.Value.scale > 0 ? found.Value.scale : 1);
            wholeRoot.position = targetPosition;
            wholeRoot.rotation = Quaternion.Euler(0, targetYaw, 0);
            var whole = Instantiate(found.Value.whole, wholeRoot, false).transform;
            whole.name = found.Value.whole.name;
            whole.gameObject.SetActive(true);
            if (found.Value.lieDown) whole.localRotation = Quaternion.Euler(0, 0, -90) * whole.localRotation;
            PutBottomOnOrigin(whole, wholeRoot);

            // 丸ごとの焼け具合（新しく出した野菜は生。焼いた野菜をのせたときは SetWholeDoneness で入れる）
            wholeDoneness = 0;
            if (wholeCookable == null && !wholeRoot.TryGetComponent(out wholeCookable)) wholeCookable = wholeRoot.gameObject.AddComponent<CookablePiece>();
            wholeCookable.Measure();
            wholeCookable.Uncook();
        }

        // ---------------- 焼け具合を引きつぐ（2026-12-07） ----------------
        // ユーザー「せっかくフライパンで焦がしたのに、フライパンから出したらリセットされる」「焼いたあと切れるように」：
        // 焼いた野菜をまな板にのせたら、その焼け具合のまま出し、切ったかけらにも引きつぐ

        CookablePiece wholeCookable;
        float wholeDoneness;

        /// <summary>まな板の丸ごとの野菜の焼け具合（0 = 生）</summary>
        public float WholeDoneness => wholeDoneness;

        /// <summary>まな板の丸ごとの野菜を、この焼け具合にする（焼いた野菜をのせたとき）。切ったかけらにも引きつぐ</summary>
        public void SetWholeDoneness(float doneness)
        {
            wholeDoneness = Mathf.Max(0, doneness);
            if (isCut || wholeCookable == null) return;
            wholeCookable.Measure();
            wholeCookable.SetDoneness(wholeDoneness);
        }

        /// <summary>かけらに、重さ・当たり判定を付けて、焼け具合を入れる</summary>
        static void AddCookedBody(Transform holder, float doneness)
        {
            AddBody(holder);
            if (doneness > 0 && holder.TryGetComponent(out CookablePiece cookable)) cookable.SetDoneness(doneness);
        }

        /// <summary>まな板の上の物を消す。all なら、フライパン・皿へ行った物も消す</summary>
        void Clear(bool all)
        {
            cutVersion++; // 切っている途中なら、その結果は捨てる
            slicingCount = 0;
            foreach (Transform child in wholeRoot) DestroyPiece(child);
            wholeRoot.DetachChildren();
            foreach (var half in halves) DestroyPiece(half);
            halves.Clear();
            if (all)
            {
                foreach (var piece in flying) DestroyPiece(piece);
                flying.Clear();
            }
            closedPoses.Clear();
            openPoses.Clear();
        }

        /// <summary>物を消す。その場で切った物は、切って作った Mesh もいっしょに消す（メモリが増えないように）</summary>
        static void DestroyPiece(Transform piece)
        {
            if (piece == null) return;
            var owner = piece.GetComponent<SliceModel>();
            if (owner != null) owner.DestroyWithMeshes();
            else Destroy(piece.gameObject);
        }

        /// <summary>刃の線で切る。その場で切れる野菜はメッシュを切り、ほかは二つに切った版で割る</summary>
        void CutAlong(Vector3 direction, Vector3 linePoint)
        {
            var found = Find(item);
            if (found == null) return;
            LastCutDirection = direction;
            if (Array.IndexOf(freeCutItems, item) >= 0 && wholeRoot.childCount > 0)
            {
                StartCoroutine(SliceAlong(direction, linePoint));
                return;
            }
            // 二つに切った版：割れ目は入れ物の X の向き。丸い野菜は、入れ物を刃の向きに回してから割る（長い野菜は回すと向きが変わって見えるので回さない）
            if (!found.Value.lieDown) TurnSplitToward(direction);
            CutInHalf();
        }

        /// <summary>入れ物の X（二つに切った版の割れ目の向き）を、刃の向きにそろえる（今の向きから近いほうへ。180 度ちがいは同じ）</summary>
        void TurnSplitToward(Vector3 direction)
        {
            float yaw = Mathf.Atan2(-direction.z, direction.x) * Mathf.Rad2Deg;
            float current = wholeRoot.eulerAngles.y;
            if (Mathf.Abs(Mathf.DeltaAngle(current, yaw + 180)) < Mathf.Abs(Mathf.DeltaAngle(current, yaw))) yaw += 180;
            wholeRoot.rotation = Quaternion.Euler(0, yaw, 0);
            targetYaw = yaw;
        }

        /// <summary>
        /// その場でメッシュを切る（刃の線をふくむ、まっすぐ立った平面で）。切り終わるまでフレームを止めないように、別スレッドで計算する。
        /// 切り終わったら丸ごとを消し、2 つを刃と直角の向きに少し離す。切れなかったら（平面が野菜を通らない など）、二つに切った版で割る
        /// </summary>
        IEnumerator SliceAlong(Vector3 direction, Vector3 linePoint)
        {
            isCut = true;
            slicingCount++;
            int version = cutVersion;
            string slicedItem = item;

            // 丸ごとの写しを切る（切っている途中で野菜が出し直されても、写しは消えないので、計算がこわれない）。写しは見せない
            Transform whole = wholeRoot.GetChild(0);
            var copy = Instantiate(whole.gameObject, transform, true);
            copy.name = whole.name + " (slice)";
            foreach (var r in copy.GetComponentsInChildren<Renderer>()) r.enabled = false;

            Bounds footprint = Footprint();
            Vector3 normal = Vector3.Cross(Vector3.up, direction).normalized; // 刃と直角・水平
            float radius = Mathf.Max(footprint.extents.x, footprint.extents.z);
            float offset = Mathf.Clamp(Vector3.Dot(normal, Flat(linePoint) - Flat(footprint.center)), -radius * maxCutOffsetRatio, radius * maxCutOffsetRatio);
            var plane = new SlicePlane(footprint.center + normal * offset, normal);

            ModelSliceResult result = null;
            yield return SlicerFor(slicedItem).SliceThreaded(copy, plane, r => result = r);

            if (version != cutVersion)
            {
                // 途中で出し直した・リセットした：結果は捨てる
                if (result != null)
                {
                    DestroyPiece(result.UpperModel.transform);
                    DestroyPiece(result.LowerModel.transform);
                }
                else if (copy != null) Destroy(copy);
                yield break;
            }
            slicingCount--;
            if (result == null)
            {
                if (copy != null) Destroy(copy);
                isCut = false;
                var found = Find(item);
                if (found != null && !found.Value.lieDown) TurnSplitToward(direction);
                CutInHalf();
                yield break;
            }

            float floorY = BoardTop; // まな板の上面
            foreach (Transform child in wholeRoot) Destroy(child.gameObject);
            wholeRoot.DetachChildren();
            LastCutWasFree = true;
            var pieces = new[] { (result.UpperModel.transform, 1f), (result.LowerModel.transform, -1f) };
            foreach (var (piece, side) in pieces)
            {
                piece.SetParent(wholeRoot, true);
                AddCookedBody(piece, wholeDoneness);
                halves.Add(piece);
                closedPoses.Add(new Pose(piece.localPosition, piece.localRotation));
                openPoses.Add(OpenPoseAfterSlice(piece, normal * side, direction, plane.Point, floorY));
            }
            openProgress = 0;
            ApplyOpen(0);
        }

        /// <summary>
        /// その場で切った半分の、開いたあとの位置・向き（wholeRoot の中）。
        /// 外側へ 90 度倒すと低く（平らに）なる半分（ピーマン・縦に切ったにんじん など）は、倒して切り口を上に向ける。
        /// 倒すと立ってしまう半分（輪切りの向きに切ったにんじん など）は、倒さずに外側へ少し離すだけ。
        /// どちらも、底をまな板にのせ、切り口の側が切った所から sliceOpenDistance だけ離れるように置く
        /// </summary>
        Pose OpenPoseAfterSlice(Transform piece, Vector3 outward, Vector3 bladeDirection, Vector3 planePoint, float floorY)
        {
            Vector3 startPosition = piece.position;
            Quaternion startRotation = piece.rotation;
            // 形の頂点で測る（囲む箱で測ると、ななめに切ったときに大きく出て、離れすぎる）
            var points = SamplePoints(piece);
            Vector2 standingY = Extent(points, piece.localToWorldMatrix, Vector3.up);

            // 外側へ倒す回し方（上が外側へ行く向き）。倒すときは、今の形の真ん中のまわりに回す
            Quaternion tilt = Quaternion.AngleAxis(90, bladeDirection);
            if (Vector3.Dot(tilt * Vector3.up, outward) < 0) tilt = Quaternion.AngleAxis(-90, bladeDirection);
            Vector3 pivot = piece.localToWorldMatrix.MultiplyPoint3x4(Center(points));
            piece.SetPositionAndRotation(pivot + tilt * (startPosition - pivot), tilt * startRotation);
            Vector2 lyingY = Extent(points, piece.localToWorldMatrix, Vector3.up);
            if (lyingY.y - lyingY.x > (standingY.y - standingY.x) * 0.85f)
            {
                piece.SetPositionAndRotation(startPosition, startRotation); // 倒しても平らにならない：倒さない
                lyingY = standingY;
            }

            // 底をまな板に、切り口の側（いちばん内側）を切った所から sliceOpenDistance 外へ
            Vector2 across = Extent(points, piece.localToWorldMatrix, outward);
            float inner = across.x - Vector3.Dot(planePoint, outward);
            piece.position += Vector3.up * (floorY - lyingY.x) + outward * (sliceOpenDistance - inner);
            var open = new Pose(piece.localPosition, piece.localRotation);
            piece.SetPositionAndRotation(startPosition, startRotation);
            return open;
        }

        /// <summary>形の頂点（piece の座標）。多すぎるときは間引く（測るのに使うだけなので、2 万点まで）</summary>
        static List<Vector3> SamplePoints(Transform piece)
        {
            var points = new List<Vector3>();
            foreach (var filter in piece.GetComponentsInChildren<MeshFilter>())
            {
                if (filter.sharedMesh == null) continue;
                Vector3[] vertices = filter.sharedMesh.vertices;
                Matrix4x4 toPiece = piece.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                int step = Mathf.Max(1, vertices.Length / 20000);
                for (int i = 0; i < vertices.Length; i += step) points.Add(toPiece.MultiplyPoint3x4(vertices[i]));
            }
            return points;
        }

        static Vector3 Center(List<Vector3> points)
        {
            if (points.Count == 0) return Vector3.zero;
            Vector3 min = points[0], max = points[0];
            foreach (var p in points) { min = Vector3.Min(min, p); max = Vector3.Max(max, p); }
            return (min + max) / 2;
        }

        /// <summary>頂点を世界に置いたときの、axis の向きのいちばん小さい値と大きい値</summary>
        static Vector2 Extent(List<Vector3> points, Matrix4x4 toWorld, Vector3 axis)
        {
            float min = float.MaxValue, max = float.MinValue;
            foreach (var p in points)
            {
                float d = Vector3.Dot(toWorld.MultiplyPoint3x4(p), axis);
                if (d < min) min = d;
                if (d > max) max = d;
            }
            return points.Count == 0 ? Vector2.zero : new Vector2(min, max);
        }

        static float BoardTop => KitchenLayout.BoardCenter.y;

        /// <summary>形を囲む箱（世界の位置）。包丁が当たっているかを見るのに使う</summary>
        static Bounds WorldBounds(Transform shape)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return new Bounds(shape.position, Vector3.zero);
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        /// <summary>切ったあと：包丁の刃が当たっているかけらを、全部その刃の線で切る。切りはじめたら true</summary>
        bool CutPiecesAlongKnife()
        {
            if (halves.Count >= maxPieces) return false;
            var targets = new List<(Transform piece, Vector3 direction, Vector3 linePoint)>();
            foreach (var piece in halves)
            {
                if (piece == null || piece.parent != wholeRoot) continue; // 飛んでいった
                if (BladeTouches(WorldBounds(piece), out Vector3 direction, out Vector3 linePoint)) targets.Add((piece, direction, linePoint));
            }
            if (targets.Count == 0) return false;
            ApplyOpen(1); // 開いている途中なら、開き終わった所から切る
            openProgress = 1;
            foreach (var (piece, direction, linePoint) in targets)
            {
                if (halves.Count + 1 > maxPieces) break;
                LastCutDirection = direction;
                StartCoroutine(SlicePiece(piece, direction, linePoint));
            }
            return true;
        }

        /// <summary>
        /// かけら 1 つを、刃の向きで切る（位置は刃の線から、かけらの真ん中へ寄せる。1 回目と同じ）。切れたら、かけらを 2 つに入れかえて、刃と直角の向きに少し離す
        /// （倒すと平らになるときは倒す）。刃の線がかけらを通らなければ、何もしない
        /// </summary>
        IEnumerator SlicePiece(Transform piece, Vector3 direction, Vector3 linePoint)
        {
            slicingCount++;
            int version = cutVersion;
            // 写しを切る（切っている途中で消されても、計算がこわれないように）。写しは見せない
            var copy = Instantiate(piece.gameObject, transform, true);
            copy.name = piece.name + " (slice)";
            foreach (var r in copy.GetComponentsInChildren<Renderer>()) r.enabled = false;
            foreach (var c in copy.GetComponentsInChildren<Collider>()) Destroy(c);
            var body = copy.GetComponent<Rigidbody>();
            if (body != null) Destroy(body);

            // 刃の向きのまま、かけらの真ん中寄りを通るようにする（刃の線そのままだと、カメラの包丁の位置が少しずれただけで空振りする）
            Vector3 normal = Vector3.Cross(Vector3.up, direction).normalized;
            Bounds bounds = WorldBounds(piece);
            float radius = Mathf.Max(bounds.extents.x, bounds.extents.z);
            float offset = Mathf.Clamp(Vector3.Dot(normal, Flat(linePoint) - Flat(bounds.center)), -radius * maxCutOffsetRatio, radius * maxCutOffsetRatio);
            var plane = new SlicePlane(bounds.center + normal * offset, normal);
            ModelSliceResult result = null;
            yield return SlicerFor(item).SliceThreaded(copy, plane, r => result = r);

            if (version != cutVersion || piece == null || piece.parent != wholeRoot)
            {
                // 途中で出し直した・リセットした・フライパンへ行った：結果は捨てる
                if (version == cutVersion) slicingCount--;
                if (result != null)
                {
                    DestroyPiece(result.UpperModel.transform);
                    DestroyPiece(result.LowerModel.transform);
                }
                else if (copy != null) Destroy(copy);
                yield break;
            }
            slicingCount--;
            if (result == null)
            {
                if (copy != null) Destroy(copy); // 刃の線がかけらを通らなかった
                yield break;
            }

            // 切らずに引き継いだ部品の Mesh は、元のかけらの持ち物。新しいかけらにうつしてから、元のかけらを消す
            var oldOwner = piece.GetComponent<SliceModel>();
            foreach (var side in new[] { result.UpperModel, result.LowerModel })
            {
                var owner = side.GetComponent<SliceModel>();
                foreach (var filter in side.GetComponentsInChildren<MeshFilter>())
                {
                    if (oldOwner != null && oldOwner.Owns(filter.sharedMesh))
                    {
                        oldOwner.Disown(filter.sharedMesh);
                        owner.Own(filter.sharedMesh);
                    }
                }
            }

            ApplyOpen(1);
            int index = halves.IndexOf(piece);
            // ほかのかけらは、今の所から動かさない
            for (int i = 0; i < halves.Count && i < openPoses.Count; i++) closedPoses[i] = openPoses[i];
            if (index >= 0)
            {
                halves.RemoveAt(index);
                closedPoses.RemoveAt(index);
                openPoses.RemoveAt(index);
            }
            float pieceDoneness = piece.TryGetComponent(out CookablePiece cookedPiece) ? cookedPiece.Doneness : wholeDoneness; // また切るかけらの焼け具合
            DestroyPiece(piece);

            foreach (var (side, sign) in new[] { (result.UpperModel.transform, 1f), (result.LowerModel.transform, -1f) })
            {
                side.SetParent(wholeRoot, true);
                AddCookedBody(side, pieceDoneness);
                halves.Add(side);
                closedPoses.Add(new Pose(side.localPosition, side.localRotation));
                openPoses.Add(OpenPoseAfterSlice(side, normal * sign, direction, plane.Point, BoardTop));
            }
            openProgress = 0;
            ApplyOpen(0);
        }

        /// <summary>野菜ごとの切り口の色で切る仕組み（切り口のマテリアルは野菜ごとにちがう）</summary>
        ModelSlicer SlicerFor(string name)
        {
            if (!capMaterials.TryGetValue(name, out Material cap))
            {
                cap = SliceCapMaterial.Create(CapColor(name));
                cap.name = $"SliceCap {name}";
                capMaterials[name] = cap;
            }
            return new ModelSlicer(new OwnMeshSlicer(), cap) { Gap = 0 };
        }

        /// <summary>切り口の色（中身の色）</summary>
        static Color CapColor(string name)
        {
            switch (name)
            {
                case "carrot": return new Color(1.0f, 0.55f, 0.18f);
                case "pepper": return new Color(0.78f, 0.9f, 0.55f);
                case "onion": return new Color(0.96f, 0.94f, 0.86f);
                case "napa_cabbage":
                case "lettuce": return new Color(0.9f, 0.95f, 0.75f);
                case "broccoli": return new Color(0.78f, 0.86f, 0.55f);
                case "corn": return new Color(0.98f, 0.92f, 0.7f);
                case "eggplant": return new Color(0.93f, 0.9f, 0.75f);
                case "chili": return new Color(0.95f, 0.75f, 0.55f);
                default: return SliceCapMaterial.DefaultColor;
            }
        }

        /// <summary>
        /// 二つに割る。丸ごとを消して、二つに切った版の半分を出す。
        /// 半分は、はじめは立って切り口を合わせた向き（丸ごとに近い見え方）で、openSeconds かけて、切り口を上にして左右に倒れる
        /// </summary>
        void CutInHalf()
        {
            var found = Find(item);
            if (found == null || found.Value.halves == null) return;
            isCut = true;
            LastCutWasFree = false;

            foreach (Transform child in wholeRoot) Destroy(child.gameObject);
            wholeRoot.DetachChildren();

            // 二つに切った版を出して、半分を 2 つ取り出す（1 つしか子のない入れ物は、たどって下りる）
            var model = Instantiate(found.Value.halves, wholeRoot, false).transform;
            model.gameObject.SetActive(true);
            Transform node = model;
            while (node.childCount == 1) node = node.GetChild(0);
            var parts = new List<Transform>();
            foreach (Transform part in node) parts.Add(part);

            // 切り口（モデルの +Z）を上へ向け、長さ（モデルの +Y）を左右（X）にそろえる向き
            Quaternion lay = Quaternion.Euler(0, 90, 0) * Quaternion.Euler(-90, 0, 0);
            float offset = 0;
            var sizes = new List<Vector3>();
            foreach (var part in parts)
            {
                // 半分ごとに入れ物を作り、寝かせた形の底の真ん中を入れ物の原点にする
                var holder = new GameObject(part.name).transform;
                holder.SetParent(wholeRoot, false);
                part.SetParent(holder, true);
                part.localPosition = Vector3.zero;
                part.localRotation = lay * part.localRotation;
                Bounds bounds = PutBottomOnOrigin(part, holder);
                sizes.Add(bounds.size / Mathf.Max(wholeRoot.lossyScale.x, 1e-5f));
                AddCookedBody(holder, wholeDoneness);
                halves.Add(holder);
            }
            Destroy(model.gameObject);

            // 開いたあと：手前と奥に並べる（2 つの間に openGap のすき間）。開く前：真ん中で、立って切り口どうしを合わせる
            float total = 0;
            foreach (var size in sizes) total += size.z;
            total += openGap * (sizes.Count - 1);
            offset = -total / 2;
            for (int i = 0; i < halves.Count; i++)
            {
                float z = offset + sizes[i].z / 2;
                offset += sizes[i].z + openGap;
                var open = new Pose(new Vector3(0, 0, z), Quaternion.identity);
                // 手前の半分は奥へ、奥の半分は手前へ、切り口を向けて立てる（X の軸のまわりに 90 度）。
                // 立てると、寝ていたときの奥行き（size.z）が高さに、厚さ（size.y）が奥行きになる。切り口どうしが真ん中（z = 0）で合うように置く
                float side = z < 0 ? 1 : -1;
                var closed = new Pose(new Vector3(0, sizes[i].z / 2, -side * sizes[i].y), Quaternion.Euler(side * 90, 0, 0));
                openPoses.Add(open);
                closedPoses.Add(closed);
            }
            openProgress = 0;
            ApplyOpen(0);
        }

        /// <summary>
        /// 重さと、形を囲む箱の当たり判定を付ける。まな板の上では動かない（isKinematic）。
        /// フライパン・皿へ飛ばすと、着いたところで重さが戻り（Flight）、底まで落ちてのる。
        /// GLB の形はとても細かいので、形どおりの当たり判定（MeshCollider）は使わない
        /// </summary>
        static void AddBody(Transform holder)
        {
            Bounds local = LocalBounds(holder);
            var box = holder.gameObject.AddComponent<BoxCollider>();
            box.center = local.center;
            box.size = local.size;
            // フライパンで焼ける（色が変わる）。2026-12-07：前は付いていなくて、フライパンに入れても焼けなかった
            if (!holder.TryGetComponent(out CookablePiece _)) holder.gameObject.AddComponent<CookablePiece>();
            var body = holder.gameObject.AddComponent<Rigidbody>();
            body.mass = 0.05f;
            body.linearDamping = 0.5f;
            body.angularDamping = 1f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            // 速く動いても、フライパンのうすい底をぬけにくくする（2026-12-07。動かないあいだ（isKinematic）も使える方式）
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
        }

        /// <summary>holder の中の形を囲む箱（holder の座標で）</summary>
        static Bounds LocalBounds(Transform holder)
        {
            var result = new Bounds();
            bool first = true;
            foreach (var filter in holder.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                Matrix4x4 toHolder = holder.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                    Vector3 p = toHolder.MultiplyPoint3x4(corner);
                    if (first) { result = new Bounds(p, Vector3.zero); first = false; }
                    else result.Encapsulate(p);
                }
            }
            return result;
        }

        /// <summary>形の底の真ん中が、holder の原点にくるようにずらす。holder の中での大きさ（世界の m）を返す</summary>
        static Bounds PutBottomOnOrigin(Transform shape, Transform holder)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return new Bounds();
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            Vector3 bottomCenter = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            shape.position += holder.position - bottomCenter;
            return bounds;
        }

        void ApplyOpen(float p)
        {
            float eased = p * p * (3 - 2 * p);
            for (int i = 0; i < halves.Count && i < openPoses.Count; i++)
            {
                if (halves[i] == null || halves[i].parent != wholeRoot) continue; // 飛んでいった
                halves[i].localPosition = Vector3.Lerp(closedPoses[i].position, openPoses[i].position, eased);
                halves[i].localRotation = Quaternion.Slerp(closedPoses[i].rotation, openPoses[i].rotation, eased);
            }
        }

        BoxCollider wholeBox;
        int wholeBoxVersion = -1;

        /// <summary>
        /// 丸ごとの野菜に、形を囲む箱の当たり判定を付ける（2026-12-07。前はなかったので、上に置いたフライパンがめりこんだ）。
        /// 位置はカメラ（マウスのテスト）が決めるので、重力では動かない（kinematic）。切ったら外す
        /// </summary>
        void UpdateWholeBody()
        {
            if (wholeBox == null)
            {
                // ?? は使わない（Unity のエディターでは、ない部品の GetComponent が本当の null を返さないことがある）
                if (!wholeRoot.TryGetComponent(out wholeBox)) wholeBox = wholeRoot.gameObject.AddComponent<BoxCollider>();
                if (!wholeRoot.TryGetComponent(out Rigidbody body)) body = wholeRoot.gameObject.AddComponent<Rigidbody>();
                body.isKinematic = true;
                body.useGravity = false;
            }
            bool on = !isCut && wholeRoot.childCount > 0;
            wholeBox.enabled = on;
            if (!on || wholeBoxVersion == cutVersion) return;
            wholeBoxVersion = cutVersion; // 野菜がかわったら、箱の大きさを測り直す
            Bounds local = LocalBounds(wholeRoot);
            wholeBox.center = local.center;
            wholeBox.size = local.size;
        }

        [Tooltip("センターのカメラに見えなくなってから、まな板の丸ごとを消すまでの秒数（12-15。切ったあとのかけらは消さない）")]
        [SerializeField] float hideAfterGoneSeconds = 0.4f;
        float goneAt = -1; // 見えなくなった時刻（見えていれば -1）

        void Update()
        {
            if (goneAt >= 0 && Time.time - goneAt >= hideAfterGoneSeconds)
            {
                goneAt = -1;
                RemoveWhole(); // 切ったあとなら何もしない（かけらはその場に残す）
            }
            UpdateWholeBody();
            if (!isCut)
            {
                float k = 1 - Mathf.Exp(-followSpeed * Time.deltaTime); // フレームの速さが変わっても同じ動きになる
                wholeRoot.position = Vector3.Lerp(wholeRoot.position, targetPosition, k);
                float yaw = Mathf.LerpAngle(wholeRoot.eulerAngles.y, targetYaw, k);
                wholeRoot.rotation = Quaternion.Euler(0, yaw, 0);
            }
            if (openProgress < 1)
            {
                openProgress = Mathf.Min(1, openProgress + Time.deltaTime / Mathf.Max(0.01f, openSeconds));
                ApplyOpen(openProgress);
            }
        }
    }
}
