using System;
using System.Collections.Generic;
using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// カメラに見えている物（ピーマン・ブロッコリーなど）を、コンロの上に出す（試し。2026-11-24）。
    ///
    /// - items（zone: "stove"）：届いた一覧のとおりに、物を出して位置に合わせて動かす。一覧にない物はかくす
    /// - items（zone: "microwave_front"。2026-12-15）：電子レンジの前の空いている所に見えた物（電子レンジのカメラが送る）。
    ///   センターのカメラに写らない所なので、電子レンジのカメラが見る。コンロの一覧とは別に覚えておき、両方を合わせて出す
    /// - しばらく items が届かなければ、その所の物をかくす（カメラが止まったとき）
    /// - reset：全部かくす
    ///
    /// 形は、models に本番の 3D モデル（GLB）があればそれを使う（2026-11-30。Art/Models/Food の丸ごと版）。
    /// ないときは仮の形（丸と円柱を組み合わせただけ）。
    ///
    /// フライパンの中に落ちて止まった物は、物理（重さ・重力・すべる・転がる・ぶつかる）で動かす（2026-12-07。マウスのテスト用）。
    /// フライパンを動かす・振る・傾けると、中の物がすべったり転がったりする。届いた位置が動いたら（つかんで動かしたら）、物理をやめる。
    /// カメラで追跡中の野菜は PanContacts で、壁とほかの野菜に重ならないように動かす。
    /// </summary>
    public class StoveItemsView : MonoBehaviour
    {
        const string Zone = "stove";
        public const string SharedZone = "table"; // 台の左手前が原点、単位は mm
        const string MicrowaveFrontZone = "microwave_front";

        /// <summary>物の名前（items の item）と、出す 3D モデル</summary>
        [Serializable]
        public struct ItemModel
        {
            public string item;
            public GameObject model;
            [Tooltip("横に寝かせる（にんじん・なすなど、長い野菜。モデルは立った向きで入っている）")]
            public bool lieDown;
            [Tooltip("この野菜だけの大きさの倍率（0 なら 1）。代わりのモデルを使う野菜を、おもちゃの大きさに合わせる（レタス＝白菜のモデル）")]
            public float scale;
        }

        [SerializeField] EventRouter router;
        [Tooltip("物の名前ごとの 3D モデル（現実の大きさ・底の真ん中が原点）。ない物は仮の形で出す")]
        [SerializeField] ItemModel[] models = new ItemModel[0];
        [Tooltip("3D モデルの大きさ（1 = モデルのまま＝本物の野菜の大きさ）。再生中に変えても、すぐ変わる。" +
            "2026-11-30：本物の大きさだと、キッチンに対して大きすぎた（ユーザー）")]
        [SerializeField] float modelScale = 0.5f;
        [SerializeField] Material pepperMaterial;
        [SerializeField] Material broccoliMaterial;
        [SerializeField] Material stemMaterial;

        [Tooltip("仮の野菜の大きさ（1 = 本物くらい。ピーマンの直径 7 cm）")]
        [SerializeField] float itemScale = 0.7f;
        [Tooltip("目標の位置に追いつくまでの時間（秒）のめやす")]
        [SerializeField] float followSeconds = 0.06f;
        [Tooltip("これだけ items が届かなければ、全部かくす（秒）")]
        [SerializeField] float hideAfterSeconds = 1.0f;
        [Tooltip("コンロのカメラが、これだけ続けて本物のフライパンを見なければ、Unity のフライパンをかくす（秒。一瞬見失っただけで消えないように）。" +
            "12-15：0.5 秒だと、手がフライパンの上にあるあいだ（1 秒くらい）に消えて、中のにんじんが落ちてはじかれたので 3 秒に")]
        [SerializeField] float panMissSeconds = 3f;
        [Tooltip("本物のカメラの一覧から一瞬消えても、これだけは前の場所に残す（秒。12-15：にんじんが 0.1〜1 秒消えるたびに、出し直してカクカクした）")]
        [SerializeField] float keepMissingSeconds = 0.5f;

        /// <summary>items の item で、本物のフライパン（12-15。コンロのカメラが送る。野菜としては出さない）</summary>
        public const string PanItem = "pan";
        /// <summary>本物のカメラの items はサーバーを通るので、device が "server"（マウスのテストは "mouse"）</summary>
        const string CameraDevice = "server";
        float cameraStoveAt = -999;  // コンロのカメラの items が最後に届いた時刻
        float cameraPanAt = -999;    // コンロのカメラが最後に本物のフライパンを見た時刻

        /// <summary>
        /// コンロのカメラ（サーバーを通った items）が今動いているか（12-15）。動いていれば、コンロの上の物はこのカメラが出すので、
        /// まな板からフライパンへ飛ばす演出（BoardVegetableView）はしない（同じ野菜が 2 つ出たので）
        /// </summary>
        public bool CameraWatchingStove => Time.time - cameraStoveAt <= hideAfterSeconds;

        // 物の種類ごとに、作った形を取っておいて使い回す
        readonly Dictionary<string, List<Transform>> shown = new Dictionary<string, List<Transform>>();
        readonly Dictionary<Transform, Vector3> targets = new Dictionary<Transform, Vector3>();
        readonly List<Transform> modelShapes = new List<Transform>(); // 3D モデルで出した物（modelScale をかける）
        readonly Dictionary<Transform, float> footprints = new Dictionary<Transform, float>(); // 上から見た半径（m。大きさ 1 のとき）
        readonly Dictionary<Transform, float> thinFootprints = new Dictionary<Transform, float>(); // 上から見た細いほうの半径（m。大きさ 1 のとき）
        readonly Dictionary<Transform, float> fallSpeeds = new Dictionary<Transform, float>(); // 落ちている速さ（m/秒）
        const float Gravity = 9.8f;
        // 所（zone）ごとの、届いた物（種類と位置）と、届いた時刻（12-15。コンロと電子レンジの前を別のカメラが送る）
        readonly Dictionary<string, List<SeenPlace>> zoneItems = new Dictionary<string, List<SeenPlace>>();
        // 届いた向き（Unity の Y 回転。度）。向きが届いた物だけ（12-15。にんじん など）。届かない物は、今の向きのまま
        readonly Dictionary<Transform, float> yaws = new Dictionary<Transform, float>();

        /// <summary>届いた物 1 つ：種類・Unity の位置・Unity の Y 回転（度。わからなければ null）・本物のカメラから届いたか</summary>
        struct SeenPlace
        {
            public string Kind;
            public Vector3 Position;
            public float? Yaw;
            public bool FromCamera;
            public uint TrackId;
            public Vector3? PanOffset;
        }
        readonly Dictionary<Transform, uint> trackIds = new Dictionary<Transform, uint>();
        readonly Dictionary<Transform, Vector3> panOffsets = new Dictionary<Transform, Vector3>();
        readonly PanContacts contacts = new PanContacts();
        readonly Dictionary<Transform, bool> fromCamera = new Dictionary<Transform, bool>();
        readonly Dictionary<Transform, float> lastSeenTimes = new Dictionary<Transform, float>(); // 一覧に最後にあった時刻
        readonly Dictionary<string, float> zoneTimes = new Dictionary<string, float>();

        // フライパンといっしょに動く（2026-12-07）
        PanView pan;
        bool panSearched;
        readonly Dictionary<Transform, Quaternion> restRotations = new Dictionary<Transform, Quaternion>(); // 出したときの向き
        readonly Dictionary<Transform, Quaternion> uprights = new Dictionary<Transform, Quaternion>();      // はじめの、立った向き（かくしたら、もどす）
        readonly Dictionary<Transform, float> lifts = new Dictionary<Transform, float>();                  // 横になった物の、原点から形のいちばん下までの高さ（m）
        readonly Dictionary<Transform, Vector3> physicsAnchors = new Dictionary<Transform, Vector3>();  // 物理で動いている物と、物理にしたときの届いた位置
        readonly Dictionary<Transform, Vector3> rawTargets = new Dictionary<Transform, Vector3>();      // 届いた位置（フライパンをよける前）
        readonly Dictionary<Transform, bool> ignoringPan = new Dictionary<Transform, bool>();   // フライパンとぶつからないことにしているか
        Collider[] panColliders;

        /// <summary>今出ている物の数（テスト用）</summary>
        public int VisibleCount
        {
            get
            {
                int count = 0;
                foreach (var list in shown.Values)
                {
                    foreach (var item in list) if (item.gameObject.activeSelf) count++;
                }
                return count;
            }
        }

        /// <summary>今出ている、ある種類の物（テスト用）</summary>
        public List<Transform> Visible(string item)
        {
            var result = new List<Transform>();
            if (shown.TryGetValue(item, out var list))
            {
                foreach (var shape in list) if (shape.gameObject.activeSelf) result.Add(shape);
            }
            return result;
        }

        void OnEnable()
        {
            router.OnItems += HandleItems;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnItems -= HandleItems;
            router.OnReset -= HandleReset;
            if (pan != null)
            {
                pan.Shaken -= HandleShaken;
                pan.SetPresent(true);
            }
            KitchenLayout.PanPresent = true; // 次に動かすときは、フライパンがある状態から（テストどうしで残らないように）
            cameraStoveAt = cameraPanAt = -999;
            followingPan = false;
            panSeen = null;
            panCandidateCount = 0;
            panSearched = false;
        }

        /// <summary>フライパンを、はじめて使うときにさがす（ないシーンでは、物理にしない）</summary>
        void FindPan()
        {
            // 見つかるまでは、さがし直す（12-15。あとからフライパンが出てくる場合。見つからないあいだは物理にしない）
            if (panSearched && pan != null) return;
            panSearched = true;
            pan = FindAnyObjectByType<PanView>();
            if (pan != null) pan.Shaken += HandleShaken;
        }

        /// <summary>フライパンを大きく振った：中の物（物理で動いている物）を、少し上へ跳ねさせる（あおる手助け）</summary>
        void HandleShaken(float strength)
        {
            foreach (var shape in physicsAnchors.Keys)
            {
                var body = shape.GetComponent<Rigidbody>();
                if (body == null || body.isKinematic) continue;
                body.WakeUp();
                body.linearVelocity += pan.transform.up * UnityEngine.Random.Range(0.35f, 0.6f) * (0.6f + 0.6f * strength);
                body.angularVelocity += UnityEngine.Random.insideUnitSphere * 5f;
            }
        }

        static Vector2 StoveUV(SeenItem item, bool shared)
        {
            if (!shared) return KitchenLayout.ClampToTable(item.X, item.Y);
            return KitchenLayout.ClampToTable((item.X - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                item.Y / (KitchenLayout.StoveY + KitchenLayout.StoveDepth));
        }

        void HandleItems(ScreenEvent e)
        {
            // table はまな板からコンロまでの 1 枚の一覧。従来のコンロと同じ表示枠を使う。
            bool shared = e.Zone == SharedZone;
            string zone = shared ? Zone : e.Zone;
            if (zone != Zone && zone != MicrowaveFrontZone) return;

            // 本物のフライパンがあるか（コンロのカメラだけが決める。マウスのテストでは、いつもある）。
            // 置く高さ（フライパンの底か五徳の上か）が変わるので、位置を計算する前に決める
            SeenItem realPan = null;
            if (zone == Zone && e.Device == CameraDevice)
            {
                cameraStoveAt = Time.time;
                foreach (var item in e.Items ?? new SeenItem[0])
                {
                    if (item.Item != PanItem) continue;
                    cameraPanAt = Time.time;
                    realPan = item;
                }
            }
            UpdatePanPresence();
            if (realPan != null) FollowRealPan(StoveUV(realPan, shared));

            bool cameraEvent = e.Device == CameraDevice;
            var items = new List<SeenPlace>();
            foreach (var item in e.Items ?? new SeenItem[0])
            {
                if (string.IsNullOrEmpty(item.Item) || item.Item == PanItem) continue;
                Vector3 world;
                if (zone == MicrowaveFrontZone)
                {
                    world = KitchenLayout.MicrowaveFrontToWorld(item.X, item.Y);
                }
                else
                {
                    // コンロの範囲の外（台の上のほかの所）も受けつける（12-07。前はコンロの範囲に押しこめていた）
                    Vector2 uv = StoveUV(item, shared);
                    world = KitchenLayout.StoveAreaToWorld(uv.x, uv.y);
                }
                // パンと野菜を同じ撮影フレームで引き算する。移動中の表示位置で判定すると中身が遅れる。
                Vector3? offset = null;
                if (realPan != null && item.InPan)
                {
                    offset = shared
                        ? KitchenLayout.ToWorld(item.X - realPan.X, item.Y - realPan.Y, 0)
                        : KitchenLayout.ToWorld((item.X - realPan.X) * KitchenLayout.StoveWidth,
                            (item.Y - realPan.Y) * (KitchenLayout.StoveY + KitchenLayout.StoveDepth), 0);
                }
                // 向き：カメラの角度は左回り、Unity の Y 回転は右回り（BoardVegetableView と同じ。0 で長い物の頭（にんじんの葉っぱ）が +x）
                items.Add(new SeenPlace
                {
                    Kind = item.Item,
                    Position = world,
                    Yaw = item.Rotation.HasValue ? -item.Rotation.Value : (float?)null,
                    FromCamera = cameraEvent,
                    TrackId = cameraEvent && zone == Zone ? item.TrackId : 0,
                    PanOffset = offset,
                });
            }
            zoneItems[zone] = items;
            zoneTimes[zone] = Time.time;
            PlaceAll();
        }

        /// <summary>全部の所（zone）の物を合わせて、種類ごとに出す</summary>
        void PlaceAll()
        {
            var positions = new Dictionary<string, List<SeenPlace>>();
            foreach (var list in zoneItems.Values)
            {
                foreach (var seen in list)
                {
                    if (!positions.ContainsKey(seen.Kind)) positions[seen.Kind] = new List<SeenPlace>();
                    positions[seen.Kind].Add(seen);
                }
            }
            foreach (var kind in shown.Keys) if (!positions.ContainsKey(kind)) positions[kind] = new List<SeenPlace>();
            foreach (var pair in positions) Place(pair.Key, pair.Value);
        }

        /// <summary>しばらく届いていない所の物を消す。どこも届いていなければ true</summary>
        bool DropStaleZones()
        {
            List<string> stale = null;
            foreach (var pair in zoneTimes)
            {
                if (Time.time - pair.Value > hideAfterSeconds) (stale ??= new List<string>()).Add(pair.Key);
            }
            if (stale != null)
            {
                foreach (var zone in stale)
                {
                    zoneTimes.Remove(zone);
                    zoneItems.Remove(zone);
                }
                if (zoneTimes.Count > 0) PlaceAll();
            }
            return zoneTimes.Count == 0;
        }

        /// <summary>ある種類の物を、届いた位置の数だけ出す。前に出ていた物は、いちばん近い位置へ動かす（入れかわって飛ばないように）</summary>
        void Place(string kind, List<SeenPlace> places)
        {
            if (!shown.TryGetValue(kind, out var list))
            {
                list = new List<Transform>();
                shown[kind] = list;
            }
            while (list.Count < places.Count) list.Add(CreateShape(kind));

            // 同じ種類の検出順や確信度が変わっても、先に同じ個体へ割り当てる。
            var free = new List<Transform>(list);
            var remaining = new List<SeenPlace>(places);
            for (int i = remaining.Count - 1; i >= 0; i--)
            {
                var seen = remaining[i];
                if (seen.TrackId == 0) continue;
                int match = free.FindIndex(t => trackIds.TryGetValue(t, out uint id) && id == seen.TrackId);
                if (match < 0) continue;
                Assign(free[match], seen);
                free.RemoveAt(match);
                remaining.RemoveAt(i);
            }
            var positions = new List<Vector3>();
            foreach (var seen in remaining) positions.Add(seen.Position);
            foreach (var shape in free)
            {
                if (remaining.Count == 0)
                {
                    // 番号付きの物はカメラ側で短い見失いを補う。ここでさらに残すと二重に出る。
                    bool justSeen = !trackIds.ContainsKey(shape) && shape.gameObject.activeSelf
                        && fromCamera.TryGetValue(shape, out bool camera) && camera
                        && lastSeenTimes.TryGetValue(shape, out float seenAt) && Time.time - seenAt < keepMissingSeconds;
                    if (!justSeen) shape.gameObject.SetActive(false);
                    continue;
                }
                int nearest = NearestIndex(positions, shape.gameObject.activeSelf ? shape.position : positions[0]);
                Assign(shape, remaining[nearest]);
                remaining.RemoveAt(nearest);
                positions.RemoveAt(nearest);
            }
        }

        void Assign(Transform shape, SeenPlace seen)
        {
            trackIds.TryGetValue(shape, out uint previous);
            if (previous != seen.TrackId)
            {
                contacts.Forget(shape);
                yaws.Remove(shape);
                fallSpeeds.Remove(shape);
                if (shape.TryGetComponent(out CookablePiece piece))
                {
                    if (pan != null) pan.Forget(piece);
                    piece.Uncook();
                }
                if (uprights.TryGetValue(shape, out var upright)) shape.rotation = upright;
            }
            if (seen.TrackId != 0) trackIds[shape] = seen.TrackId;
            else trackIds.Remove(shape);
            if (seen.PanOffset.HasValue) panOffsets[shape] = seen.PanOffset.Value;
            else panOffsets.Remove(shape);
            Vector3 target = FitAroundPan(seen.Position, RadiusOf(shape), ThinRadiusOf(shape));
            rawTargets[shape] = seen.Position;
            fromCamera[shape] = seen.FromCamera;
            lastSeenTimes[shape] = Time.time;
            if (seen.Yaw.HasValue) yaws[shape] = seen.Yaw.Value;
            if (!shape.gameObject.activeSelf || previous != seen.TrackId) shape.position = target;
            shape.gameObject.SetActive(true);
            targets[shape] = target;
        }

        static int NearestIndex(List<Vector3> candidates, Vector3 from)
        {
            int best = 0;
            for (int i = 1; i < candidates.Count; i++)
            {
                if ((candidates[i] - from).sqrMagnitude < (candidates[best] - from).sqrMagnitude) best = i;
            }
            return best;
        }

        void HandleReset(ScreenEvent e)
        {
            trackIds.Clear();
            panOffsets.Clear();
            zoneItems.Clear();
            zoneTimes.Clear();
            HideAll();
            foreach (var list in shown.Values)
                foreach (var shape in list)
                    if (shape.TryGetComponent(out CookablePiece cookable)) cookable.Uncook();
        }

        static bool Contains(IReadOnlyList<CookablePiece> list, CookablePiece piece)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == piece) return true;
            return false;
        }

        void HideAll()
        {
            contacts.Clear();
            ignoringPan.Clear(); // かくすと、フライパンとぶつからない設定は消える（Unity のきまり）
            foreach (var list in shown.Values)
            {
                foreach (var shape in list) shape.gameObject.SetActive(false);
            }
        }

        /// <summary>
        /// Unity のフライパンを、本物にそろえて出す・かくす（12-15）。コンロのカメラが動いていて、
        /// しばらく本物のフライパンを見ていなければかくす。カメラが動いていない（マウスのテスト・カメラなし）ときは出す
        /// </summary>
        /// <summary>見まちがいかもしれない、フライパンの飛び（m）。今の場所からこれより遠い所は、続けて見えるまで使わない</summary>
        const float PanJumpMeters = 0.04f;
        /// <summary>遠い所に、これだけ続けて（同じあたりに）見えたら、本当に動かしたとする</summary>
        const int PanJumpTimes = 2; // 12-15：3 回だと「反応がすごい遅い」
        Vector3? panSeen;          // 使っている、本物のフライパンの場所（底の真ん中の横の位置）
        Vector3 panCandidate;      // 遠くに見えた場所（見まちがいか、本当に動かしたか、まだわからない）
        int panCandidateCount;
        bool followingPan;         // カメラに合わせてフライパンを動かしているか

        /// <summary>
        /// コンロのカメラが見た本物のフライパンの場所へ、Unity のフライパンを動かす（12-15 ユーザー「フライパンもカメラが見た位置に合わせて動くように」）。
        /// フライパンは色と形でさがしているので、ときどきほかの黒い所とまちがえる（コンロの右はし など）。
        /// 今の場所から 4 cm より遠い所は、同じあたりに 3 回続けて見えたときだけ使う（まちがいは、たいてい 1 回ずつちがう所に出る）
        /// </summary>
        void FollowRealPan(Vector2 uv)
        {
            Vector3 seen = KitchenLayout.ToWorld(KitchenLayout.StoveX + uv.x * KitchenLayout.StoveWidth,
                uv.y * (KitchenLayout.StoveY + KitchenLayout.StoveDepth), 0);
            if (panSeen.HasValue && FlatDistance(seen, panSeen.Value) > PanJumpMeters)
            {
                if (panCandidateCount > 0 && FlatDistance(seen, panCandidate) <= PanJumpMeters) panCandidateCount++;
                else
                {
                    panCandidate = seen;
                    panCandidateCount = 1;
                }
                if (panCandidateCount < PanJumpTimes) return; // まだ見まちがいかもしれない
            }
            panCandidateCount = 0;
            panSeen = seen;
            FindPan();
            if (pan == null) return;
            pan.FollowCamera(seen);
            followingPan = true;
        }

        static float FlatDistance(Vector3 a, Vector3 b) => new Vector2(a.x - b.x, a.z - b.z).magnitude;

        void UpdatePanPresence()
        {
            bool present = !CameraWatchingStove || Time.time - cameraPanAt <= panMissSeconds;
            FindPan();
            if (followingPan && !CameraWatchingStove)
            {
                // カメラが止まった：フライパンは五徳の上（いつもの場所）へもどす
                followingPan = false;
                panSeen = null;
                panCandidateCount = 0;
                if (pan != null) pan.StopFollowingCamera();
            }
            if (pan != null) pan.SetPresent(present);
            else KitchenLayout.PanPresent = present;
        }

        void Update()
        {
            UpdatePanPresence();
            if (DropStaleZones())
            {
                HideAll();
                return;
            }
            foreach (var shape in modelShapes)
            {
                // 再生中に変えても、すぐ合わせる（同じ大きさなら入れない。物理で動いている物を、毎フレームゆらさないように）
                Vector3 scale = Vector3.one * modelScale * SizeOf(shape.name);
                if (shape.localScale != scale) shape.localScale = scale;
            }
            FindPan();
            contacts.BeginFrame();
            foreach (var pair in targets)
            {
                Transform shape = pair.Key;
                if (!shape.gameObject.activeSelf)
                {
                    contacts.Forget(shape);
                    ignoringPan.Remove(shape); // かくすと、ぶつからない設定は消える（Unity のきまり）
                    StopPhysics(shape);
                    if (pan != null && shape.TryGetComponent(out CookablePiece gone)) pan.Forget(gone); // カメラの物は物理なしで焼いていた
                    if (shape.TryGetComponent(out CookablePiece raw) && raw.Doneness > 0) raw.Uncook(); // 次に出すときは生
                    if (uprights.TryGetValue(shape, out Quaternion upright)) shape.rotation = upright; // 次に出すときは立った向き
                    lifts.Remove(shape);
                    yaws.Remove(shape); // 次に出すときは、届いた向きから
                    continue;
                }
                if (!uprights.ContainsKey(shape)) uprights[shape] = shape.rotation;
                // 盛りつけで皿へ飛んでいる・皿にのっている物は、さわらない（フライパンにもどさない）
                if (Flight.IsFlying(shape.gameObject) ||
                    (pan != null && shape.TryGetComponent(out CookablePiece served) && Contains(pan.OnPlate, served)))
                {
                    contacts.Forget(shape);
                    continue;
                }
                Vector3 target = pair.Value;
                contacts.RestoreLevel(shape);
                bool anchored = panOffsets.TryGetValue(shape, out Vector3 offset) && pan != null && pan.Present;
                if (!anchored) contacts.Forget(shape);
                bool inPan = anchored || (!trackIds.ContainsKey(shape) && pan != null && IsInPan(target));
                bool camera = fromCamera.TryGetValue(shape, out bool seenByCamera) && seenByCamera;
                if (camera)
                {
                    if (physicsAnchors.ContainsKey(shape)) StopPhysics(shape); // カメラの物は物理にしない（前にマウスで物理になっていたら、やめる）
                }
                else if (physicsAnchors.TryGetValue(shape, out Vector3 anchor))
                {
                    // 物理で動いている。届いた位置が動いた（つかんで動かした・カメラが動いたのを見た）ら、物理をやめる
                    var moved = new Vector2(target.x - anchor.x, target.z - anchor.z);
                    if (inPan && moved.magnitude < 0.015f)
                    {
                        KeepInPan(shape);
                        continue;
                    }
                    StopPhysics(shape);
                }
                if (!restRotations.ContainsKey(shape)) restRotations[shape] = shape.rotation;
                // カメラ追跡中は PanContacts で接触を解く。物理エンジンとの二重補正でパンを押さない。
                IgnorePanCollision(shape, inPan || camera);
                // 横になっている物は、形のいちばん下が、下の物の上にのる高さにする（12-07）
                lifts.TryGetValue(shape, out float lift);
                Vector3 placed = target + Vector3.up * lift;
                if (anchored || trackIds.ContainsKey(shape)) TurnToSeenYaw(shape);
                if (anchored)
                {
                    contacts.Add(shape, offset, followSeconds);
                    fallSpeeds[shape] = 0;
                }
                else if (trackIds.ContainsKey(shape))
                {
                    // 実写でパンの外にある物は、補間中のパンが重なっても中に吸い込まない。
                    Vector3 outside = rawTargets[shape];
                    if (pan != null && pan.Present)
                    {
                        Vector3 delta = outside - pan.transform.position;
                        delta.y = 0;
                        Vector3 normal = delta.sqrMagnitude > 1e-9f ? delta.normalized : Vector3.right;
                        float clearance = KitchenLayout.PanRadius / 1000f + PanContacts.InwardReach(shape, normal);
                        if (delta.magnitude < clearance)
                            outside = pan.transform.position + normal * clearance;
                    }
                    outside.y = KitchenLayout.StoveSurfaceZ(outside.x * 1000, outside.z * 1000) / 1000f + lift;
                    shape.position = outside;
                }
                else
                {
                    Follow(shape, placed);
                    TurnToSeenYaw(shape);
                }
                if (camera)
                {
                    // カメラの物は、物理にしないまま焼ける（フライパンの中なら、焼ける物に入れる）
                    if (pan != null && shape.TryGetComponent(out CookablePiece cooking))
                    {
                        if (inPan) pan.Adopt(cooking);
                        else pan.Forget(cooking);
                    }
                    continue;
                }
                // フライパンの中に落ちて止まったら、物理で動かす（マウスのテストの物だけ）
                fallSpeeds.TryGetValue(shape, out float falling);
                if (inPan && pan.IsResting && falling == 0 && Vector3.Distance(shape.position, placed) < 0.003f) StartPhysics(shape, target);
            }
            if (pan != null)
                contacts.Resolve(pan.transform.position, pan.transform.rotation * Quaternion.Inverse(pan.RestRotation));
        }

        /// <summary>
        /// フライパンの中に落ちて止まった物を、物理で動かす（重さ・重力・すべる・転がる・ぶつかる）。
        /// これで、フライパンを動かす・振る・傾けると、中の物がすべったり転がったりする
        /// </summary>
        void StartPhysics(Transform shape, Vector3 target)
        {
            var body = shape.GetComponent<Rigidbody>();
            if (body == null) return;
            IgnorePanCollision(shape, false); // フライパンにのる・ぶつかる
            physicsAnchors[shape] = target;
            if (shape.TryGetComponent(out CookablePiece cookable)) pan.Adopt(cookable); // 焼ける・跳ねる・盛りつけられる
            shape.position += Vector3.up * 0.001f;
            body.isKinematic = false;
            body.useGravity = true;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
        }

        /// <summary>物理をやめて、届いた位置へ動かすのにもどす（動かされた・フライパンの外へ出された・かくした）</summary>
        void StopPhysics(Transform shape)
        {
            if (!physicsAnchors.Remove(shape)) return;
            if (pan != null && shape.TryGetComponent(out CookablePiece cookable)) pan.Forget(cookable); // フライパンから出した
            var body = shape.GetComponent<Rigidbody>();
            if (body != null)
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.isKinematic = true;
                body.useGravity = false;
                body.interpolation = RigidbodyInterpolation.None;
            }
            fallSpeeds[shape] = 0;
            // 転がった向きのまま動かす（12-07 ユーザー「持ったら、横から縦の元の向きに勝手にもどる」）。
            // 横になっていると、原点（立ったときの底の真ん中）が形のいちばん下ではないので、その分だけ上げて置く
            restRotations[shape] = shape.rotation;
            lifts[shape] = Mathf.Max(0, shape.position.y - LowestPoint(shape));
        }

        /// <summary>
        /// 物理で動いている物を見る（2026-12-07 ユーザー「いくら振っても落ちない」。前は、こぼれても中へもどしていた）：
        ///   - フライパンの中 → フライパンの中の物（焼ける）。ふちを越えてこぼれた → 外す（焼けない）。本物どおり台に落ちる
        ///   - ふちの内側なのに底の下 → うすい底をぬけた（物理のまちがい）ので、中へもどす
        ///   - 台の下まで落ちた → 台の上にもどす
        /// </summary>
        void KeepInPan(Transform shape)
        {
            var body = shape.GetComponent<Rigidbody>();
            PanView.CatchBelowTable(body);
            Vector3 local = pan.transform.InverseTransformPoint(shape.position);
            bool insideRim = new Vector2(local.x, local.z).magnitude < KitchenLayout.PanRadius / 1000f + 0.005f;
            if (shape.TryGetComponent(out CookablePiece cookable))
            {
                if (insideRim && local.y > -0.01f && local.y < 0.045f) pan.Adopt(cookable); // ふちの少し上まで
                else pan.Forget(cookable);
            }
            if (!insideRim || local.y > -0.03f) return;
            Vector3 back = pan.transform.TransformPoint(new Vector3(0, 0.03f, 0));
            if (body != null)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
                body.position = back;
            }
            shape.position = back;
        }

        /// <summary>形のいちばん下の高さ（m。形を囲む箱の下の面）</summary>
        static float LowestPoint(Transform shape)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return shape.position.y;
            float lowest = float.PositiveInfinity;
            foreach (var r in renderers) lowest = Mathf.Min(lowest, r.bounds.min.y);
            return lowest;
        }

        /// <summary>届いた位置 raw の物の、見た目の真ん中（形を囲む箱の真ん中）。横になっていても合う。見つからなければ raw の少し上</summary>
        public Vector3 ShownCenter(Vector3 raw)
        {
            Transform shape = ShapeAt(raw);
            if (shape == null) return raw + Vector3.up * 0.04f;
            var renderers = shape.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return shape.position + Vector3.up * 0.04f;
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds.center;
        }

        /// <summary>届いた位置 raw の物の、焼け具合（0 = 生。見つからなければ 0）</summary>
        public float DonenessAt(Vector3 raw)
        {
            Transform shape = ShapeAt(raw);
            return shape != null && shape.TryGetComponent(out CookablePiece cookable) ? cookable.Doneness : 0;
        }

        /// <summary>届いた位置 raw の物を、この焼け具合にする（まな板から、焼いた野菜をよけたとき）。物がまだ出ていなければ false</summary>
        public bool SetDonenessAt(Vector3 raw, float doneness)
        {
            Transform shape = ShapeAt(raw);
            if (shape == null || !shape.TryGetComponent(out CookablePiece cookable)) return false;
            cookable.SetDoneness(doneness);
            return true;
        }

        Transform ShapeAt(Vector3 raw)
        {
            Transform best = null;
            float bestDistance = 0.03f;
            foreach (var pair in rawTargets)
            {
                if (!pair.Key.gameObject.activeSelf) continue;
                float distance = Vector3.Distance(pair.Value, raw);
                if (distance < bestDistance)
                {
                    best = pair.Key;
                    bestDistance = distance;
                }
            }
            return best;
        }

        /// <summary>
        /// 届いた位置 raw（フライパンをよける前）の物が、今、画面のどこにあるか。
        /// フライパンの中で物理で動いた物は、届いた位置からずれているので、マウスでつかむときに使う。見つからなければ raw
        /// </summary>
        public Vector3 ShownPosition(Vector3 raw)
        {
            Transform best = null;
            float bestDistance = 0.03f;
            foreach (var pair in rawTargets)
            {
                if (!pair.Key.gameObject.activeSelf) continue;
                float distance = Vector3.Distance(pair.Value, raw);
                if (distance < bestDistance)
                {
                    best = pair.Key;
                    bestDistance = distance;
                }
            }
            return best != null ? best.position : raw;
        }

        /// <summary>
        /// 目標の位置へ動かす。横（前後左右）はなめらかに追いかける。
        /// 高さは、下の面が低くなったら重力で落ちる（フライパンに入ったときなど）。高くなったら、すぐ上にのる
        /// </summary>
        /// <summary>
        /// 届いた向き（カメラが見た、上から見た向き）へ、なめらかに回す（12-15）。向きが届いていない物は、今の向きのまま。
        /// 物理で動いている物（フライパンの中で止まった物）は、ここを通らない（転がった向きのまま）
        /// </summary>
        void TurnToSeenYaw(Transform shape)
        {
            if (!yaws.TryGetValue(shape, out float yaw)) return;
            lifts.Remove(shape); // 立った向き（底の真ん中が原点）にもどすので、転がったときの持ち上げはいらない
            Quaternion upright = uprights.TryGetValue(shape, out Quaternion u) ? u : Quaternion.identity;
            Quaternion goal = Quaternion.Euler(0, yaw, 0) * upright;
            float k = 1 - Mathf.Exp(-Time.deltaTime / Mathf.Max(followSeconds * 2, 1e-3f));
            shape.rotation = Quaternion.Slerp(shape.rotation, goal, k);
        }

        void Follow(Transform shape, Vector3 target)
        {
            float k = 1 - Mathf.Exp(-Time.deltaTime / (followSeconds / 3));
            Vector3 position = shape.position;
            Vector3 horizontal = Vector3.Lerp(new Vector3(position.x, 0, position.z), new Vector3(target.x, 0, target.z), k);

            fallSpeeds.TryGetValue(shape, out float speed);
            float y = position.y;
            float targetY = target.y;
            if (IsInPan(target) && !IsInPan(position))
            {
                targetY = Mathf.Max(targetY, PanRimY); // フライパンに入るときは、まずふちを越える（越えたら底まで落ちる）
                if (y < PanRimY - 0.002f && IsInPan(new Vector3(horizontal.x, 0, horizontal.z)))
                {
                    horizontal = new Vector3(position.x, 0, position.z); // ふちの高さになるまで、ふちの外で待つ（ふちをすりぬけない）
                }
            }

            if (y > targetY + 0.0005f)
            {
                speed += Gravity * Time.deltaTime;
                y = Mathf.Max(targetY, y - speed * Time.deltaTime);
                if (y <= targetY) speed = 0; // のった
            }
            else
            {
                y = Mathf.Lerp(y, targetY, k * 2); // 上の面にのる（下からめりこまないよう、早めに）
                speed = 0;
            }
            fallSpeeds[shape] = speed;
            shape.position = new Vector3(horizontal.x, y, horizontal.z);
        }

        /// <summary>
        /// フライパンの中で、物を置ける半径（mm）。これより外は、内側のかべが底から立ち上がっている
        /// （KitchenToolBuilder のフライパンの形で、半径 76 mm の所のかべの高さが底から約 4 mm）
        /// </summary>
        const float PanUsableRadiusMm = 76;

        /// <summary>
        /// フライパンにかからないように、置く位置を直す（2026-11-30）。
        /// 前は、真ん中がフライパンの内側（半径 80 mm）より外なら、コンロの天板（フライパンの底より 37 mm 低い）に置いていたので、
        /// フライパンのふちの近くに置くと、物がフライパンにめりこんで、上の方しか見えなかった。
        /// - 真ん中がフライパンの上（半径 90 mm の中）→ 物の大きさを考えて、ふちの内側に収まるまで、真ん中へ寄せる（底にのる）
        /// - フライパンのすぐ外（物の半径の分まで）→ フライパンにくっつく所まで、外へ出す
        /// </summary>
        /// <param name="radius">上から見た半径（m。長いほうの半分）。フライパンのすぐ外で、くっつく所まで外へ出すのに使う</param>
        /// <param name="insideRadius">
        /// フライパンの中で寄せるときの半径（m）。0 より小さければ radius。12-15：にんじんのような細長い物を長いほうで寄せると、
        /// まん中から 3〜4 cm しか動けず、本物でふちへ動かしても Unity ではまん中に残ったので、細いほう（太さの半分）を渡す
        /// </param>
        public static Vector3 FitAroundPan(Vector3 world, float radius, float insideRadius = -1)
        {
            if (!KitchenLayout.PanPresent) return world; // フライパンがない（12-15）：よけない。高さは StoveSurfaceZ が五徳の上にする
            if (insideRadius < 0) insideRadius = radius;
            Vector3 center = KitchenLayout.PanBottomCenter;
            var offset = new Vector2(world.x - center.x, world.z - center.z);
            float distance = offset.magnitude;
            float panOuter = KitchenLayout.PanRadius / 1000f;

            float fitted;
            if (distance < panOuter) fitted = Mathf.Min(distance, Mathf.Max(0, PanUsableRadiusMm / 1000f - insideRadius));
            else if (distance < panOuter + radius) fitted = panOuter + radius;
            else return world;

            Vector2 direction = distance > 1e-5f ? offset / distance : Vector2.zero;
            Vector2 moved = new Vector2(center.x, center.z) + direction * fitted;
            float surface = KitchenLayout.StoveSurfaceZ(moved.x * 1000, moved.y * 1000);
            return new Vector3(moved.x, KitchenLayout.ToWorld(0, 0, surface).y, moved.y);
        }

        /// <summary>物の、上から見た半径（m）。今の大きさの倍率をかける</summary>
        float RadiusOf(Transform shape)
        {
            return footprints.TryGetValue(shape, out float radius) ? radius * shape.localScale.x : 0;
        }

        /// <summary>物の、上から見た細いほうの半径（m。にんじんなら太さの半分）。今の大きさの倍率をかける（12-15）</summary>
        float ThinRadiusOf(Transform shape)
        {
            return thinFootprints.TryGetValue(shape, out float radius) ? radius * shape.localScale.x : RadiusOf(shape);
        }

        /// <summary>形を作ったときに、上から見た半径（大きさ 1 のとき）を測っておく</summary>
        void MeasureFootprint(Transform root)
        {
            var renderers = root.GetComponentsInChildren<Renderer>(true);
            if (renderers.Length == 0) return;
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            float scale = Mathf.Max(root.localScale.x, 1e-5f);
            footprints[root] = Mathf.Max(bounds.size.x, bounds.size.z) / 2 / scale;
            thinFootprints[root] = Mathf.Min(bounds.size.x, bounds.size.z) / 2 / scale;
        }

        static float PanRimY => KitchenLayout.ToWorld(0, 0, KitchenLayout.PanRimZ).y;

        /// <summary>その位置が、フライパンのふちの内側か（上から見て）</summary>
        static bool IsInPan(Vector3 world)
        {
            if (!KitchenLayout.PanPresent) return false; // フライパンがない（12-15）
            Vector3 center = KitchenLayout.PanBottomCenter;
            float distance = new Vector2(world.x - center.x, world.z - center.z).magnitude;
            return distance < KitchenLayout.PanInnerRadius / 1000f;
        }

        // ---- 仮の形 ----

        Transform CreateShape(string kind)
        {
            var root = new GameObject(kind).transform;
            root.SetParent(transform, false);
            if (TryCreateModel(kind, root))
            {
                MeasureFootprint(root);
                AddBody(root);
                root.localScale = Vector3.one * modelScale * SizeOf(kind);
                modelShapes.Add(root);
                root.gameObject.SetActive(false);
                return root;
            }

            root.localScale = Vector3.one * itemScale;
            switch (kind)
            {
                case "pepper": BuildPepper(root); break;
                case "broccoli": BuildBroccoli(root); break;
                default: Part(root, PrimitiveType.Sphere, new Vector3(0, 0.025f, 0), new Vector3(0.05f, 0.05f, 0.05f), stemMaterial); break;
            }
            MeasureFootprint(root);
            AddBody(root);
            root.gameObject.SetActive(false);
            return root;
        }

        /// <summary>野菜の表面（油をひいたフライパンの上で、すべりやすく、少しはずむ）</summary>
        static PhysicsMaterial vegetableSurface;
        static PhysicsMaterial VegetableSurface => vegetableSurface ??= new PhysicsMaterial("Vegetable")
        {
            dynamicFriction = 0.3f,
            staticFriction = 0.4f,
            bounciness = 0.15f,
            frictionCombine = PhysicsMaterialCombine.Minimum,
            bounceCombine = PhysicsMaterialCombine.Average,
        };

        /// <summary>
        /// 当たり判定（形を囲む箱）を付ける（2026-12-07）。前はなかったので、上から落としたフライパンが野菜を通りぬけた。
        /// 位置はこのコンポーネントが決める（カメラの見た位置）ので、重力では動かない（kinematic）。フライパンは、この上にのる・押される
        /// </summary>
        static void AddBody(Transform root)
        {
            foreach (var old in root.GetComponentsInChildren<Collider>(true)) Destroy(old); // 仮の形の部品に付いていた当たり判定
            var result = new Bounds();
            bool first = true;
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null) continue;
                Bounds b = filter.sharedMesh.bounds;
                Matrix4x4 toRoot = root.worldToLocalMatrix * filter.transform.localToWorldMatrix;
                for (int i = 0; i < 8; i++)
                {
                    var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, (i & 2) == 0 ? b.min.y : b.max.y, (i & 4) == 0 ? b.min.z : b.max.z);
                    Vector3 p = toRoot.MultiplyPoint3x4(corner);
                    if (first)
                    {
                        result = new Bounds(p, Vector3.zero);
                        first = false;
                    }
                    else result.Encapsulate(p);
                }
            }
            if (first) return;
            var box = root.gameObject.AddComponent<BoxCollider>();
            box.center = result.center;
            box.size = result.size;
            box.sharedMaterial = VegetableSurface;
            root.gameObject.AddComponent<CookablePiece>(); // フライパンの中で焼ける（色が変わる。12-07）
            var body = root.gameObject.AddComponent<Rigidbody>();
            body.mass = 0.08f;
            body.linearDamping = 0.1f;
            body.angularDamping = 0.4f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
            body.isKinematic = true;
            body.useGravity = false;
        }

        /// <summary>
        /// フライパンの中の物と、フライパンは、ぶつからないことにする（中の物はフライパンといっしょに動かすので、
        /// ぶつかると、フライパンを押してがたがたする）。フライパンの外の物とは、ぶつかる
        /// </summary>
        void IgnorePanCollision(Transform shape, bool ignore)
        {
            if (pan == null) return;
            if (ignoringPan.TryGetValue(shape, out bool now) && now == ignore) return;
            ignoringPan[shape] = ignore;
            panColliders ??= pan.GetComponentsInChildren<Collider>(true);
            foreach (var mine in shape.GetComponentsInChildren<Collider>(true))
            {
                foreach (var panCollider in panColliders)
                {
                    if (panCollider != null) Physics.IgnoreCollision(mine, panCollider, ignore);
                }
            }
        }

        /// <summary>
        /// 本番の 3D モデルを、root の下に出す。寝かせる物は横に倒し、どちらの向きでも、
        /// 形の底の真ん中が root の位置（＝のる面）にくるようにずらす
        /// </summary>
        /// <summary>野菜ごとの大きさの倍率（models の scale。0 なら 1）</summary>
        float SizeOf(string kind)
        {
            foreach (var entry in models)
            {
                if (entry.item == kind && entry.scale > 0) return entry.scale;
            }
            return 1;
        }

        bool TryCreateModel(string kind, Transform root)
        {
            foreach (var entry in models)
            {
                if (entry.item != kind || entry.model == null) continue;

                var model = Instantiate(entry.model, root, false).transform;
                model.name = entry.model.name;
                model.gameObject.SetActive(true); // 元がかくれていても出す（出す・かくすは root でする）
                // 寝かせる：上（+Y）を右（+X）へ倒す。上から見ると左右に長くなる
                if (entry.lieDown) model.localRotation = Quaternion.Euler(0, 0, -90) * model.localRotation;
                foreach (var body in model.GetComponentsInChildren<Rigidbody>()) Destroy(body);
                foreach (var hit in model.GetComponentsInChildren<Collider>()) Destroy(hit); // 物理にはまざらない

                var renderers = model.GetComponentsInChildren<Renderer>();
                if (renderers.Length > 0)
                {
                    Bounds bounds = renderers[0].bounds;
                    foreach (var r in renderers) bounds.Encapsulate(r.bounds);
                    Vector3 bottomCenter = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                    model.position += root.position - bottomCenter;
                }
                return true;
            }
            return false;
        }

        /// <summary>ピーマン：少しつぶれた緑の玉に、上に短いへた（直径 7 cm くらい）</summary>
        void BuildPepper(Transform root)
        {
            Part(root, PrimitiveType.Sphere, new Vector3(0, 0.034f, 0), new Vector3(0.07f, 0.068f, 0.066f), pepperMaterial);
            // 縦のみぞに見えるように、細い玉を 4 つ重ねる
            for (int i = 0; i < 4; i++)
            {
                float angle = i * 90 * Mathf.Deg2Rad;
                Part(root, PrimitiveType.Sphere, new Vector3(Mathf.Cos(angle) * 0.012f, 0.034f, Mathf.Sin(angle) * 0.012f),
                    new Vector3(0.05f, 0.066f, 0.05f), pepperMaterial);
            }
            Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.072f, 0), new Vector3(0.012f, 0.008f, 0.012f), stemMaterial);
        }

        /// <summary>ブロッコリー：太い茎の上に、小さい玉をいくつか集めたつぼみ（高さ 8 cm くらい）</summary>
        void BuildBroccoli(Transform root)
        {
            Part(root, PrimitiveType.Cylinder, new Vector3(0, 0.02f, 0), new Vector3(0.022f, 0.02f, 0.022f), stemMaterial);
            Part(root, PrimitiveType.Sphere, new Vector3(0, 0.055f, 0), new Vector3(0.045f, 0.035f, 0.045f), broccoliMaterial);
            for (int i = 0; i < 6; i++)
            {
                float angle = i * 60 * Mathf.Deg2Rad;
                Part(root, PrimitiveType.Sphere, new Vector3(Mathf.Cos(angle) * 0.02f, 0.05f, Mathf.Sin(angle) * 0.02f),
                    new Vector3(0.028f, 0.028f, 0.028f), broccoliMaterial);
            }
        }

        static void Part(Transform root, PrimitiveType type, Vector3 localPosition, Vector3 size, Material material)
        {
            var part = GameObject.CreatePrimitive(type);
            Destroy(part.GetComponent<Collider>()); // 物理にはまざらない（にんじんのピースなどを押さない）
            part.transform.SetParent(root, false);
            part.transform.localPosition = localPosition;
            part.transform.localScale = size;
            if (material != null) part.GetComponent<Renderer>().sharedMaterial = material;
        }
    }
}
