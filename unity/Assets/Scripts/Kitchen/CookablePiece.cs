using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 焼ける食材のピース。焼け具合（Doneness）が増えると、色とつやが変わる。
    ///
    /// 焼け具合：0 = 生、1 = ちょうど焼けた、1.4 までは焼けたまま、2.2 = まっ黒にこげた
    /// （three.js 版の採点と同じ目安：0.5 より下は生焼け、1.6 より上は焼きすぎ）
    ///
    /// 色は「生の色 × 焼けた色合い」なので、どの野菜でもそのまま使える（にんじん以外のモデルにも付けられる）。
    /// MeshRenderer のマテリアルは変えずに、ピースごとの色（MaterialPropertyBlock）で変える。
    ///
    /// 2026-12-07：子の形も全部焼く（まな板で切ったかけら・コンロの野菜は、入れ物の下に GLB の形がいくつもある）。
    /// GLB のマテリアル（glTFast）は、色の名前が baseColorFactor・つやが roughnessFactor なので、それにも合わせる
    /// （前は自分の MeshRenderer の _BaseColor だけで、まな板・コンロの野菜は焼いても色が変わらなかった）
    /// </summary>
    public class CookablePiece : MonoBehaviour
    {
        public const float Cooked = 1f;
        public const float BurningStarts = 1.4f;
        public const float Burnt = 2.2f;

        [Tooltip("焼けたとき、生の色にかける色（茶色っぽくする）")]
        [SerializeField] Color cookedTint = new Color(0.9f, 0.7f, 0.45f);
        [Tooltip("こげたときの色")]
        [SerializeField] Color burntColor = new Color(0.1f, 0.06f, 0.035f);

        /// <summary>焼く形 1 つ分（MeshRenderer の 1 つのマテリアル）</summary>
        struct Surface
        {
            public MeshRenderer Renderer;
            public int Index;
            public int ColorId;      // 色の名前（_BaseColor / baseColorFactor / _Color）。なければ -1
            public int GlossId;      // つやの名前（_Smoothness / roughnessFactor）。なければ -1
            public bool GlossIsRoughness;
            public Color RawColor;
            public float RawSmoothness;
        }

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int GltfColorId = Shader.PropertyToID("baseColorFactor");
        static readonly int LegacyColorId = Shader.PropertyToID("_Color");
        static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        static readonly int RoughnessId = Shader.PropertyToID("roughnessFactor");

        Surface[] surfaces;
        MaterialPropertyBlock block;

        /// <summary>焼け具合（0 = 生、1 = 焼けた、2.2 = こげた）</summary>
        public float Doneness { get; private set; }

        void Awake()
        {
            block = new MaterialPropertyBlock();
            Measure();
        }

        /// <summary>焼く形と、生の色・つやを測る（形がかわったら、もう一度呼ぶ）</summary>
        public void Measure()
        {
            block ??= new MaterialPropertyBlock(); // かくれた物に付けたときは Awake がまだ（お客さんの皿の料理。2026-12-21）
            var list = new System.Collections.Generic.List<Surface>();
            foreach (var meshRenderer in GetComponentsInChildren<MeshRenderer>(true))
            {
                Material[] materials = meshRenderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                {
                    Material m = materials[i];
                    var surface = new Surface { Renderer = meshRenderer, Index = i, ColorId = -1, GlossId = -1, RawColor = Color.white, RawSmoothness = 0.5f };
                    if (m != null)
                    {
                        foreach (int id in new[] { BaseColorId, GltfColorId, LegacyColorId })
                        {
                            if (!m.HasProperty(id)) continue;
                            surface.ColorId = id;
                            surface.RawColor = m.GetColor(id);
                            break;
                        }
                        if (m.HasProperty(SmoothnessId))
                        {
                            surface.GlossId = SmoothnessId;
                            surface.RawSmoothness = m.GetFloat(SmoothnessId);
                        }
                        else if (m.HasProperty(RoughnessId))
                        {
                            surface.GlossId = RoughnessId;
                            surface.GlossIsRoughness = true;
                            surface.RawSmoothness = 1 - m.GetFloat(RoughnessId);
                        }
                    }
                    list.Add(surface);
                }
            }
            surfaces = list.ToArray();
            if (Doneness > 0) UpdateLook();
        }

        /// <summary>焼く（焼け具合を amount 増やす）</summary>
        public void Cook(float amount)
        {
            if (amount <= 0) return;
            Doneness = Mathf.Min(Burnt, Doneness + amount);
            UpdateLook();
        }

        /// <summary>焼け具合を、そのまま入れる（焼いた野菜を、まな板の野菜・切ったかけらに引きつぐとき。2026-12-07）</summary>
        public void SetDoneness(float doneness)
        {
            if (doneness <= 0)
            {
                Uncook();
                return;
            }
            Doneness = Mathf.Min(Burnt, doneness);
            UpdateLook();
        }

        /// <summary>生にもどす（リセット・コンロの野菜を出し直したとき）</summary>
        public void Uncook()
        {
            Doneness = 0;
            if (surfaces == null) return;
            block.Clear(); // からの色の上書き → マテリアルのままの色にもどる
            foreach (var surface in surfaces)
            {
                if (surface.Renderer == null) continue;
                surface.Renderer.SetPropertyBlock(block, surface.Index);
            }
        }

        void UpdateLook()
        {
            if (surfaces == null) return;
            foreach (var surface in surfaces)
            {
                if (surface.Renderer == null) continue;
                surface.Renderer.GetPropertyBlock(block, surface.Index);
                if (surface.ColorId >= 0)
                    block.SetColor(surface.ColorId, ColorAt(surface.RawColor, cookedTint, burntColor, Doneness));
                if (surface.GlossId >= 0)
                {
                    float smoothness = SmoothnessAt(surface.RawSmoothness, Doneness);
                    block.SetFloat(surface.GlossId, surface.GlossIsRoughness ? 1 - smoothness : smoothness);
                }
                surface.Renderer.SetPropertyBlock(block, surface.Index);
            }
        }

        /// <summary>焼け具合 doneness のときの色</summary>
        public static Color ColorAt(Color raw, Color cookedTint, Color burnt, float doneness)
        {
            Color cooked = raw * cookedTint;
            cooked.a = raw.a;
            if (doneness <= Cooked) return Color.Lerp(raw, cooked, doneness / Cooked);
            if (doneness <= BurningStarts) return cooked;
            return Color.Lerp(cooked, burnt, (doneness - BurningStarts) / (Burnt - BurningStarts));
        }

        /// <summary>焼けると油でつやが出る。こげるとつやがなくなる</summary>
        public static float SmoothnessAt(float raw, float doneness)
        {
            float glossy = Mathf.Min(0.85f, raw + 0.2f);
            if (doneness <= Cooked) return Mathf.Lerp(raw, glossy, doneness / Cooked);
            if (doneness <= BurningStarts) return glossy;
            return Mathf.Lerp(glossy, 0.2f, (doneness - BurningStarts) / (Burnt - BurningStarts));
        }
    }
}
