using UnityEngine;
using UnityEngine.Rendering;

namespace Omamagoto.Customer
{
    /// <summary>
    /// 食事中だけ、元の顔の頂点を動かす。画面に平面の目や顔を貼らない。
    /// 唇の内側、舌先、閉じたまぶたの縁だけは頭の丸みに沿った小さな曲面で補う。
    /// </summary>
    internal sealed class GuestBearFace
    {
        const int Lip = 31;
        const int Tongue = 23;
        const int Lid = 25;
        const int RightStart = (Lip + Tongue) * 2;
        const int LeftStart = RightStart + Lid * 2;
        static readonly string[] Channels = { "Jaw", "Cheek", "Smile", "Blink", "Down", "Right", "Brow" };

        readonly SkinnedMeshRenderer skin;
        readonly int[] keys;
        readonly float[] before;
        readonly GameObject details;
        readonly Mesh mesh;
        readonly Material[] inks;
        readonly Vector3[] points = new Vector3[LeftStart + Lid * 2];

        public static GuestBearFace Find(Transform root, Transform head)
        {
            foreach (var skin in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var source = skin.sharedMesh;
                if (source == null || skin.sharedMaterial == null) continue;
                int[] keys = new int[Channels.Length];
                bool complete = true;
                for (int i = 0; i < keys.Length; i++)
                {
                    keys[i] = source.GetBlendShapeIndex("GuestBear_" + Channels[i]);
                    if (keys[i] < 0) complete = false;
                }
                if (complete) return new GuestBearFace(skin, keys, head);
            }
            return null;
        }

        GuestBearFace(SkinnedMeshRenderer skin, int[] keys, Transform head)
        {
            this.skin = skin;
            this.keys = keys;
            before = new float[keys.Length];
            for (int i = 0; i < keys.Length; i++) before[i] = skin.GetBlendShapeWeight(keys[i]);

            details = new GameObject("くまの口の内側とまぶた") { layer = skin.gameObject.layer };
            details.SetActive(false);
            details.transform.SetParent(head, false);
            mesh = new Mesh { name = "口の内側・舌・まぶたの縁" };
            mesh.MarkDynamic();
            mesh.vertices = points;
            mesh.subMeshCount = 4;
            mesh.SetTriangles(Strip(0, Lip), 0);
            mesh.SetTriangles(Strip(Lip * 2, Tongue), 1);
            mesh.SetTriangles(Strip(RightStart, Lid), 2);
            mesh.SetTriangles(Strip(LeftStart, Lid), 3);
            var normals = new Vector3[points.Length];
            for (int i = 0; i < normals.Length; i++) normals[i] = Vector3.forward;
            mesh.normals = normals;
            // 頭の座標系で確保した小範囲。毎コマ全頂点の描画範囲を計算し直さない。
            mesh.bounds = new Bounds(new Vector3(0, 0.12f, 0.23f), new Vector3(0.22f, 0.27f, 0.21f));
            details.AddComponent<MeshFilter>().sharedMesh = mesh;
            var renderer = details.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            inks = new[] { Tint(57, 23, 24), Tint(159, 74, 77), Tint(46, 27, 17) };
            renderer.sharedMaterials = new[] { inks[0], inks[1], inks[2], inks[2] };
        }

        Material Tint(byte r, byte g, byte b)
        {
            // 元のマテリアルを書き換えず、同じシェーダーの一時的な色だけを作る。
            var mat = new Material(skin.sharedMaterial.shader);
            mat.SetColor("_BaseColor", new Color32(r, g, b, 255));
            mat.SetFloat("_Metallic", 0);
            mat.SetFloat("_Smoothness", 0);
            mat.SetFloat("_Cull", (float)CullMode.Off);
            return mat;
        }

        static int[] Strip(int start, int count)
        {
            int[] triangles = new int[(count - 1) * 6];
            for (int j = 0; j < count - 1; j++)
            {
                int i = start + 2 * j;
                int a = 6 * j;
                triangles[a] = i;
                triangles[a + 1] = i + 1;
                triangles[a + 2] = i + 2;
                triangles[a + 3] = i + 1;
                triangles[a + 4] = i + 3;
                triangles[a + 5] = i + 2;
            }
            return triangles;
        }

        public void Apply(float jaw, float cheek, float smile, float blink, float down, float glance, float brow)
        {
            if (skin == null || details == null) return;
            // 目を閉じている間は視線の変形を弱めて、まぶたの端から白目が出るのを防ぐ。
            float open = 1 - Mathf.SmoothStep(0, 1, (blink - 0.64f) / 0.34f);
            skin.SetBlendShapeWeight(keys[0], 100 * jaw);
            skin.SetBlendShapeWeight(keys[1], 100 * cheek);
            skin.SetBlendShapeWeight(keys[2], 100 * smile);
            skin.SetBlendShapeWeight(keys[3], 100 * blink);
            skin.SetBlendShapeWeight(keys[4], 100 * down * open);
            skin.SetBlendShapeWeight(keys[5], 100 * glance * open);
            skin.SetBlendShapeWeight(keys[6], 100 * brow);
            bool visible = jaw > 0.03f || blink > 0.70f;
            if (visible != details.activeSelf) details.SetActive(visible);
            if (!visible) return;
            Lips(jaw, smile);
            float thickness = Mathf.SmoothStep(0, 1, (blink - 0.70f) / 0.28f);
            Eyelid(RightStart, 1, thickness);
            Eyelid(LeftStart, -1, thickness);
            mesh.SetVertices(points, 0, points.Length, MeshUpdateFlags.DontRecalculateBounds);
        }

        void Lips(float jaw, float smile)
        {
            for (int j = 0; j < Lip; ++j)
            {
                float u = 2f * j / (Lip - 1) - 1;
                float x = u * 0.051f * (0.55f + 0.45f * jaw);
                float gap = jaw > 0.03f ? 1 - u * u : 0;
                float seam = 0.053f - 2.68f * x * x + smile * 0.016f * Mathf.SmoothStep(0, 1, (Mathf.Abs(x) - 0.010f) / 0.045f);
                float z = 0.305f - 10.5f * x * x;
                var top = new Vector3(x, seam + (0.007f * jaw + 0.001f) * gap, z);
                var bottom = new Vector3(x, seam - (0.036f * jaw + 0.001f) * gap, z - 0.012f * jaw);
                points[j * 2] = top;
                points[j * 2 + 1] = jaw > 0.03f ? bottom : top;
                if (j < 4 || j >= Lip - 4) continue;
                int k = (Lip + j - 4) * 2;
                points[k] = Vector3.Lerp(top, bottom, 0.68f + 0.5f * u * u) + Vector3.forward * 0.0008f;
                points[k + 1] = jaw > 0.20f ? Vector3.Lerp(top, bottom, 0.97f) + Vector3.forward * 0.0007f : points[k];
            }
        }

        void Eyelid(int start, int side, float weight)
        {
            for (int i = 0; i < Lid; ++i)
            {
                float t = (2f * i / (Lid - 1) - 1) * side;
                float dx = 32 * t;
                float u = dx / 29;
                float y = 189 + 5 * (1 - u * u) - 1.6f * u;
                float z = 167.7f - 0.38f * dx - 0.005f * dx * dx;
                float half = 2.7f * weight * (1 - t * t * t * t);
                points[start + 2 * i] = new Vector3(side * (60 + dx), y + half, z) * 0.001f;
                points[start + 2 * i + 1] = new Vector3(side * (60 + dx), y - half, z) * 0.001f;
            }
        }

        public void Finish()
        {
            if (skin != null)
                for (int i = 0; i < keys.Length; i++) skin.SetBlendShapeWeight(keys[i], before[i]);
            if (details != null)
            {
                details.SetActive(false);
                Object.Destroy(details);
            }
            Object.Destroy(mesh);
            foreach (var ink in inks) Object.Destroy(ink);
        }
    }
}
