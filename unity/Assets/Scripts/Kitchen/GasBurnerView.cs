using System;
using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスコンロの右のバーナー（フライパンをのせる方）。
    ///
    /// - fire：火の強さ（0=切、1=弱、2=中、3=強）に合わせて、炎口から青い炎を出す。前のつまみが、その強さの所まで回る
    ///   （「消」は 3 時の向き。右回りに回すほど強い。GasBurnerShape.KnobDegrees）。
    ///   angle（つまみの角度。度）も届いたら、本物のコンロのように、つまみをその角度まで回し、回した分だけ炎をなめらかに強くする
    ///   （15 度で弱火がつき、180 度で強火。GasBurnerShape.FlameAtAngle）。2026-12-01、境目は 2026-12-15 に変えた
    /// - 火がついた瞬間は、炎と光がボッと大きくなってから、元の大きさにもどる
    /// - reset：火を消す
    ///
    /// 炎は、炎口ごとに「十字に組んだ 2 枚の板」に炎の画像を貼ったもの。少しずつゆらす。
    /// 炎の長さは、いつものカメラの角度でもフライパンのまわりから見えるように、本物より長くしてある。
    /// 火の強さの表示（FireLevelHud）と音（FireSound）は、Ignited・LevelChanged を聞いて動く。
    /// このコンポーネントは、バーナーの真ん中（天板の上面）に置く。
    /// </summary>
    public class GasBurnerView : MonoBehaviour
    {
        [SerializeField] EventRouter router;
        [SerializeField] Material flameMaterial;
        [Tooltip("前のつまみ（回す所。前から見て Z のまわりに回す）")]
        [SerializeField] Transform knob;

        [Header("炎")]
        [Tooltip("火の強さ 0〜3 ごとの、炎の長さ（mm）。見やすいように、本物より長くしてある")]
        [SerializeField] float[] flameLengthMm = { 0, 12, 24, 42 };
        [Tooltip("炎の太さ（mm）")]
        [SerializeField] float flameWidthMm = 3.6f;
        [Tooltip("炎が上を向く角度（度）。0 なら真横に出る")]
        [SerializeField] float flameUpAngle = 25;
        [Tooltip("火の強さが変わるときの速さ（秒）")]
        [SerializeField] float changeSeconds = 0.15f;

        [Header("フライパンの横に上がる炎（中火・強火）")]
        [Tooltip("火の強さ 0〜3 ごとの、フライパンの横をなめるように上がる炎の長さ（mm）。弱火では出さない")]
        [SerializeField] float[] sideFlameLengthMm = { 0, 0, 16, 36 };
        [Tooltip("フライパンの横の炎の太さ（mm）")]
        [SerializeField] float sideFlameWidthMm = 10f;

        [Header("火がつく瞬間（ボッ）")]
        [Tooltip("火がついた瞬間に、炎と光が何倍まで大きくなるか")]
        [SerializeField] float ignitionBoost = 1.8f;
        [Tooltip("大きくなった炎が、元の大きさにもどるまでの時間（秒）")]
        [SerializeField] float ignitionSeconds = 0.5f;
        [Header("光")]
        [Tooltip("強火のときの、炎の光の強さ")]
        [SerializeField] float lightIntensity = 0.012f;
        [Tooltip("炎の光が届く距離（m）")]
        [SerializeField] float lightRange = 0.35f;

        [Header("つまみ")]
        [Tooltip("つまみが回りきるまでの時間（秒）")]
        [SerializeField] float knobTurnSeconds = 0.25f;

        // フライパンの横の炎を置く所：底から 8 mm 上の、フライパンの外側（半径 78 mm）の少し外。
        // フライパンの外側の形（frying_pan.glb を直径 180 mm に縮めたもの）に合わせて、外へ 24 度かたむけて上へのばす
        const int SideFlameCount = 20;
        const float SideFlameRadiusMm = 82;
        const float SideFlameTiltDegrees = 24;
        static float SideFlameHeightMm => KitchenLayout.TrivetTopZ - KitchenLayout.StoveTopZ + 8;

        Transform[] flames;
        Transform[] sideFlames;
        Light flameLight;
        float knobAngle;      // つまみの今の角度（「消」から右回り）
        float targetKnob;     // つまみの角度の目標
        float targetFlame;    // 炎の大きさの目標（0〜3 の小数。angle が来ないときは Level と同じ）
        float secondsSinceIgnition = float.PositiveInfinity;

        /// <summary>火がついた瞬間（切 → 弱・中・強）</summary>
        public event Action Ignited;

        /// <summary>火の強さが変わったとき（0〜3）</summary>
        public event Action<int> LevelChanged;

        /// <summary>今の火の強さ（0〜3。イベントで届いた値）</summary>
        public int Level { get; private set; }

        /// <summary>炎の大きさ（0〜3 の小数。つまみの角度・Level に向かって、なめらかに変わる）。フライパンの温まり方に使う</summary>
        public float Flame { get; private set; }

        /// <summary>炎が見えているか</summary>
        public bool IsBurning => Flame > 0.05f;

        /// <summary>火がついた瞬間の、炎の大きくなり方（1 ならふつう。火がついた直後は ignitionBoost で、だんだん 1 にもどる）</summary>
        public float IgnitionScale
        {
            get
            {
                float fade = Mathf.Exp(-secondsSinceIgnition / (ignitionSeconds / 3));
                return 1 + (ignitionBoost - 1) * fade;
            }
        }

        void Awake()
        {
            CreateFlames();
            CreateLight();
            Apply();
        }

        void OnEnable()
        {
            router.OnFire += HandleFire;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnFire -= HandleFire;
            router.OnReset -= HandleReset;
        }

        void HandleFire(ScreenEvent e)
        {
            if (e.Angle != null)
            {
                // つまみの角度が届いた：その角度まで回し、回した分だけの炎にする
                float degrees = Mathf.Clamp(Mathf.Abs(e.Angle.Value), 0, GasBurnerShape.KnobMaxDegrees);
                int level = e.Level != null ? Mathf.Clamp(e.Level.Value, 0, 3) : GasBurnerShape.LevelAtAngle(degrees);
                targetKnob = degrees;
                targetFlame = level == 0 ? 0 : Mathf.Max(1, GasBurnerShape.FlameAtAngle(degrees));
                SetLevel(level);
                return;
            }
            if (e.Level == null) return;
            int next = Mathf.Clamp(e.Level.Value, 0, 3);
            targetKnob = GasBurnerShape.KnobDegrees[next];
            targetFlame = next;
            SetLevel(next);
        }

        /// <summary>reset：最初からやり直すので、炎もすぐ消す（つまみで消したときのように、ゆっくり小さくしない）</summary>
        void HandleReset(ScreenEvent e)
        {
            targetKnob = 0;
            targetFlame = 0;
            SetLevel(0);
            Flame = 0;
            secondsSinceIgnition = float.PositiveInfinity;
        }

        /// <summary>火の強さを変える。切から火をつけたときは、炎をすぐその強さにして、ボッと大きくする</summary>
        void SetLevel(int next)
        {
            if (next == Level) return;
            bool ignite = Level == 0 && next > 0;
            Level = next;
            if (ignite)
            {
                Flame = targetFlame > 0 ? targetFlame : next;
                secondsSinceIgnition = 0;
                Ignited?.Invoke();
            }
            LevelChanged?.Invoke(next);
        }

        void Update()
        {
            float k = 1 - Mathf.Exp(-Time.deltaTime / changeSeconds);
            Flame = Mathf.Lerp(Flame, targetFlame, k);
            if (targetFlame <= 0 && Flame < 0.05f) Flame = 0;
            secondsSinceIgnition += Time.deltaTime;

            float turn = 1 - Mathf.Exp(-Time.deltaTime / (knobTurnSeconds / 3));
            knobAngle = Mathf.Lerp(knobAngle, targetKnob, turn); // 0〜270 度なので、ふつうに近づける（LerpAngle だと 180 度より先で逆に回る）
            Apply();
        }

        /// <summary>つまみの今の角度（度。「消」＝3 時の向きから、前から見て右回り）</summary>
        public float KnobAngle => knobAngle;

        /// <summary>今の炎の大きさを、炎・光・つまみに映す</summary>
        void Apply()
        {
            float boost = IgnitionScale;
            float width = flameWidthMm * Mathf.Lerp(0.8f, 1.1f, Flame / 3);
            ScaleFlames(flames, LengthAt(flameLengthMm, Flame) * boost, width, flickerSpeed: 9f);
            ScaleFlames(sideFlames, LengthAt(sideFlameLengthMm, Flame) * boost, sideFlameWidthMm, flickerSpeed: 6f);

            flameLight.intensity = lightIntensity * Flame / 3 * boost * (0.9f + 0.1f * Mathf.PerlinNoise(Time.time * 12f, 0));
            flameLight.enabled = Flame > 0.01f;

            if (knob != null) knob.localRotation = Quaternion.Euler(0, 0, GasBurnerShape.KnobOffDegrees + GasBurnerShape.KnobTurnSign * knobAngle);
        }

        /// <summary>炎の長さ・太さ（mm）を、炎の 1 つずつに映す。1 つずつ、ちがう速さで少しゆれる</summary>
        static void ScaleFlames(Transform[] ring, float lengthMm, float widthMm, float flickerSpeed)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                float flicker = 0.85f + 0.3f * Mathf.PerlinNoise(Time.time * flickerSpeed, i * 1.7f);
                ring[i].localScale = new Vector3(widthMm, lengthMm * flicker, widthMm) / 1000f;
                ring[i].gameObject.SetActive(lengthMm > 0.5f);
            }
        }

        /// <summary>火の強さ（0〜3 の小数）のときの、表の値。あいだの値は、となりの段からなめらかに決める</summary>
        static float LengthAt(float[] table, float level)
        {
            int below = Mathf.Clamp(Mathf.FloorToInt(level), 0, table.Length - 1);
            int above = Mathf.Min(below + 1, table.Length - 1);
            return Mathf.Lerp(table[below], table[above], level - below);
        }

        /// <summary>炎を 2 つの輪に置く：炎口の 1 つずつと、フライパンの横。炎の形（板）は Y の向きに長さ 1</summary>
        void CreateFlames()
        {
            Mesh mesh = CrossedQuads();
            flames = CreateFlameRing("Flame", mesh, GasBurnerShape.PortCount,
                GasBurnerShape.PortRadius, GasBurnerShape.PortHeight, upAngle: flameUpAngle);
            sideFlames = CreateFlameRing("SideFlame", mesh, SideFlameCount,
                SideFlameRadiusMm, SideFlameHeightMm, upAngle: 90 - SideFlameTiltDegrees);
        }

        /// <summary>半径 radiusMm・高さ heightMm の輪に、外を向いた炎を count 個置く。upAngle は上を向く角度（0 なら真横、90 なら真上）</summary>
        Transform[] CreateFlameRing(string name, Mesh mesh, int count, float radiusMm, float heightMm, float upAngle)
        {
            var ring = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                float angle = 360f * i / count * Mathf.Deg2Rad;
                Vector3 outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                Vector3 direction = Vector3.Slerp(outward, Vector3.up, upAngle / 90f);

                var flame = new GameObject($"{name} {i + 1}");
                flame.transform.SetParent(transform, false);
                flame.transform.localPosition = (outward * radiusMm + Vector3.up * heightMm) / 1000f;
                flame.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction);
                flame.AddComponent<MeshFilter>().sharedMesh = mesh;
                var meshRenderer = flame.AddComponent<MeshRenderer>();
                meshRenderer.sharedMaterial = flameMaterial;
                meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                meshRenderer.receiveShadows = false;
                ring[i] = flame.transform;
            }
            return ring;
        }

        /// <summary>炎の光：フライパンの底や五徳、天板が、青く照らされる</summary>
        void CreateLight()
        {
            var lightObject = new GameObject("FlameLight");
            lightObject.transform.SetParent(transform, false);
            lightObject.transform.localPosition = new Vector3(0, 0.022f, 0);
            flameLight = lightObject.AddComponent<Light>();
            flameLight.type = LightType.Point;
            flameLight.color = new Color(0.35f, 0.55f, 1f);
            flameLight.range = lightRange;
            flameLight.shadows = LightShadows.None;
        }

        /// <summary>十字に組んだ 2 枚の板（幅 1・長さ 1。根もとが原点で、+Y へのびる）。どこから見ても炎の形に見える</summary>
        static Mesh CrossedQuads()
        {
            var vertices = new Vector3[8];
            var uvs = new Vector2[8];
            var normals = new Vector3[8];
            for (int plane = 0; plane < 2; plane++)
            {
                Vector3 side = plane == 0 ? Vector3.right : Vector3.forward;
                int v = plane * 4;
                vertices[v + 0] = -side * 0.5f;
                vertices[v + 1] = side * 0.5f;
                vertices[v + 2] = side * 0.5f + Vector3.up;
                vertices[v + 3] = -side * 0.5f + Vector3.up;
                uvs[v + 0] = new Vector2(0, 0);
                uvs[v + 1] = new Vector2(1, 0);
                uvs[v + 2] = new Vector2(1, 1);
                uvs[v + 3] = new Vector2(0, 1);
                for (int k = 0; k < 4; k++) normals[v + k] = Vector3.Cross(side, Vector3.up);
            }

            // 表と裏の両方から見えるように、三角を両向きに入れる
            int[] triangles =
            {
                0, 2, 1, 0, 3, 2, 0, 1, 2, 0, 2, 3,
                4, 6, 5, 4, 7, 6, 4, 5, 6, 4, 6, 7,
            };
            var mesh = new Mesh { name = "Flame", vertices = vertices, uv = uvs, normals = normals, triangles = triangles };
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
