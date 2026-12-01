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
    /// - reset：中を空にして、冷ます（ピースを消すのは、ピースを作った側。CarrotView など）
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

        const float PanFloorHeight = 0.0035f;   // フライパンの底の、焼く面の高さ（m。KitchenLayout.PanFloorZ と同じ）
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
        const float DropHeight = 0.02f;         // この高さまで飛ばして、そこから落とす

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
        }

        void OnEnable()
        {
            router.OnServe += HandleServe;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnServe -= HandleServe;
            router.OnReset -= HandleReset;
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
                : RandomSpot(KitchenLayout.PlateCenter + Vector3.up * PlateFloorHeight, plateSpotRadius);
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
            return KitchenLayout.PlateCenter + offset + Vector3.up * height;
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
            inPan.Clear();
            onPlate.Clear();
            Heat = 0;
            steam.Clear();
        }

        // ---------------- 焼く ----------------

        void Update()
        {
            inPan.RemoveAll(piece => piece == null); // 消えたピース（リセットなど）は数えない

            float fire = burner != null ? burner.Flame : 0;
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
