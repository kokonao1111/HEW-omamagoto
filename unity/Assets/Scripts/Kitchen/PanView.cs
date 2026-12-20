using System.Collections;
using System.Collections.Generic;
using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// フライパンと皿（焼いて、盛りつける所）。
    ///
    /// - ピースを受け取る（Receive）：山なりに飛ばしてフライパンに入れる。火がついていれば、ジュッと湯気が上がる
    /// - 火（GasBurnerView）がついているあいだ、フライパンが温まり、中のピースが焼けて色が変わる。湯気が上がり、ピースがときどき跳ねる
    /// - serve：フライパンのピースを皿に移す
    /// - reset：中を空にして、冷ます（ピースを消すのは、ピースを作った側。CarrotView など）。持ち上げていたら、五徳の上にもどす
    /// - 持つ（Hold・Release。2026-12-07）：持ち上げて動かす・傾ける。中のピースは、重さ（物理）でいっしょに動く。
    ///   すばやく振ると、中のピースが跳ねる（Shaken）。コンロからはなすと、熱くならない。
    ///   はなすと、本物の物理（重さ・重力・ぶつかる）で落ちて、下の物にのる（皿にかかれば斜め・はみ出せば落ちる）
    ///   今はマウスのテスト（VegetableTestSender の V キー）から使う。あとで M5（傾き・振り）やカメラからも同じように使える
    ///
    /// このコンポーネントは、フライパン（底の真ん中が原点）に付ける。
    /// </summary>
    public class PanView : MonoBehaviour
    {
        [SerializeField] EventRouter router;
        [SerializeField] GasBurnerView burner;
        [SerializeField] Material steamMaterial;

        [Header("焼ける")]
        [Tooltip("火の強さ 1 で、1 秒に進む焼け具合（1 で焼けた、2.2 でこげた）。強火（3）なら 3 倍")]
        [SerializeField] float cookPerSecondAtLevel1 = 0.04f;
        [Tooltip("フライパンが温まる・冷めるのにかかる時間（秒）")]
        [SerializeField] float heatUpSeconds = 4f;

        [Header("湯気と跳ねる")]
        [Tooltip("強火で、ピースがいっぱいのときの、1 秒の湯気の数")]
        [SerializeField] float steamPerSecond = 14f;
        [Tooltip("強火のとき、1 秒にピースが跳ねる回数")]
        [SerializeField] float hopsPerSecond = 3f;

        [Header("置き場所")]
        [Tooltip("ピースを置く範囲の半径（m）。フライパンの平らな底の中")]
        [SerializeField] float panSpotRadius = 0.05f;
        [Tooltip("皿の上の、ピースを置く範囲の半径（m）")]
        [SerializeField] float plateSpotRadius = 0.035f;

        internal const float PanFloorHeight = 0.0035f;   // フライパンの底の、焼く面の高さ（m。KitchenLayout.PanFloorZ と同じ）
        const float PlateFloorHeight = 0.0046f; // 皿の、料理をのせる面の高さ（m）
        const float PlateLayerHeight = 0.009f;  // 皿の上で、段を重ねるときの 1 段の高さ（m。輪切りの厚さくらい）
        const float PlateDropHeight = 0.006f;   // 皿の置き場の、この高さからそっと落とす（m）
        const float GoldenAngle = 2.39996f;     // 黄金角（ラジアン）。ひまわりの種のように、重ならずに広がる
        const float GentleDepenetration = 0.05f; // めりこんだときに、はじき出す速さの上限（m/秒。初めは 10 で、はじき飛ばしてしまう）

        [Header("皿の上の並べ方")]
        [Tooltip("1 段に並べる数")]
        [SerializeField] int platePerLayer = 10;
        [Tooltip("ピースを並べる円の半径（m）")]
        [SerializeField] float plateLayoutRadius = 0.045f;
        const float DropHeight = 0.02f;         // この高さまで飛ばして、そこから落とす（物のいちばん下の高さ）

        [Header("持つ（2026-12-07）")]
        [Tooltip("持ったフライパンが、手の位置に追いつくまでの時間（秒）のめやす")]
        [SerializeField] float holdFollowSeconds = 0.05f;
        [Tooltip("持ったフライパンが動く速さの上限（m/秒）。速すぎると、中のピースが底をぬける")]
        [SerializeField] float holdMaxSpeed = 1.5f;
        [Tooltip("これより大きく横にゆさぶると（m/秒²）、中のピースが跳ねる。ふつうに動かして止めるだけでは跳ねないように、大きめ")]
        [SerializeField] float shakeAcceleration = 8f;
        [Tooltip("跳ねたあと、次に跳ねられるまでの秒数")]
        [SerializeField] float shakeCooldown = 0.25f;
        [Tooltip("五徳からこれだけはなれると（m）、熱がとどかなくなる")]
        [SerializeField] float heatReach = 0.04f;
        const float FallenDepth = 0.01f;        // ピースの原点が、フライパンの底よりこれだけ下にあったら「ぬけて落ちた」とする（m）

        readonly List<CookablePiece> inPan = new List<CookablePiece>();
        readonly List<CookablePiece> onPlate = new List<CookablePiece>();
        ParticleSystem steam;

        /// <summary>フライパンの中のピース</summary>
        public IReadOnlyList<CookablePiece> InPan => inPan;

        /// <summary>皿の上のピース</summary>
        public IReadOnlyList<CookablePiece> OnPlate => onPlate;

        /// <summary>フライパンの熱さ（0〜3。火の強さに、ゆっくり近づく）</summary>
        public float Heat { get; private set; }

        /// <summary>フライパンの中のピースの、焼け具合の平均（ピースがなければ 0）</summary>
        public float AverageDoneness
        {
            get
            {
                if (inPan.Count == 0) return 0;
                float sum = 0;
                foreach (var piece in inPan) sum += piece.Doneness;
                return sum / inPan.Count;
            }
        }

        /// <summary>湯気の粒の数（テスト用）</summary>
        public int SteamParticleCount => steam.particleCount;

        void Awake()
        {
            steam = KitchenParticles.CreateSteam(transform, steamMaterial, panSpotRadius);
            restPosition = transform.position;
            restRotation = transform.rotation;
            body = GetComponent<Rigidbody>();
            if (body == null) body = gameObject.AddComponent<Rigidbody>();
            body.isKinematic = true; // 五徳の上・持っているあいだは止める（手で動かす）。はなすと重力で落ちる
            body.useGravity = false;
            body.interpolation = RigidbodyInterpolation.Interpolate;
            KitchenPhysics.AddMissingColliders(); // 五徳・電子レンジ・塩こしょうにも当たり判定（はなしたフライパンがのる・ぶつかる）
            placement = new PanPlacement(transform);
            BuildPhysicsShape();
        }

        void OnEnable()
        {
            router.OnTilt += HandleTilt;
            router.OnServe += HandleServe;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnTilt -= HandleTilt;
            sensorUntil = -1;
            router.OnServe -= HandleServe;
            router.OnReset -= HandleReset;
            SetPresent(true); // 次に動かすときは、ある状態から
            KitchenLayout.PanOffset = Vector3.zero;
        }

        // ---------------- 本物のフライパンがあるか（12-15） ----------------

        GameObject physicsRoot;                                     // 当たり判定（BuildPhysicsShape で作る）
        readonly List<Renderer> hiddenRenderers = new List<Renderer>(); // かくしたときに見えていた物（出すときに、これだけもどす）

        /// <summary>フライパンが五徳の上にあるか（見えて、ぶつかる）。コンロのカメラが本物のフライパンを見ていないと false</summary>
        public bool Present { get; private set; } = true;

        /// <summary>
        /// フライパンを出す・かくす（12-15。ユーザー「フライパンをまだ置いていないのにフライパンがある」）。
        /// かくすと、見た目と当たり判定を消す（中の物は五徳の上に落ちる）。動き（焼ける・持つなど）は止めない
        /// </summary>
        public void SetPresent(bool present)
        {
            KitchenLayout.PanPresent = present;
            if (present == Present) return;
            Present = present;
            if (!present)
            {
                hiddenRenderers.Clear();
                foreach (var r in GetComponentsInChildren<Renderer>())
                {
                    if (!r.enabled) continue;
                    r.enabled = false;
                    hiddenRenderers.Add(r);
                }
                for (int i = inPan.Count - 1; i >= 0; i--) Forget(inPan[i]); // フライパンがないので焼けない
            }
            else
            {
                foreach (var r in hiddenRenderers) if (r != null) r.enabled = true;
                hiddenRenderers.Clear();
            }
            if (physicsRoot != null) physicsRoot.SetActive(present);
        }

        // ---------------- ピースを受け取る・移す ----------------

        /// <summary>
        /// ピースを、フライパンの中へ飛ばして入れる。delay 秒待ってから飛ぶ。
        /// offset を渡すと、フライパンの真ん中からその分ずらした所（上から見て。x は右、y は奥、m）に入れる（大きな物どうしが重ならないように）。
        /// 渡さなければ、真ん中のあたりのどこか
        /// </summary>
        public void Receive(GameObject piece, float delay = 0, Vector2? offset = null)
        {
            var cookable = piece.GetComponent<CookablePiece>();
            Vector3 floor = transform.position + Vector3.up * PanFloorHeight;
            Vector3 spot = offset == null
                ? RandomSpot(floor, panSpotRadius)
                : floor + new Vector3(offset.Value.x, DropHeight, offset.Value.y);
            // 場所を決めたときは、向きもそのまま（回すと、となりと重なることがある）
            Quaternion rotation = offset == null ? RandomYaw(piece.transform.rotation) : piece.transform.rotation;
            // 物の中心ではなく、物のいちばん下が底の少し上に来るようにする（2026-12-07）。
            // 前は中心を底の 2 cm 上に下ろしていたので、大きなにんじんの半分は、下のはしが底より下にめりこんだまま手をはなし、
            // うすい底の当たり判定をぬけて、コンロの上に落ちた（上から見た向きを回しても、上下の大きさは変わらない）
            spot.y += BelowPivot(piece);
            Flight.Begin(piece, spot, rotation, seconds: 0.7f, arcHeight: 0.12f, delay: delay, onLanded: () =>
            {
                if (cookable != null) inPan.Add(cookable);
                if (Heat > 0.3f) steam.Emit(Mathf.RoundToInt(4 + Heat * 2)); // ジュッ
            });
        }

        /// <summary>
        /// ピースを、皿の上へ飛ばしてのせる。slot は何番目か（0 から）。重ならないように、決まった場所に置く。
        /// slot が負なら、皿の真ん中のあたりのどこか（ばらばら）
        /// </summary>
        public void PutOnPlate(GameObject piece, float delay = 0, int slot = -1)
        {
            var cookable = piece.GetComponent<CookablePiece>();
            if (cookable != null) inPan.Remove(cookable);
            Vector3 spot = slot >= 0
                ? PlateSlot(slot)
                : RandomSpot(PlateCenter + Vector3.up * PlateFloorHeight, plateSpotRadius);
            // 皿が遠いほど、ゆっくり高く飛ばす（2026-11-24 に実物の台に合わせて、皿がフライパンから約 65 cm はなれた）。
            // 最後はゆっくり真上から下ろす（softLanding）。速いまま着くと、先にのっているピースを押しのけてしまう
            float distance = Vector3.Distance(piece.transform.position, spot);
            float seconds = 0.4f + distance * 0.8f, arcHeight = 0.08f + distance * 0.25f;
            Flight.Begin(piece, spot, LayFlat(piece.transform.rotation), seconds: seconds, arcHeight: arcHeight, delay: delay,
                softLanding: true, onLanded: () =>
                {
                    if (cookable != null && !onPlate.Contains(cookable)) onPlate.Add(cookable);
                    SettleOnPlate(piece);
                });
        }

        void HandleServe(ScreenEvent e)
        {
            var pieces = new List<CookablePiece>(inPan);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] != null) PutOnPlate(pieces[i].gameObject, i * 0.08f, slot: i);
            }
        }

        /// <summary>
        /// 皿の上の、slot 番目の置き場（少し上から落とす位置）。ひまわりの種の並び（黄金角）で、重ならないように円の中に広げる。
        /// 1 段に platePerLayer 個まで。それより多ければ、上の段に積む
        /// </summary>
        Vector3 PlateSlot(int slot)
        {
            int layer = slot / platePerLayer, index = slot % platePerLayer;
            float radius = plateLayoutRadius * Mathf.Sqrt((index + 0.5f) / platePerLayer);
            float angle = index * GoldenAngle + layer * 0.5f; // 上の段は、少し回して下の段のすき間にのせる
            Vector3 offset = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
            float height = PlateFloorHeight + layer * PlateLayerHeight + PlateDropHeight;
            return PlateCenter + offset + Vector3.up * height;
        }

        /// <summary>
        /// 皿に着いたピースを、落ち着かせる：ほかのピースとめりこんでも、強くはじき出さないようにし、
        /// 止まったら固定する（あとから来たピースに押されて、皿から落ちないように）
        /// </summary>
        void SettleOnPlate(GameObject piece)
        {
            var body = piece.GetComponent<Rigidbody>();
            if (body == null) return;
            body.maxDepenetrationVelocity = GentleDepenetration;
            StartCoroutine(FreezeWhenStill(body));
        }

        IEnumerator FreezeWhenStill(Rigidbody body)
        {
            float stillFor = 0, waited = 0;
            while (body != null && !body.isKinematic && waited < 2f)
            {
                bool still = body.linearVelocity.magnitude < 0.01f && body.angularVelocity.magnitude < 0.5f;
                stillFor = still ? stillFor + Time.deltaTime : 0;
                if (stillFor > 0.15f) break;
                waited += Time.deltaTime;
                yield return null;
            }
            if (body != null && !Flight.IsFlying(body.gameObject)) body.isKinematic = true; // 止まったので固定する
        }

        void HandleReset(ScreenEvent e)
        {
            sensorUntil = -1;
            PutBackNow();
            inPan.Clear();
            spilled.Clear();
            onPlate.Clear();
            Heat = 0;
            steam.Clear();
        }

        // ---------------- 焼く ----------------

        void Update()
        {
            inPan.RemoveAll(piece => piece == null); // 消えたピース（リセットなど）は数えない
            PickUpFallen();

            float fire = burner != null ? burner.Flame * HeatReachFactor() : 0; // 持ち上げてコンロからはなすと、熱くならない
            Heat = Mathf.Lerp(Heat, fire, 1 - Mathf.Exp(-Time.deltaTime / heatUpSeconds));
            if (fire == 0 && Heat < 0.02f) Heat = 0;

            foreach (var piece in inPan) piece.Cook(Time.deltaTime * Heat * cookPerSecondAtLevel1);

            // 湯気：熱いほど、ピースが多いほど（6 個でいっぱい）たくさん
            float fill = Mathf.Min(1, inPan.Count / 6f);
            KitchenParticles.SetRate(steam, steamPerSecond * Heat / 3 * fill);

            Hop();
        }

        /// <summary>熱いと、ピースがときどきピョンと跳ねる（油がはねる感じ）</summary>
        void Hop()
        {
            if (inPan.Count == 0 || Heat < 1) return;
            if (Random.value > hopsPerSecond * (Heat / 3) * Time.deltaTime) return;

            var piece = inPan[Random.Range(0, inPan.Count)];
            var body = piece.GetComponent<Rigidbody>();
            if (body == null || body.isKinematic) return;
            body.WakeUp();
            body.linearVelocity += Vector3.up * Random.Range(0.08f, 0.14f) + Random.insideUnitSphere * 0.02f;
            body.angularVelocity += Random.insideUnitSphere * 3f;
        }

        /// <summary>
        /// フライパンの中のピースを見る（フライパンの向きで。持ち上げて傾けていても使える）：
        ///   - ふちを越えて外へこぼれた → フライパンの中の物から外す（焼けなくなる）。本物どおり、台や皿の上に落ちる
        ///     （2026-12-07 ユーザー「いくら振っても落ちない」。前は、こぼれても中へもどしていた）
        ///   - ふちの内側なのに、底の下にいる → うすい底の当たり判定をぬけた（物理のまちがい）ので、中へもどす
        ///   - 台の下まで落ちた → 台の上にもどす
        /// </summary>
        void PickUpFallen()
        {
            float rimRadius = KitchenLayout.PanRadius / 1000f + FallenDepth;
            // こぼれたピースが、またフライパンの中にもどったら、中の物にもどす（焼ける）
            for (int i = spilled.Count - 1; i >= 0; i--)
            {
                var piece = spilled[i];
                if (piece == null) { spilled.RemoveAt(i); continue; }
                if (!IsInside(piece.transform.position, rimRadius) || Flight.IsFlying(piece.gameObject)) continue;
                spilled.RemoveAt(i);
                if (!inPan.Contains(piece)) inPan.Add(piece);
            }
            for (int i = inPan.Count - 1; i >= 0; i--)
            {
                var piece = inPan[i];
                var pieceBody = piece.GetComponent<Rigidbody>();
                if (pieceBody == null || pieceBody.isKinematic || Flight.IsFlying(piece.gameObject)) continue;
                Vector3 local = transform.InverseTransformPoint(piece.transform.position);
                Vector2 flat = new Vector2(local.x, local.z);
                if (flat.magnitude >= rimRadius || local.y > InsideHeight)
                {
                    inPan.RemoveAt(i); // こぼれた（跳ねて高く上がっているときも、いったん外す。落ちてきたら、もどす）
                    if (!spilled.Contains(piece)) spilled.Add(piece);
                    continue;
                }
                if (local.y > -FallenDepth) continue;
                Vector2 offset = Vector2.ClampMagnitude(flat, panSpotRadius);
                pieceBody.linearVelocity = Vector3.zero;
                pieceBody.angularVelocity = Vector3.zero;
                Vector3 back = transform.TransformPoint(new Vector3(offset.x, PanFloorHeight + DropHeight, offset.y));
                back += transform.up * BelowPivot(piece.gameObject);
                pieceBody.position = back;
                piece.transform.position = back;
            }
        }

        /// <summary>フライパンの中（ふちの内側で、底からふちの少し上まで）とみなす高さ（m。フライパンの向きで）</summary>
        const float InsideHeight = 0.045f;

        /// <summary>こぼれたピース（またフライパンにもどったら、中の物にもどす）</summary>
        readonly List<CookablePiece> spilled = new List<CookablePiece>();

        /// <summary>その位置が、フライパンの中か（傾けていても、フライパンの向きで見る）</summary>
        bool IsInside(Vector3 world, float rimRadius)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            return new Vector2(local.x, local.z).magnitude < rimRadius && local.y > -FallenDepth && local.y < InsideHeight;
        }

        /// <summary>フライパンの中の物でなくなったピースも、台の下まで落ちたら、台の上にもどす</summary>
        public static void CatchBelowTable(Rigidbody body)
        {
            if (body == null || body.isKinematic || body.position.y > -0.3f) return;
            Vector3 p = body.position;
            p.x = Mathf.Clamp(p.x, 0.05f, KitchenLayout.Width / 1000f - 0.05f);
            p.z = Mathf.Clamp(p.z, 0.05f, KitchenLayout.Depth / 1000f - 0.05f);
            p.y = 0.05f;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.position = p;
            body.transform.position = p;
        }

        /// <summary>物の原点から、物のいちばん下（当たり判定の下のはし）までの高さ（m）。当たり判定がなければ 0</summary>
        static float BelowPivot(GameObject piece)
        {
            float below = 0;
            foreach (var c in piece.GetComponentsInChildren<Collider>())
            {
                if (!c.enabled || c.isTrigger) continue;
                below = Mathf.Max(below, piece.transform.position.y - c.bounds.min.y);
            }
            return below;
        }

        // ---------------- 持つ（2026-12-07） ----------------
        // 持っているあいだは、手で動かす（kinematic。ぶつかっても止まらないので、PanPlacement で下の物より上を通す）。
        // 手をはなすと（12-07 ユーザー「はなすとすぐ落ちて、コンロにもどせない・いつも斜めになる」で直した）：
        //   - コンロの近く（五徳から 7 cm 以内）：五徳の上の元の位置へ、すっと吸いよせて置く（Placing）
        //   - ほかの所：まっすぐにもどしてから、ゆっくり下ろす（Lowering）。何かにふれたら、そこから本物の物理にまかせる（Free）
        //     → 皿にかかっていれば斜めになり、台のはしからはみ出していれば落ちる
        //   - はなしたときの勢いは残さない（どこかへすべっていかないように）
        // 物理で動いたあと、五徳の上にほぼまっすぐ止まったら、元の位置にぴったりもどして止める

        enum HoldState { Resting, Held, Placing, Lowering, Free, Tracked }

        /// <summary>はなした所が、五徳からこれだけ以内（m。横）なら、五徳の上へ吸いよせて置く</summary>
        const float BurnerSnapRadius = 0.07f;
        /// <summary>ゆっくり下ろす速さ（m/秒）</summary>
        const float LowerSpeed = 0.3f;
        /// <summary>
        /// カメラが見た本物のフライパンが、五徳からこれだけ以内（m。横）なら「コンロの上」（火が当たる・焼ける）とする（12-15）。
        /// 本物のコンロ（板。横 155・奥行き 170 mm くらい）の上なら、まん中からずれて置いても火が当たる。
        /// 12-15：はじめはこの中では五徳のまん中に寄せていたが、板の上で動かしてもついてこず「反応がすごい遅い」→ 本物の場所に置く
        /// </summary>
        public const float CameraSnapRadius = 0.10f;
        /// <summary>カメラが見た位置へ追いつくまでの時間（秒）のめやす（12-15。0.12 秒だと遅かった）</summary>
        const float CameraFollowSeconds = 0.06f;
        /// <summary>五徳のまん中からこれより近ければ、ぴったりまん中に置く（m。いつものように置いた＝Resting にもどす）</summary>
        const float CameraCenterRadius = 0.006f;

        [Header("物理（はなしたとき）")]
        [Tooltip("フライパンの重さ（kg）。柄の重さで、はしにのせると柄の方へかたむく")]
        [SerializeField] float panMass = 0.8f;
        [Tooltip("物理で動いたあと、五徳の上で、元の位置からこれだけ以内（m）に止まったら、元の位置にぴったりもどす")]
        [SerializeField] float snapDistance = 0.025f;

        Rigidbody body;
        PanPlacement placement;
        Vector3 restPosition;      // 五徳の上の位置（はじめの位置）
        Quaternion restRotation;
        Quaternion sensorRotation;
        float sensorUntil = -1;
        const float SensorTimeout = 0.6f; // 10 Hz。通信が止まれば水平に戻す
        public bool ReceivingTilt => Time.unscaledTime < sensorUntil;
        public const float MaxTilt = 75f;
        HoldState holdState = HoldState.Resting;
        Vector3 holdPosition;      // 手の位置（持っているとき）
        Vector3 trackTarget;       // カメラが見た本物のフライパンの、底の真ん中（12-15）
        Quaternion holdRotation;
        Vector3 lastVelocity;
        float lastShakeTime = -999;
        float stillSeconds;

        /// <summary>ピースを、フライパンの中の物から外す（マウスでつまみ上げたとき）</summary>
        public void Forget(CookablePiece piece)
        {
            inPan.Remove(piece);
            spilled.Remove(piece);
        }

        /// <summary>ピースを、フライパンの中の物にする（マウスでフライパンの上に放したとき）。焼ける・跳ねる</summary>
        public void Adopt(CookablePiece piece)
        {
            if (piece != null && !inPan.Contains(piece)) inPan.Add(piece);
        }

        /// <summary>その位置が、フライパンの上（ふちの内側の真上）か</summary>
        public bool IsOverPan(Vector3 world)
        {
            Vector3 local = transform.InverseTransformPoint(world);
            return local.y > -0.01f && new Vector2(local.x, local.z).magnitude < KitchenLayout.PanInnerRadius / 1000f;
        }

        Transform plate;
        bool plateSearched;

        /// <summary>
        /// 皿の真ん中（台の上の面）。皿をマウスで動かしたら、動かした先（2026-12-07）。皿がなければ、決まった位置
        /// </summary>
        public Vector3 PlateCenter
        {
            get
            {
                if (!plateSearched)
                {
                    plateSearched = true;
                    var found = GameObject.Find("Plate");
                    if (found != null) plate = found.transform;
                }
                return plate != null ? plate.position : KitchenLayout.PlateCenter;
            }
        }

        /// <summary>中のピースが跳ねるほど振った（強さ 0〜1）。StoveItemsView の野菜も跳ねる</summary>
        public event System.Action<float> Shaken;

        /// <summary>持っているか</summary>
        public bool IsHeld => holdState == HoldState.Held;

        /// <summary>五徳の上に、元の位置で置いてあるか（持っていない・落ちている途中でもない）</summary>
        public bool IsResting => holdState == HoldState.Resting;

        /// <summary>五徳の上の位置（底の真ん中）</summary>
        public Vector3 RestPosition => restPosition;

        /// <summary>五徳の上の向き</summary>
        public Quaternion RestRotation => restRotation;

        /// <summary>
        /// フライパンを持つ・動かす。position は底の真ん中の位置、rotation は向き（傾き）。
        /// 毎フレーム呼んでよい。フライパンは、そこへなめらかに（速すぎないように）追いかける。
        /// 下に物があるときは、それより上を通す（めりこまないように）
        /// </summary>
        public void Hold(Vector3 position, Quaternion rotation)
        {
            if (holdState != HoldState.Held)
            {
                body.isKinematic = true;
                body.useGravity = false;
                lastVelocity = Vector3.zero;
            }
            holdState = HoldState.Held;
            position.y = Mathf.Max(position.y, placement.FootprintTop(position, rotation) + 0.01f);
            holdPosition = position;
            holdRotation = rotation;
        }

        // M5 の pitch と roll は各軸の水平面からの傾斜角。合成角は tilt を使う。
        // 奥は +Z、右は +X。カメラの位置とマウスの操作は変更しない。
        void HandleTilt(ScreenEvent e)
        {
            if (!e.Tilt.HasValue || !e.Pitch.HasValue || !e.Roll.HasValue) return;
            float angle = e.Tilt.Value, pitch = e.Pitch.Value, roll = e.Roll.Value;
            if (!(angle >= 0 && angle <= 180 && Mathf.Abs(pitch) <= 90 && Mathf.Abs(roll) <= 90)) return;
            Vector3 axis = new Vector3(Mathf.Sin(pitch * Mathf.Deg2Rad), 0, -Mathf.Sin(roll * Mathf.Deg2Rad));
            sensorRotation = axis.sqrMagnitude < 1e-6f ? restRotation :
                Quaternion.AngleAxis(Mathf.Min(angle, MaxTilt), axis.normalized) * restRotation;
            sensorUntil = Time.unscaledTime + SensorTimeout;
        }

        /// <summary>
        /// コンロのカメラが見た本物のフライパンの場所（底の真ん中。高さは使わない）へ、Unity のフライパンを動かす（12-15）。
        /// 毎回呼んでよい。五徳から 10 cm 以内（本物のコンロの上）なら五徳の上にのせる（火が当たる・焼ける）。ほかの所なら、下の物（天板・台・まな板）の上に置く。
        /// 傾きは M5 から受け取る。マウスで持っているあいだは、マウスが優先
        /// </summary>
        public void FollowCamera(Vector3 seen)
        {
            if (holdState == HoldState.Held) return;
            var flat = new Vector2(seen.x - restPosition.x, seen.z - restPosition.z);
            Vector3 target;
            if (flat.magnitude < CameraCenterRadius) target = restPosition;
            else
            {
                target = new Vector3(seen.x, 0, seen.z);
                target.y = placement.FootprintTop(target, restRotation); // コンロの上なら五徳の上、外なら天板・台・まな板の上
            }
            trackTarget = target;
            if (holdState == HoldState.Resting && target == restPosition) return; // もう五徳の上にある
            if (holdState != HoldState.Tracked)
            {
                if (!body.isKinematic)
                {
                    body.linearVelocity = Vector3.zero;
                    body.angularVelocity = Vector3.zero;
                }
                body.isKinematic = true;
                body.useGravity = false;
                holdState = HoldState.Tracked;
            }
        }

        /// <summary>カメラが止まった：五徳の上（いつもの場所）へもどす（12-15）</summary>
        public void StopFollowingCamera()
        {
            if (holdState != HoldState.Tracked) return;
            if (ReceivingTilt) trackTarget = restPosition;
            else holdState = HoldState.Placing;
        }

        /// <summary>カメラが見た場所へ動かしているか（五徳の上に着いて止まったら false）</summary>
        public bool IsFollowingCamera => holdState == HoldState.Tracked;

        /// <summary>手をはなす。コンロの近くなら五徳の上へ置く。ほかの所なら、まっすぐにしてゆっくり下ろし、ふれたら物理にまかせる</summary>
        public void Release()
        {
            if (holdState != HoldState.Held) return;
            lastVelocity = Vector3.zero;
            Vector3 here = body.position;
            var flat = new Vector2(here.x - restPosition.x, here.z - restPosition.z);
            holdState = flat.magnitude < BurnerSnapRadius ? HoldState.Placing : HoldState.Lowering;
        }

        /// <summary>物理にまかせる（重力で落ちる・ぶつかる）。勢いは 0 から</summary>
        void LetGo()
        {
            holdState = HoldState.Free;
            stillSeconds = 0;
            body.isKinematic = false;
            body.useGravity = true;
            body.linearVelocity = Vector3.zero;
            body.angularVelocity = Vector3.zero;
            body.WakeUp();
        }

        /// <summary>すぐに五徳の上にもどす（reset・台から落ちたとき）</summary>
        void PutBackNow()
        {
            if (holdState == HoldState.Resting && body.position == restPosition) return;
            holdState = HoldState.Resting;
            if (!body.isKinematic)
            {
                body.linearVelocity = Vector3.zero;
                body.angularVelocity = Vector3.zero;
            }
            body.isKinematic = true;
            body.useGravity = false;
            body.position = restPosition;
            body.rotation = restRotation;
            transform.SetPositionAndRotation(restPosition, restRotation);
            lastVelocity = Vector3.zero;
        }

        void FixedUpdate()
        {
            // カメラなしでも五徳の上で傾けられる。手で持っている間は Hold を優先。
            if (holdState == HoldState.Resting && ReceivingTilt && sensorRotation != restRotation)
            {
                trackTarget = restPosition;
                holdState = HoldState.Tracked;
            }
            if (holdState == HoldState.Held) MoveHeld();
            else if (holdState == HoldState.Placing) PlaceOnBurner();
            else if (holdState == HoldState.Lowering) LowerDown();
            else if (holdState == HoldState.Free) WatchFree();
            else if (holdState == HoldState.Tracked) MoveTracked();
            // カメラで動かしているあいだは、野菜の置き場・塩こしょうの落ちる所なども、いっしょにずらす（12-15）
            KitchenLayout.PanOffset = holdState == HoldState.Tracked ? body.position - restPosition : Vector3.zero;
        }

        /// <summary>
        /// カメラが見た場所へ、なめらかに動かす（12-15）。下の物（五徳・天板・まな板など）にめりこまないよう、その上を通す。
        /// 五徳の上に着いたら、いつものように置いた（Resting）ことにする
        /// </summary>
        void MoveTracked()
        {
            float dt = Time.fixedDeltaTime;
            float k = 1 - Mathf.Exp(-dt / CameraFollowSeconds);
            Vector3 current = body.position;
            Quaternion targetRotation = ReceivingTilt ? sensorRotation : restRotation;
            Quaternion rotation = Quaternion.RotateTowards(body.rotation, targetRotation, 360f * dt);
            Vector3 next = Vector3.MoveTowards(current, Vector3.Lerp(current, trackTarget, k), holdMaxSpeed * dt);
            if (Vector3.Distance(next, trackTarget) < 0.0005f) next = trackTarget;
            next.y = Mathf.Max(next.y, placement.FootprintTop(next, rotation, includeTilt: true));
            body.MovePosition(next);
            body.MoveRotation(rotation);
            WakePieces();
            if (next == restPosition && trackTarget == restPosition && rotation == restRotation)
            {
                holdState = HoldState.Resting;
                body.MovePosition(restPosition);
                body.MoveRotation(restRotation);
            }
        }

        /// <summary>五徳の上の元の位置へ、すっと置く（横に動かしてから、まっすぐ下ろす。五徳の爪にめりこまないように）</summary>
        void PlaceOnBurner()
        {
            float dt = Time.fixedDeltaTime;
            Vector3 current = body.position;
            var flat = new Vector2(current.x - restPosition.x, current.z - restPosition.z);
            Vector3 aim = flat.magnitude > 0.002f
                ? new Vector3(restPosition.x, Mathf.Max(current.y, restPosition.y + 0.015f), restPosition.z)
                : restPosition;
            float k = 1 - Mathf.Exp(-dt / 0.03f);
            Vector3 next = Vector3.MoveTowards(current, Vector3.Lerp(current, aim, k), 0.6f * dt);
            if (Vector3.Distance(next, aim) < 0.0003f) next = aim;
            Quaternion nextRotation = Quaternion.RotateTowards(body.rotation, restRotation, 240f * dt);
            body.MovePosition(next);
            body.MoveRotation(nextRotation);
            WakePieces();
            if (next == restPosition && Quaternion.Angle(nextRotation, restRotation) < 0.3f)
            {
                holdState = HoldState.Resting;
                body.MovePosition(restPosition);
                body.MoveRotation(restRotation);
            }
        }

        /// <summary>
        /// まっすぐにもどしてから、ゆっくり下ろす。下の物（当たり判定のある物）にふれたら、そこから物理にまかせる。
        /// ふれた所で手をはなすので、ささえが足りなければ（はしにかかっている・皿にのりかけている）、そこからかたむく・落ちる
        /// </summary>
        void LowerDown()
        {
            float dt = Time.fixedDeltaTime;
            WakePieces();
            float angle = Quaternion.Angle(body.rotation, restRotation);
            if (angle > 0.5f)
            {
                body.MoveRotation(Quaternion.RotateTowards(body.rotation, restRotation, 240f * dt)); // まず、まっすぐに
                return;
            }
            float step = LowerSpeed * dt;
            if (body.SweepTest(Vector3.down, out RaycastHit hit, step + 0.002f, QueryTriggerInteraction.Ignore))
            {
                Vector3 touching = body.position + Vector3.down * Mathf.Max(0, hit.distance - 0.0005f);
                body.position = touching;
                transform.position = touching;
                LetGo();
                return;
            }
            body.MovePosition(body.position + Vector3.down * step);
            if (body.position.y < restPosition.y - 0.6f) PutBackNow(); // 下に何もなかった
        }

        /// <summary>持っているフライパンを、手の位置へ動かす。すばやく振ったら、中のピースを跳ねさせる</summary>
        void MoveHeld()
        {
            float dt = Time.fixedDeltaTime;
            // 手の位置へ、なめらかに。速すぎないように（中のピースが、うすい底をぬけないように）
            float k = 1 - Mathf.Exp(-dt / Mathf.Max(holdFollowSeconds / 3, 1e-4f));
            Vector3 current = body.position;
            Vector3 wanted = Vector3.Lerp(current, holdPosition, k);
            Vector3 next = Vector3.MoveTowards(current, wanted, holdMaxSpeed * dt);
            Quaternion nextRotation = Quaternion.RotateTowards(body.rotation, Quaternion.Slerp(body.rotation, holdRotation, k), 360f * dt);
            body.MovePosition(next);
            body.MoveRotation(nextRotation);
            WakePieces();

            // すばやく横にゆさぶったら、中のピースを跳ねさせる（チャーハンをあおるように）
            Vector3 velocity = (next - current) / dt;
            Vector3 acceleration = (velocity - lastVelocity) / dt;
            lastVelocity = velocity;
            float sideways = new Vector2(acceleration.x, acceleration.z).magnitude;
            if (sideways > shakeAcceleration && Time.time - lastShakeTime > shakeCooldown)
            {
                lastShakeTime = Time.time;
                Toss(Mathf.Clamp01(sideways / (shakeAcceleration * 3)), velocity);
            }
        }

        /// <summary>はなしたあと：台から落ちたら元にもどす。五徳の上に、ほぼまっすぐ止まったら、元の位置にぴったりもどす</summary>
        void WatchFree()
        {
            WakePieces();
            if (body.position.y < restPosition.y - 0.6f)
            {
                PutBackNow(); // 台から落ちて、床の下まで行った
                return;
            }
            bool still = body.linearVelocity.magnitude < 0.01f && body.angularVelocity.magnitude < 0.2f;
            stillSeconds = still ? stillSeconds + Time.fixedDeltaTime : 0;
            if (stillSeconds < 0.3f) return;
            bool onBurner = Vector3.Distance(body.position, restPosition) < snapDistance
                            && Quaternion.Angle(body.rotation, restRotation) < 8f;
            if (onBurner) PutBackNow();
        }

        /// <summary>フライパンが動いているあいだは、中のピースを起こしておく（ねむっていると、いっしょに動かない）</summary>
        void WakePieces()
        {
            foreach (var piece in inPan)
            {
                var pieceBody = piece != null ? piece.GetComponent<Rigidbody>() : null;
                if (pieceBody != null && !pieceBody.isKinematic) pieceBody.WakeUp();
            }
        }

        /// <summary>中のピースを、上へ跳ねさせる（strength 0〜1）。フライパンの動きの向きにも、少し飛ばす</summary>
        void Toss(float strength, Vector3 panVelocity)
        {
            foreach (var piece in inPan)
            {
                var pieceBody = piece != null ? piece.GetComponent<Rigidbody>() : null;
                if (pieceBody == null || pieceBody.isKinematic || Flight.IsFlying(piece.gameObject)) continue;
                pieceBody.WakeUp();
                pieceBody.linearVelocity += transform.up * Random.Range(0.45f, 0.8f) * (0.6f + 0.8f * strength)
                    + new Vector3(panVelocity.x, 0, panVelocity.z) * 0.35f; // 強く振ると、ふちを越えてこぼれる
                pieceBody.angularVelocity += Random.insideUnitSphere * 6f;
            }
            if (Heat > 0.3f) steam.Emit(Mathf.RoundToInt(3 + Heat * 2));
            Shaken?.Invoke(strength);
        }

        /// <summary>五徳からはなれるほど、熱がとどかない（1 → 0）</summary>
        float HeatReachFactor()
        {
            if (holdState == HoldState.Resting) return 1;
            // カメラで動かしているときは、本物のコンロの上（五徳から 10 cm 以内）にあれば火が当たる（12-15）
            if (holdState == HoldState.Tracked
                && new Vector2(transform.position.x - restPosition.x, transform.position.z - restPosition.z).magnitude < CameraSnapRadius
                && transform.position.y < restPosition.y + 0.01f) return 1;
            float away = Vector3.Distance(transform.position, restPosition);
            return 1 - Mathf.Clamp01((away - 0.005f) / Mathf.Max(heatReach, 1e-4f));
        }

        /// <summary>
        /// フライパンの当たり判定を、重さを付けて動かせる形（凸の形の組み合わせ）に作りかえる。
        /// GLB の形どおりの当たり判定（凹んだ形）は、重力で落ちる物には使えないので止める。
        ///   底：厚さ 3.5 mm の円板（上の面が、ピースののる面）／かべ：外へかたむいた板 20 枚／柄：細長い箱
        /// </summary>
        void BuildPhysicsShape()
        {
            foreach (var meshCollider in GetComponentsInChildren<MeshCollider>()) meshCollider.enabled = false;

            var root = new GameObject("PanPhysics").transform;
            root.SetParent(transform, false);
            physicsRoot = root.gameObject;

            // 底（凸の円板）
            var bottom = new GameObject("Bottom");
            bottom.transform.SetParent(root, false);
            bottom.AddComponent<MeshCollider>().sharedMesh = DiscMesh(0.065f, 0.072f, PanFloorHeight, 24);
            bottom.GetComponent<MeshCollider>().convex = true;

            // かべ：底のはし（半径 70 mm・高さ 2 mm）から、ふち（半径 90 mm・高さ 34.5 mm）まで
            const int walls = 20;
            var from = new Vector2(0.070f, 0.002f);
            var to = new Vector2(KitchenLayout.PanRadius / 1000f, 0.0345f);
            Vector2 middle = (from + to) / 2;
            float length = Vector2.Distance(from, to) + 0.004f;
            float tilt = Mathf.Atan2(to.x - from.x, to.y - from.y) * Mathf.Rad2Deg; // 真上から外へ
            float width = 2 * Mathf.PI * middle.x / walls + 0.004f;
            const float thickness = 0.003f;
            for (int i = 0; i < walls; i++)
            {
                float angle = 360f * i / walls;
                var wall = new GameObject($"Wall {i + 1}");
                wall.transform.SetParent(root, false);
                Quaternion around = Quaternion.Euler(0, -angle, 0);
                Vector3 outward = around * Vector3.right;
                wall.transform.localRotation = around * Quaternion.Euler(0, 0, -tilt);
                wall.transform.localPosition = outward * (middle.x - thickness / 2) + Vector3.up * middle.y;
                wall.AddComponent<BoxCollider>().size = new Vector3(thickness, length, width);
            }

            // 柄
            if (placement.HandleReach > KitchenLayout.PanRadius / 1000f)
            {
                float start = KitchenLayout.PanRadius / 1000f - 0.005f;
                float handleLength = placement.HandleReach - start;
                float height = placement.HandleTop - placement.HandleBottom;
                var handle = new GameObject("Handle");
                handle.transform.SetParent(root, false);
                handle.transform.localRotation = Quaternion.LookRotation(placement.HandleDirection, Vector3.up);
                handle.transform.localPosition = placement.HandleDirection * (start + handleLength / 2)
                                                 + Vector3.up * (placement.HandleBottom + height / 2);
                handle.AddComponent<BoxCollider>().size = new Vector3(0.022f, height, handleLength);
            }

            body.mass = panMass;
            body.angularDamping = 0.3f;
            body.collisionDetectionMode = CollisionDetectionMode.ContinuousSpeculative;
        }

        /// <summary>
        /// 凸の円板の形（下の面の半径 bottomRadius・上の面の半径 topRadius・厚さ height。原点は下の面の真ん中）
        /// </summary>
        static Mesh DiscMesh(float bottomRadius, float topRadius, float height, int segments)
        {
            var vertices = new Vector3[segments * 2];
            for (int i = 0; i < segments; i++)
            {
                float a = 2 * Mathf.PI * i / segments;
                var direction = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                vertices[i] = direction * bottomRadius;
                vertices[segments + i] = direction * topRadius + Vector3.up * height;
            }
            var triangles = new System.Collections.Generic.List<int>();
            for (int i = 1; i < segments - 1; i++)
            {
                triangles.AddRange(new[] { 0, i + 1, i });                               // 下の面
                triangles.AddRange(new[] { segments, segments + i, segments + i + 1 });  // 上の面
            }
            for (int i = 0; i < segments; i++)
            {
                int a = i, b = (i + 1) % segments;
                triangles.AddRange(new[] { a, b, segments + a, b, segments + b, segments + a }); // 横
            }
            var mesh = new Mesh { name = "PanBottomCollider", vertices = vertices, triangles = triangles.ToArray() };
            mesh.RecalculateBounds();
            return mesh;
        }

        // ---------------- 小さな計算 ----------------

        /// <summary>center のまわり radius の円の中の、どこか 1 か所（少し上から落とす）</summary>
        static Vector3 RandomSpot(Vector3 center, float radius)
        {
            Vector2 offset = Random.insideUnitCircle * radius;
            return center + new Vector3(offset.x, DropHeight, offset.y);
        }

        /// <summary>今の向きのまま、上から見た向きだけ、ばらばらに回す</summary>
        static Quaternion RandomYaw(Quaternion rotation)
        {
            return Quaternion.Euler(0, Random.Range(0f, 360f), 0) * rotation;
        }

        /// <summary>
        /// 輪切りを平らに寝かせた向き（上から見た向きは、ばらばら）。輪切りは、にんじんの長さの向き（ピースの X）が厚さの向き。
        /// その向きを、真上か真下の近いほうに向ける。
        /// 2026-11-30：フライパンの中で傾いていた向きのまま皿に着くと、ほかのピースによりかかって、すべって皿から落ちることがあった
        /// </summary>
        static Quaternion LayFlat(Quaternion rotation)
        {
            Vector3 axis = rotation * Vector3.right;
            Vector3 vertical = Vector3.Dot(axis, Vector3.up) >= 0 ? Vector3.up : Vector3.down;
            return RandomYaw(Quaternion.FromToRotation(axis, vertical) * rotation);
        }
    }
}
