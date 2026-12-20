using System;
using Omamagoto.Events;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスコンロの右のバーナー（フライパンをのせる方）。
    ///
    /// - fire：火の強さ（0=切、1=弱、2=中、3=強）に合わせて、炎口から青い炎を出す。前のつまみが、その強さの所まで回る
    ///   （「消」は 12 時〔真上〕の向き。右回りに回すほど強い。GasBurnerShape.KnobDegrees）。
    ///   angle（つまみの角度。度）も届いたら、本物のコンロのように、つまみをその角度まで回し、回した分だけ炎をなめらかに強くする
    ///   （15 度で弱火がつき、180 度で強火。GasBurnerShape.FlameAtAngle）。2026-12-01、境目は 2026-12-15 に変えた
    /// - 火がついた瞬間は、炎と光がボッと大きくなってから、元の大きさにもどる。火の粉がパッと四方へ飛ぶ
    /// - 中火・強火は、フライパンのまわりからオレンジの火の粉が舞い上がり、炎のまわりが青くにじんで光る（FireParticles。2026-12-08「もっと派手に」）
    /// - reset：火を消す
    ///
    /// 炎は、炎口ごとに立体の「円すいの膜」を 2 つ重ねる（2026-12-07）：小さくくっきりした明るい青の内炎と、ほとんど透明な外炎。
    /// 本物のガスの炎は、燃えている所がうすい円すいの膜で、ふちほど明るく見えるので、Assets/Shaders/GasFlameCone.shader でそう描く。
    /// 前は「十字に組んだ 2 枚の板」に絵を描いていて、板の形が見えて作り物っぽかった。火の強さは _GasFlameStrength でシェーダーに渡す。
    /// 炎の長さは、いつものカメラの角度でもフライパンのまわりから見えるように、本物より長くしてある。
    /// 火の音（FireSound）は、Ignited・LevelChanged を聞いて動く（火の強さの文字の表示 FireLevelHud は、12-07 から付けていない）。
    /// このコンポーネントは、バーナーの真ん中（天板の上面）に置く。
    /// </summary>
    public class GasBurnerView : MonoBehaviour
    {
        [SerializeField] EventRouter router;
        [Tooltip("外炎（大きく、ほとんど透明な膜）")]
        [SerializeField] Material flameMaterial;
        [Tooltip("内炎（小さくくっきりした、明るい青）")]
        [SerializeField] Material coreMaterial;
        [Tooltip("前のつまみ（回す所。前から見て Z のまわりに回す）")]
        [SerializeField] Transform knob;

        // 炎の形の値（2026-12-07）。シーンに保存しない（Inspector に出さない）で、ここで決める。
        // 前は SerializeField だったので、「キッチンを作り直す」をしないと、シーンに残った古い値（太さ 3.6 mm など）のままになり、
        // 炎が細い粒の列に見えた。
        // 本物のガスコンロ：炎口ごとに、くっきりした明るい青の内炎と、うすい青紫の外炎。外炎はとなりどうし重なって、
        // 輪のようにつながって見える。炎口から外へななめ上に出て、先は上へ曲がる（熱い気体は上へ行く）。
        /// <summary>火の強さ 0〜3 ごとの、炎の長さ（mm。フライパンがないとき。フライパンがあれば、底に当たって横へ広がる）</summary>
        // 12-07 ユーザー「強火もっと強くしていい」→ 12-08「火の演出をもっと派手に」で、さらに長く（前は 0, 9, 17, 40）
        static readonly float[] FlameLengthMm = { 0, 13, 28, 64 };
        /// <summary>外炎のいちばん太い所の太さ（mm）。炎口の間かく（約 7.4 mm）より少し太くして、となりと重ねる</summary>
        const float FlameWidthMm = 10f;  // 12-07 その 2：となりと大きく重ねて、帯に見えるように。12-08 さらに太く（前は 8.5）
        /// <summary>内炎の長さ・太さ（外炎に対する割合）</summary>
        static readonly Vector2 CoreRatio = new Vector2(0.28f, 0.42f);  // 内炎は小さく、くっきり（外炎の 3 割くらい）
        /// <summary>炎が出る向き（度。0 なら真横、90 なら真上）。先はシェーダーで、さらに上へ曲がる</summary>
        const float FlameUpAngle = 40;
        /// <summary>火の強さ 0〜3 ごとの、フライパンのふちの外へはみ出す炎の長さ（mm）。フライパンが五徳にのっているときだけ</summary>
        static readonly float[] SideFlameLengthMm = { 0, 4, 18, 58 };  // 12-08：強火はフライパンのふちより高く上がる（前は 0, 0, 5, 24）
        /// <summary>フライパンのふちの外へはみ出す炎の太さ（mm）</summary>
        const float SideFlameWidthMm = 13f;

        [Header("炎")]
        [Tooltip("火の強さが変わるときの速さ（秒）")]
        [SerializeField] float changeSeconds = 0.15f;

        // 火がつく瞬間（ボッ）。12-08：派手に（前は 1.8 倍・0.5 秒）。シーンに保存しない（作り直さなくても変わるように）
        /// <summary>火がついた瞬間に、炎と光が何倍まで大きくなるか</summary>
        const float IgnitionBoost = 2.6f;
        /// <summary>大きくなった炎が、元の大きさにもどるまでの時間（秒）</summary>
        const float IgnitionSeconds = 0.7f;
        // 炎の光（12-07：前の 0.012・0.35 は、フライパンの下が白い光の円になった。シーンに保存しない）。
        // 12-08：派手にするため強く。白くならないように、色を濃い青にした
        const float LightIntensity = 0.02f;
        const float LightRange = 0.3f;

        // 火の粉（中火・強火）と炎のにじみの、1 秒あたりの数（強火のとき）。12-08
        const float SparksPerSecond = 45f;
        const float GlowPerSecond = 40f;

        [Header("つまみ")]
        [Tooltip("つまみが回りきるまでの時間（秒）")]
        [SerializeField] float knobTurnSeconds = 0.25f;

        // フライパンの横の炎を置く所：底から 8 mm 上の、フライパンの外側（半径 78 mm）の少し外。
        // フライパンの外側の形（frying_pan.glb を直径 180 mm に縮めたもの）に合わせて、外へ 24 度かたむけて上へのばす
        const int SideFlameCount = 28;  // 12-08：ふえた（前は 20）
        const float SideFlameRadiusMm = 82;
        const float SideFlameTiltDegrees = 24;
        static float SideFlameHeightMm => KitchenLayout.TrivetTopZ - KitchenLayout.StoveTopZ + 8;

        static readonly int StrengthId = Shader.PropertyToID("_GasFlameStrength");
        static readonly int PanCenterId = Shader.PropertyToID("_GasPanCenter");
        static readonly int PanUpId = Shader.PropertyToID("_GasPanUp");
        static readonly int PanOnId = Shader.PropertyToID("_GasPanOn");

        Transform pan;        // フライパン（底の真ん中が原点）。炎をフライパンの形に沿って曲げるのに使う
        bool panSearched;

        Transform[] flames;
        Transform[] sideFlames;
        Light flameLight;
        ParticleSystem sparks;  // 火の粉（12-08）
        ParticleSystem glow;    // 炎のにじみ（12-08）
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
                float fade = Mathf.Exp(-secondsSinceIgnition / (IgnitionSeconds / 3));
                return 1 + (IgnitionBoost - 1) * fade;
            }
        }

        void Awake()
        {
            UseFlameMaterials();
            CreateFlames();
            CreateLight();
            CreateParticles();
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
            if (sparks != null) sparks.Clear();
            if (glow != null) glow.Clear();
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
                FireParticles.Burst(sparks, glow, transform.position, Mathf.Clamp01(Flame / 3)); // 火の粉がパッと飛ぶ（12-08）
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

        /// <summary>前のつまみ（マウスで回すときに、画面の位置を見る）</summary>
        public Transform Knob => knob;

        /// <summary>今の炎の大きさを、炎・光・つまみに映す</summary>
        void Apply()
        {
            SendPanToShader();
            float boost = IgnitionScale;
            float strength = Mathf.Clamp01(Flame / 3);
            // 強火ほど太く（勢いよくふくらむ）
            float width = FlameWidthMm * Mathf.Lerp(0.85f, 1.45f, strength * strength);
            ScaleFlames(flames, LengthAt(FlameLengthMm, Flame) * boost, width, flickerSpeed: 9f, uneven: false, strength);
            // フライパンのふちの外へはみ出す炎は、フライパンが五徳にのっているときだけ（ないときに出すと、宙に青い粒が浮く）
            ScaleFlames(sideFlames, LengthAt(SideFlameLengthMm, Flame) * boost * PanOnBurner(), SideFlameWidthMm * Mathf.Lerp(0.8f, 1.2f, strength),
                flickerSpeed: 6f, uneven: true, strength);

            // 火の強さをシェーダーへ（ゆらぎの強さ・色が変わる）
            Shader.SetGlobalFloat(StrengthId, Mathf.Clamp01(Flame / 3 * boost));

            // 炎の光：ゆっくりした大きなゆらぎと、速い小さなゆらぎを重ねる（本物のガスの炎の明るさは、細かくちらつく）
            float flicker = 0.88f + 0.08f * Mathf.PerlinNoise(Time.time * 3f, 0.3f) + 0.06f * Mathf.PerlinNoise(Time.time * 17f, 1.7f);
            flameLight.intensity = LightIntensity * Flame / 3 * boost * flicker;
            flameLight.enabled = Flame > 0.01f;

            // 火の粉は中火から（強火ほどたくさん）。炎のにじみは、火がついていればいつも（12-08）
            if (sparks != null) KitchenParticles.SetRate(sparks, SparksPerSecond * Mathf.Clamp01((Flame - 1.3f) / 1.7f) * boost);
            if (glow != null) KitchenParticles.SetRate(glow, Flame > 0.05f ? GlowPerSecond * Mathf.Lerp(0.35f, 1f, strength) * boost : 0);

            if (knob != null) knob.localRotation = Quaternion.Euler(0, 0, GasBurnerShape.KnobOffDegrees + GasBurnerShape.KnobTurnSign * knobAngle);
        }

        /// <summary>
        /// 炎の材質が、炎のシェーダー（GasFlameCone）でなければ、その場で作る（2026-12-07）。
        /// 「キッチンを作り直す」をしていない古いシーンでも、新しい炎で見えるように
        /// </summary>
        void UseFlameMaterials()
        {
            if (!GasFlameLook.IsFlameMaterial(flameMaterial)) flameMaterial = GasFlameLook.Create("GasFlame (再生中に作った)", core: false) ?? flameMaterial;
            if (!GasFlameLook.IsFlameMaterial(coreMaterial)) coreMaterial = GasFlameLook.Create("GasFlameCore (再生中に作った)", core: true) ?? coreMaterial;
            // シーンの材質が古い明るさのままでも、GasFlameLook の今の値にする（材質のファイルは変えないように、写しを使う。12-08）
            if (GasFlameLook.IsFlameMaterial(flameMaterial)) { flameMaterial = new Material(flameMaterial); GasFlameLook.ApplyOuter(flameMaterial); }
            if (GasFlameLook.IsFlameMaterial(coreMaterial)) { coreMaterial = new Material(coreMaterial); GasFlameLook.ApplyCore(coreMaterial); }
        }

        /// <summary>
        /// フライパンの位置と向きをシェーダーへ。炎がフライパンにめりこむ所は、シェーダーがフライパンの外側に沿って曲げる（2026-12-07）。
        /// フライパンがないシーン（テストなど）では曲げない
        /// </summary>
        void SendPanToShader()
        {
            if (!panSearched)
            {
                panSearched = true;
                var view = FindAnyObjectByType<PanView>();
                if (view != null) pan = view.transform;
            }
            Shader.SetGlobalFloat(PanOnId, pan != null ? 1 : 0);
            if (pan == null) return;
            Shader.SetGlobalVector(PanCenterId, pan.position);
            Shader.SetGlobalVector(PanUpId, pan.up);
        }

        /// <summary>フライパンが五徳の上にのっているか（1 = のっている、0 = ない。持ち上げると、だんだん 0）</summary>
        float PanOnBurner()
        {
            if (pan == null) return 0;
            // 五徳の上（いつもの場所）から。横は、本物のコンロの上（10 cm 以内）なら五徳の上とみなす（カメラで動かしたとき。12-15）
            Vector3 offset = pan.position - KitchenLayout.PanRestBottomCenter;
            float away = Mathf.Abs(offset.y) + Mathf.Max(0, new Vector2(offset.x, offset.z).magnitude - PanView.CameraSnapRadius);
            float tilt = Vector3.Angle(pan.up, Vector3.up);
            return (1 - Mathf.Clamp01((away - 0.008f) / 0.02f)) * (1 - Mathf.Clamp01((tilt - 4) / 8));
        }

        /// <summary>炎の長さ・太さ（mm）を、炎の 1 つずつに映す。1 つずつ、ちがう速さで少しゆれる</summary>
        static void ScaleFlames(Transform[] ring, float lengthMm, float widthMm, float flickerSpeed, bool uneven, float strength)
        {
            for (int i = 0; i < ring.Length; i++)
            {
                // 炎口ごとに大きさが少しちがう（本物も、炎口ごとに少しちがう）。長さは、ほんの少しだけゆっくりゆれる
                // 強火ほど、長さのゆれが大きく速い（勢いよく燃える）。弱火は落ち着いている
                float speed = flickerSpeed * Mathf.Lerp(0.15f, 0.6f, strength);
                float swing = Mathf.Lerp(0.1f, 0.45f, strength * strength);
                float flicker = (0.85f + 0.3f * Hash01(i)) * (1 - swing / 2 + swing * Mathf.PerlinNoise(Time.time * speed, i * 0.37f));
                if (!uneven)
                {
                    // 炎口の炎（12-07 その 2「均等で作り物っぽい」）：1 本ずつの長さを大きくばらつかせ（0.7〜1.25 倍）、
                    // 輪のまわりを、となりどうしつながった波がゆっくり回る（ある所は高く、ある所は低く。時間で変わる）
                    float a = 2 * Mathf.PI * i / ring.Length;
                    float wave = Mathf.PerlinNoise(Mathf.Cos(a) * 1.3f + Time.time * Mathf.Lerp(0.2f, 0.7f, strength),
                                                   Mathf.Sin(a) * 1.3f + Time.time * 0.23f);
                    flicker *= (0.7f + 0.55f * Hash01(i + 300)) * Mathf.Lerp(0.6f, 1.3f, wave);
                }
                if (uneven)
                {
                    // フライパンの横から出る炎は、等間隔に均等には出ない。出たり引っこんだりして、長さもばらばら（12-07）。
                    // 弱めの火ではところどころだけ、強火ほどたくさん顔を出す
                    float peek = Mathf.PerlinNoise(Time.time * Mathf.Lerp(0.35f, 0.9f, strength) + i * 7.3f, i * 2.1f);
                    float threshold = Mathf.Lerp(0.5f, 0.2f, strength);
                    flicker *= Mathf.Clamp01((peek - threshold) / 0.3f) * (0.5f + 0.9f * Hash01(i + 100));
                }
                ring[i].localScale = new Vector3(widthMm, lengthMm * flicker, widthMm) / 1000f;
                ring[i].gameObject.SetActive(lengthMm > 0.5f);
            }
        }

        /// <summary>番号から決まる 0〜1 のばらつき（炎ごとの大きさのちがい）</summary>
        static float Hash01(int i) => Mathf.Repeat(Mathf.Sin(i * 12.9898f + 78.233f) * 43758.5453f, 1f);

        /// <summary>火の強さ（0〜3 の小数）のときの、表の値。あいだの値は、となりの段からなめらかに決める</summary>
        static float LengthAt(float[] table, float level)
        {
            int below = Mathf.Clamp(Mathf.FloorToInt(level), 0, table.Length - 1);
            int above = Mathf.Min(below + 1, table.Length - 1);
            return Mathf.Lerp(table[below], table[above], level - below);
        }

        /// <summary>炎を 2 つの輪に置く：炎口の 1 つずつと、フライパンの横。炎の形は Y の向きに長さ 1</summary>
        void CreateFlames()
        {
            Mesh outer = LatheMesh("FlameOuter", OuterRadius);
            Mesh inner = LatheMesh("FlameInner", InnerRadius);
            flames = CreateFlameRing("Flame", outer, inner, GasBurnerShape.PortCount,
                GasBurnerShape.PortRadius, GasBurnerShape.PortHeight, upAngle: FlameUpAngle);
            sideFlames = CreateFlameRing("SideFlame", outer, inner, SideFlameCount,
                SideFlameRadiusMm, SideFlameHeightMm, upAngle: 90 - SideFlameTiltDegrees);
        }

        /// <summary>外炎の太さ（高さ 0〜1 での半径。太さ 1 のとき）：根もとは少し細く、3 割くらいの所がいちばん太く、先がとがる</summary>
        static float OuterRadius(float y) => 0.5f * (0.5f + 0.5f * Mathf.SmoothStep(0, 1, y / 0.35f)) * Mathf.Sqrt(Mathf.Max(0, 1 - Mathf.Pow(y, 2.2f)));
        // 12-07 その 2：先がとがった形（のこぎりの歯のように見えた）をやめて、先が丸い、ふくらんだ形にした（先はシェーダーでぼかして消す）

        /// <summary>内炎の太さ：根もとから先へ、まっすぐ細くなる円すい</summary>
        static float InnerRadius(float y) => 0.5f * (1 - y);

        /// <summary>高さ 0〜1 の、まわりを回して作る形（Y の向きに長さ 1。uv.y が高さ）。先は 1 点に集める</summary>
        static Mesh LatheMesh(string name, System.Func<float, float> radius)
        {
            const int segments = 18, rings = 12;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var uvs = new System.Collections.Generic.List<Vector2>();
            var triangles = new System.Collections.Generic.List<int>();
            for (int r = 0; r <= rings; r++)
            {
                float y = (float)r / rings;
                float rad = r == rings ? 0 : radius(y);
                for (int s = 0; s <= segments; s++)
                {
                    float a = 2 * Mathf.PI * s / segments;
                    vertices.Add(new Vector3(Mathf.Cos(a) * rad, y, Mathf.Sin(a) * rad));
                    uvs.Add(new Vector2((float)s / segments, y));
                }
            }
            for (int r = 0; r < rings; r++)
            {
                for (int s = 0; s < segments; s++)
                {
                    int a = r * (segments + 1) + s, b = a + segments + 1;
                    triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            // シェーダーで、フライパンに沿って形を曲げる（外へ広げる）ので、見えなくならないように、囲む箱を大きめにする
            mesh.bounds = new Bounds(new Vector3(0, 0.5f, 0), Vector3.one * 30f);
            return mesh;
        }

        /// <summary>半径 radiusMm・高さ heightMm の輪に、外を向いた炎（外炎＋内炎）を count 個置く。upAngle は上を向く角度（0 なら真横、90 なら真上）</summary>
        Transform[] CreateFlameRing(string name, Mesh outerMesh, Mesh innerMesh, int count, float radiusMm, float heightMm, float upAngle)
        {
            var ring = new Transform[count];
            for (int i = 0; i < count; i++)
            {
                // フライパンの横の炎は、等間隔にしない（少しずつずらす。12-07）
                float jitter = name == "SideFlame" ? (Hash01(i + 50) - 0.5f) * 0.8f : 0f;
                float angle = 360f * (i + jitter) / count * Mathf.Deg2Rad;
                Vector3 outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                // 炎ごとに、上を向く角度と、横の向きを少しずつかえる（全部が同じ向きだと、作り物に見える。12-07 その 2）
                float tilt = upAngle + (Hash01(i + 700) - 0.5f) * 14f;
                Vector3 direction = Vector3.Slerp(outward, Vector3.up, tilt / 90f);
                direction = Quaternion.AngleAxis((Hash01(i + 900) - 0.5f) * 12f, Vector3.up) * direction;

                var flame = new GameObject($"{name} {i + 1}");
                flame.transform.SetParent(transform, false);
                flame.transform.localPosition = (outward * radiusMm + Vector3.up * heightMm) / 1000f;
                flame.transform.localRotation = Quaternion.FromToRotation(Vector3.up, direction);
                AddShape(flame.transform, "Outer", outerMesh, flameMaterial, Vector3.one);
                if (coreMaterial != null) AddShape(flame.transform, "Inner", innerMesh, coreMaterial, new Vector3(CoreRatio.y, CoreRatio.x, CoreRatio.y));
                ring[i] = flame.transform;
            }
            return ring;
        }

        /// <summary>炎の形（外炎・内炎）を 1 つ置く</summary>
        static void AddShape(Transform parent, string name, Mesh mesh, Material material, Vector3 scale)
        {
            var shape = new GameObject(name);
            shape.transform.SetParent(parent, false);
            shape.transform.localScale = scale;
            shape.AddComponent<MeshFilter>().sharedMesh = mesh;
            var meshRenderer = shape.AddComponent<MeshRenderer>();
            meshRenderer.sharedMaterial = material;
            meshRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            meshRenderer.receiveShadows = false;
        }

        /// <summary>火の粉（フライパンの横の炎のあたりから舞い上がる）と、炎のにじみ（炎口のあたり）を作る（12-08）</summary>
        void CreateParticles()
        {
            var sparkMaterial = FireParticles.CreateMaterial("FireSpark (再生中に作った)", new Color(1f, 0.7f, 0.35f), brightness: 6f);
            var glowMaterial = FireParticles.CreateMaterial("FireGlow (再生中に作った)", new Color(0.15f, 0.35f, 1f), brightness: 1.2f);
            if (sparkMaterial != null)
                sparks = FireParticles.CreateSparks(transform, sparkMaterial, Vector3.up * SideFlameHeightMm / 1000f, SideFlameRadiusMm / 1000f);
            if (glowMaterial != null)
                glow = FireParticles.CreateGlow(transform, glowMaterial, Vector3.up * GasBurnerShape.PortHeight / 1000f, GasBurnerShape.PortRadius / 1000f + 0.01f);
        }

        /// <summary>炎の光：フライパンの底や五徳、天板が、青く照らされる</summary>
        void CreateLight()
        {
            var lightObject = new GameObject("FlameLight");
            lightObject.transform.SetParent(transform, false);
            lightObject.transform.localPosition = new Vector3(0, 0.022f, 0);
            flameLight = lightObject.AddComponent<Light>();
            flameLight.type = LightType.Point;
            flameLight.color = new Color(0.2f, 0.4f, 1f);
            flameLight.range = LightRange;
            flameLight.shadows = LightShadows.None;
        }
    }
}
