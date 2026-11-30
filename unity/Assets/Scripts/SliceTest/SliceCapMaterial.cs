using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>切り口（ふた）のマテリアル。第 1 段階は URP Lit の単色（UV は EzySlice の平面投影のまま）</summary>
    public static class SliceCapMaterial
    {
        /// <summary>うすい黄色。にんじんの皮（だいだい色）と見分けられるように</summary>
        public static readonly Color DefaultColor = new Color(1.0f, 0.9f, 0.55f);

        public static Material Create(Color color)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            material.name = "SliceCap (runtime)";
            material.SetColor("_BaseColor", color);
            material.SetFloat("_Smoothness", 0.3f);
            return material;
        }
    }
}
