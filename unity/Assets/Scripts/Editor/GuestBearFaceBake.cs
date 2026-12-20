using System;
using UnityEditor;
using UnityEngine;

namespace Omamagoto.Editor
{
    /// <summary>
    /// 元の FBX に目やあごの骨がないので、取り込み時のメッシュに表情差分だけを加える。
    /// 元ファイル、読み書き設定、形状の基準点、頂点数、色、UV、骨はそのままにする。
    /// </summary>
    public sealed class GuestBearFaceBake : AssetPostprocessor
    {
        [MenuItem("Omamagoto/くまの表情を更新")]
        static void RefreshFace()
        {
            AssetDatabase.ImportAsset(GuestBearSetup.RiggedPath, ImportAssetOptions.ForceUpdate);
        }

        void OnPostprocessModel(GameObject model)
        {
            if (assetPath != GuestBearSetup.RiggedPath) return;
            foreach (var skin in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = skin.sharedMesh;
                if (mesh == null || mesh.GetBlendShapeIndex("GuestBear_Jaw") >= 0) continue;
                int head = Array.FindIndex(skin.bones, t => t != null && (t.name == "Head" || t.name.EndsWith(":Head", StringComparison.Ordinal)));
                var bind = mesh.bindposes;
                if (head < 0 || head >= bind.Length) continue;
                Bake(mesh, bind[head]);
            }
        }

        // 顔の位置はこのくまの頭の骨を基準に mm で測った。手足や服には表情の重みを付けない。
        static void Bake(Mesh mesh, Matrix4x4 toHead)
        {
            var toMesh = toHead.inverse;
            var points = mesh.vertices;
            var delta = new Vector3[points.Length];
            for (int i = 0; i < points.Length; i++) points[i] = toHead.MultiplyPoint3x4(points[i]) * 1000f;

            void Shape(string name, Func<Vector3, Vector3> movement)
            {
                for (int i = 0; i < points.Length; i++)
                {
                    var p = points[i];
                    if (p.z <= 100 || p.y <= -63 || p.y >= 339 || Mathf.Abs(p.x) >= 178) continue;
                    delta[i] = toMesh.MultiplyVector(movement(p) * 0.001f);
                }
                mesh.AddBlendShapeFrame("GuestBear_" + name, 100, delta, null, null);
            }

            Shape("Jaw", p =>
            {
                float lower = Band(p.x, 19, 78) * Ramp(171, 249, p.z) * Ramp(-54, -8, p.y) * (1 - Ramp(43, 61, p.y));
                float upper = Band(p.x, 25, 77) * Ramp(209, 285, p.z) * Band(p.y - 65, 5, 28) * (1 - lower);
                return new Vector3(0, 6 * upper - 37 * lower, 1.1f * upper - 12 * lower);
            });
            Shape("Cheek", p =>
            {
                float mask = Band(Mathf.Abs(p.x) - 95, 13, 69) * Band(p.y - 81, 14, 62) * Ramp(100, 174, p.z);
                return new Vector3(7.7f * Mathf.Sign(p.x), 4, 6.8f) * mask;
            });
            Shape("Smile", p =>
            {
                float mask = Band(Mathf.Abs(p.x) - 63, 14, 51) * Band(p.y - 63, 8, 60) * Ramp(165, 240, p.z);
                return new Vector3(5 * Mathf.Sign(p.x), 16, 3) * mask;
            });

            // 瞳は毛並みと同じ一枚の絵。白目を含めて奥行きも一緒に閉じ、斜めから見た隙間を減らす。
            Shape("Blink", p =>
            {
                float dx = Mathf.Abs(p.x) - 60;
                float u = dx / 29;
                float mask = Band(dx, 31, 43) * Band(p.y - 192, 25, 44) * Ramp(110, 146, p.z) * (1 - Ramp(193, 224, p.z));
                float arc = 189 + 5 * (1 - u * u) - 1.6f * u;
                float depth = 165 - 0.38f * dx - 0.005f * dx * dx;
                return new Vector3(0, (arc - p.y) * 0.985f, (depth - p.z) * 0.96f) * mask;
            });
            Shape("Down", p => new Vector3(-1.5f * Mathf.Sign(p.x), -5.4f, -0.8f) * Eye(p));
            Shape("Right", p => new Vector3(4.3f, 0, -1.2f * Mathf.Sign(p.x)) * Eye(p));
            Shape("Brow", p =>
            {
                float dx = Mathf.Abs(p.x) - 60;
                float mask = Band(dx - 1, 36, 58) * Band(p.y - 266, 12, 37) * Ramp(103, 130, p.z) * (1 - Ramp(204, 225, p.z));
                return Vector3.up * ((11.5f - 4 * dx / 29) * mask);
            });
        }

        static float Eye(Vector3 p) => Band(Mathf.Abs(p.x) - 60, 17, 36) * Band(p.y - 192, 15, 32) *
            Ramp(128, 149, p.z) * (1 - Ramp(182, 219, p.z));

        static float Band(float x, float inner, float outer) => 1 - Ramp(inner, outer, Mathf.Abs(x));

        static float Ramp(float a, float b, float value) => Mathf.SmoothStep(0, 1, (value - a) / (b - a));
    }
}
