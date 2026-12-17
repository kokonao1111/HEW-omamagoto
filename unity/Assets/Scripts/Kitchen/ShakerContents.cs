using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 塩・こしょうの入れ物の中身（粒）を、本物のように動かす（2026-12-07 ユーザー「振ったとき・横に振ったとき、中身がリアルに動くように」）。
    ///
    /// - 中身の上の面は、重力と、入れ物の動き（加速度）で決まる「見かけの下向き」に、だいたい水平になる
    /// - 粒なので、水のように少しの動きではゆれない。上の面のかたむきが安息角（約 30 度）をこえると、さらさらとくずれて動く
    /// - 強く振ると、粒が浮いた状態（流れやすい）になり、ばさばさ動く
    /// - さかさまにすると、中身はふたの側へ落ちる（フライパンの上で振るとき）
    /// - 振ってかけている間は、中身が少しずつへる。リセットで元の量にもどる（Refill）
    ///
    /// 形は、入れ物の中いっぱいの円柱を作り、シェーダー（Omamagoto/GranularFill）で上の面より上を切りとって描く。
    /// ShakerView が再生したときに付ける。中身の形（名前が Content で終わる子）を、この円柱にかえる。
    /// </summary>
    public class ShakerContents : MonoBehaviour
    {
        const string ShaderName = "Omamagoto/GranularFill";
        const float InnerRadius = 0.018f;     // 中の半径（m。KitchenToolBuilder の中身の形）
        const float InnerBottom = 0.0015f;    // 中の底（入れ物の原点＝底の真ん中から。m）
        const float InnerTop = 0.065f;        // 中の上（ふたの下）
        const float FullFraction = 0.63f;     // はじめの中身の量（中の高さに対する割合）
        const float ReposeDegrees = 30f;      // 安息角（これより上の面がかたむくと、くずれる）
        const float FluidizeAcceleration = 14f; // これより強く振ると、粒が浮いて流れやすくなる（m/秒²）

        static readonly int FillPointId = Shader.PropertyToID("_FillPoint");
        static readonly int FillNormalId = Shader.PropertyToID("_FillNormal");
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        MeshRenderer contentRenderer;
        MaterialPropertyBlock block;
        ShakerView shaker;
        float fraction = FullFraction;
        Vector3 surfaceNormal = Vector3.up;   // 中身の上の面の向き（世界の座標）
        Vector3 lastCenter, lastVelocity;
        bool started;

        /// <summary>中身の量（0〜1。中の高さに対する割合）</summary>
        public float Fraction => fraction;

        /// <summary>上の面の向き（テスト・確かめる用）</summary>
        public Vector3 SurfaceNormal => surfaceNormal;

        /// <summary>中身を元の量にもどす（リセット）</summary>
        public void Refill()
        {
            fraction = FullFraction;
            surfaceNormal = Vector3.up;
        }

        void Awake()
        {
            shaker = GetComponent<ShakerView>();
            block = new MaterialPropertyBlock();
            foreach (var r in GetComponentsInChildren<MeshRenderer>(true))
            {
                if (r.name.EndsWith("Content"))
                {
                    contentRenderer = r;
                    break;
                }
            }
            if (contentRenderer == null) return;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                contentRenderer = null; // シェーダーがなければ、前の（動かない）中身のまま
                return;
            }
            Color color = contentRenderer.sharedMaterial != null && contentRenderer.sharedMaterial.HasProperty(BaseColorId)
                ? contentRenderer.sharedMaterial.GetColor(BaseColorId) : Color.white;
            var material = new Material(shader) { name = name + " Contents" };
            material.SetColor(BaseColorId, color);
            material.SetFloat("_Grain", color.grayscale > 0.5f ? 0.12f : 0.35f); // 塩は白くて粒が目立たない。こしょうはムラが大きい
            contentRenderer.sharedMaterial = material;
            contentRenderer.GetComponent<MeshFilter>().sharedMesh = InteriorMesh();
            contentRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void LateUpdate()
        {
            if (contentRenderer == null) return;
            float dt = Mathf.Max(Time.deltaTime, 1e-4f);
            Transform jar = contentRenderer.transform; // 中身の原点＝入れ物の底の真ん中
            Vector3 axis = jar.up;
            Vector3 center = jar.position + axis * ((InnerBottom + InnerTop) / 2);

            // 入れ物の加速度（動きから計算。急に飛んだ値は、はさみこむ）
            Vector3 velocity = started ? (center - lastCenter) / dt : Vector3.zero;
            Vector3 acceleration = started ? (velocity - lastVelocity) / dt : Vector3.zero;
            acceleration = Vector3.ClampMagnitude(acceleration, 60f);
            lastCenter = center;
            lastVelocity = Vector3.Lerp(lastVelocity, velocity, 0.6f);
            started = true;

            // 見かけの「上」：重力の逆と、入れ物の加速度の向き（加速した向きの反対側に、粒が寄る）
            Vector3 apparentUp = (Vector3.up * 9.81f + acceleration).normalized;
            float shaking = acceleration.magnitude;
            float angle = Vector3.Angle(surfaceNormal, apparentUp);
            if (shaking > FluidizeAcceleration)
            {
                // 強く振っている：粒が浮いて、すばやく見かけの上へ向く
                surfaceNormal = Vector3.Slerp(surfaceNormal, apparentUp, 1 - Mathf.Exp(-dt * 25f)).normalized;
            }
            else if (angle > ReposeDegrees)
            {
                // 安息角をこえた：くずれて、安息角の所までもどる
                float target = Mathf.Lerp(angle, ReposeDegrees * 0.6f, 1 - Mathf.Exp(-dt * 12f));
                surfaceNormal = Vector3.RotateTowards(surfaceNormal, apparentUp, (angle - target) * Mathf.Deg2Rad, 0).normalized;
            }

            // 振ってかけている間は、中身が少しずつへる
            if (shaker != null && shaker.IsShaking) fraction = Mathf.Max(0.2f, fraction - 0.012f * dt);

            // 上の面が通る点：上を向いているときは底から、さかさまのときはふたの側から、中身の量の高さ。
            // 円柱は、軸の上の点を通る面なら、かたむけても中身の量が同じ
            float height = (InnerTop - InnerBottom) * fraction;
            float upright = Vector3.Dot(axis, surfaceNormal); // 1 = まっすぐ上、-1 = さかさま
            float along = Mathf.Lerp(InnerTop - height, InnerBottom + height, (upright + 1) / 2);
            Vector3 point = jar.position + axis * along;

            if (block == null) block = new MaterialPropertyBlock(); // 再生中にコードを読みこみ直したとき（Awake が呼ばれない）
            contentRenderer.GetPropertyBlock(block);
            block.SetVector(FillPointId, point);
            block.SetVector(FillNormalId, surfaceNormal);
            contentRenderer.SetPropertyBlock(block);
        }

        /// <summary>入れ物の中いっぱいの円柱（入れ物の座標。原点は底の真ん中）</summary>
        static Mesh InteriorMesh()
        {
            const int segments = 32;
            var vertices = new System.Collections.Generic.List<Vector3>();
            var normals = new System.Collections.Generic.List<Vector3>();
            var triangles = new System.Collections.Generic.List<int>();
            // 横
            for (int i = 0; i <= segments; i++)
            {
                float a = 2 * Mathf.PI * i / segments;
                var outward = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                vertices.Add(outward * InnerRadius + Vector3.up * InnerBottom); normals.Add(outward);
                vertices.Add(outward * InnerRadius + Vector3.up * InnerTop); normals.Add(outward);
            }
            for (int i = 0; i < segments; i++)
            {
                int b = i * 2;
                triangles.AddRange(new[] { b, b + 1, b + 2, b + 2, b + 1, b + 3 });
            }
            // 底とふた（まわりの点と真ん中を結ぶ）
            foreach (bool top in new[] { false, true })
            {
                float y = top ? InnerTop : InnerBottom;
                var normal = top ? Vector3.up : Vector3.down;
                int centerIndex = vertices.Count;
                vertices.Add(Vector3.up * y); normals.Add(normal);
                for (int i = 0; i <= segments; i++)
                {
                    float a = 2 * Mathf.PI * i / segments;
                    vertices.Add(new Vector3(Mathf.Cos(a) * InnerRadius, y, Mathf.Sin(a) * InnerRadius)); normals.Add(normal);
                }
                for (int i = 0; i < segments; i++)
                {
                    int a = centerIndex + 1 + i, b = a + 1;
                    if (top) triangles.AddRange(new[] { centerIndex, b, a });
                    else triangles.AddRange(new[] { centerIndex, a, b });
                }
            }
            var mesh = new Mesh { name = "ShakerInterior" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(triangles, 0);
            // 切りとる面が動くので、囲む箱は中いっぱい
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
