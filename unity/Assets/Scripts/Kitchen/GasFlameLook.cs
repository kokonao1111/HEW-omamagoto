using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// ガスの炎の材質の色・明るさ（2026-12-07）。シェーダーは Assets/Shaders/GasFlameCone.shader。
    /// キッチンを作り直すとき（KitchenMaterials）と、作り直していないシーンで再生したとき（GasBurnerView がその場で作る）の両方で使う。
    /// 値を変えるときは、ここだけ直す
    /// </summary>
    public static class GasFlameLook
    {
        public const string ShaderName = "Omamagoto/GasFlameCone";

        /// <summary>外炎：大きく、すき通った、うすい青紫。前は明るさ 0.55 で、ほとんど見えず、内炎だけの粒の列に見えた → となりと重なって輪に見える明るさに</summary>
        /// 12-07 その 2：ふちだけ光る線（フレネル）が強いと、1 つずつの炎の輪かくがくっきりして作り物に見えた →
        /// ふちを弱く・中を少し明るく・先を長くぼかして、となりの炎ととけ合う、やわらかい帯にした。中のムラ（_Turbulence）も強く
        /// 12-08「火の演出をもっと派手に」：明るさを上げた（外炎 0.5 → 0.9、内炎 1.3 → 2.4）。1 より明るい所は Bloom で光ってにじむ
        public static void ApplyOuter(Material m) => Apply(m, new Color(0.1f, 0.24f, 1.0f), new Color(0.28f, 0.1f, 0.75f),
            intensity: 0.9f, edgePower: 1.1f, fill: 0.28f, baseFade: 0.2f, tipFade: 0.7f, buoyancy: 0.5f, turbulence: 0.85f);

        /// <summary>内炎：小さくくっきりした、明るい青</summary>
        public static void ApplyCore(Material m) => Apply(m, new Color(0.25f, 0.55f, 1.0f), new Color(0.4f, 0.7f, 1.0f),
            intensity: 2.4f, edgePower: 1.0f, fill: 0.4f, baseFade: 0.05f, tipFade: 0.2f, buoyancy: 0.15f, turbulence: 0.15f);

        /// <summary>この材質が、炎のシェーダーを使っているか（古い材質のままのシーンを見分ける）</summary>
        public static bool IsFlameMaterial(Material m) => m != null && m.shader != null && m.shader.name == ShaderName;

        /// <summary>再生中に、炎の材質をその場で作る。シェーダーが見つからなければ null</summary>
        public static Material Create(string name, bool core)
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            if (core) ApplyCore(m);
            else ApplyOuter(m);
            return m;
        }

        static void Apply(Material m, Color color, Color tip, float intensity, float edgePower, float fill, float baseFade, float tipFade,
            float buoyancy, float turbulence)
        {
            m.SetFloat("_Turbulence", turbulence);
            m.SetFloat("_Buoyancy", buoyancy);
            m.SetColor("_Color", color);
            m.SetColor("_TipColor", tip);
            m.SetFloat("_Intensity", intensity);
            m.SetFloat("_EdgePower", edgePower);
            m.SetFloat("_Fill", fill);
            m.SetFloat("_BaseFade", baseFade);
            m.SetFloat("_TipFade", tipFade);
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
        }
    }
}
