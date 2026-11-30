using System;
using System.Collections.Generic;
using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// まな板の上の野菜（本番の 3D モデル）。切ると、二つに割れて、切り口を上にして左右に開く（2026-11-30）。
    ///
    /// - position（item が models にある野菜）：その野菜をまな板の上に出す。位置（0〜1）と向き（度）に合わせる
    /// - cut：二つに割る（1 回目だけ。2 回目からは見た目は変えない）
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

        Transform wholeRoot;                              // 丸ごと（まな板の上の位置・向きで動く入れ物）
        readonly List<Transform> halves = new List<Transform>(); // 割れた半分（それぞれ、底の真ん中が原点の入れ物）
        readonly List<Transform> flying = new List<Transform>(); // フライパン・皿へ行った物（リセットで消す）
        string item;
        bool isCut;
        float openProgress = 1;
        Vector3 targetPosition;
        float targetYaw;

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

        void Awake()
        {
            wholeRoot = new GameObject("OnBoard").transform;
            wholeRoot.SetParent(transform, false);
            targetPosition = KitchenLayout.BoardCenter;
            wholeRoot.position = targetPosition;
        }

        void Start()
        {
            if (!string.IsNullOrEmpty(startItem)) Show(startItem);
        }

        void OnEnable()
        {
            router.OnPosition += HandlePosition;
            router.OnCut += HandleCut;
            router.OnAdd += HandleAdd;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnPosition -= HandlePosition;
            router.OnCut -= HandleCut;
            router.OnAdd -= HandleAdd;
            router.OnReset -= HandleReset;
        }

        // ---------------- イベント ----------------

        void HandlePosition(ScreenEvent e)
        {
            if (e.Item == null || Find(e.Item) == null) return;
            if (e.Visible == false) return;
            if (e.Item != item || wholeRoot.childCount == 0)
            {
                Show(e.Item); // ちがう野菜がのった → 切り直し
            }
            if (isCut) return; // 切ったあとは、半分をその場に残す
            if (e.X != null && e.Y != null) targetPosition = KitchenLayout.BoardToWorld(e.X.Value, e.Y.Value);
            if (e.Rotation != null) targetYaw = -e.Rotation.Value; // カメラの角度は左回り、Unity の Y 回転は右回り
        }

        void HandleCut(ScreenEvent e)
        {
            if (item == null || isCut) return;
            CutInHalf();
        }

        void HandleAdd(ScreenEvent e)
        {
            if (item == null || pan == null) return;
            bool toPlate = e.Zone == "plate";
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
                AddBody(carrier);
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

        void HandleReset(ScreenEvent e)
        {
            targetPosition = KitchenLayout.BoardCenter;
            targetYaw = 0;
            if (item != null) Show(item, clearAll: true);
        }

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

            wholeRoot.localScale = Vector3.one * modelScale;
            wholeRoot.position = targetPosition;
            wholeRoot.rotation = Quaternion.Euler(0, targetYaw, 0);
            var whole = Instantiate(found.Value.whole, wholeRoot, false).transform;
            whole.name = found.Value.whole.name;
            whole.gameObject.SetActive(true);
            if (found.Value.lieDown) whole.localRotation = Quaternion.Euler(0, 0, -90) * whole.localRotation;
            PutBottomOnOrigin(whole, wholeRoot);
        }

        /// <summary>まな板の上の物を消す。all なら、フライパン・皿へ行った物も消す</summary>
        void Clear(bool all)
        {
            foreach (Transform child in wholeRoot) Destroy(child.gameObject);
            wholeRoot.DetachChildren();
            foreach (var half in halves) if (half != null) Destroy(half.gameObject);
            halves.Clear();
            if (all)
            {
                foreach (var piece in flying) if (piece != null) Destroy(piece.gameObject);
                flying.Clear();
            }
            closedPoses.Clear();
            openPoses.Clear();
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
                AddBody(holder);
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
            var body = holder.gameObject.AddComponent<Rigidbody>();
            body.mass = 0.05f;
            body.linearDamping = 0.5f;
            body.angularDamping = 1f;
            body.interpolation = RigidbodyInterpolation.Interpolate;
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

        void Update()
        {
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
