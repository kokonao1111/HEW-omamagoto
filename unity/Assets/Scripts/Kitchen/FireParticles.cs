using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 火を派手に見せる粒（2026-12-08。ユーザー「火の演出をもっと派手に」）。GasBurnerView が使う。
    ///
    /// - 火の粉：中火・強火のとき、フライパンのまわりから、オレンジの火の粉が舞い上がる
    /// - 炎のにじみ：炎のまわりが、青くぼんやり光る
    /// - 火がつく瞬間：火の粉がパッと四方へ飛び、青い光がふくらむ
    ///
    /// 材質・画像は再生中にコードで作る（シーンを作り直さなくても出る）。シェーダーは湯気と同じ URP の Particles/Unlit。
    /// </summary>
    public static class FireParticles
    {
        const string ShaderName = "Universal Render Pipeline/Particles/Unlit";
        static Texture2D softDot;

        /// <summary>足し算で光る粒の材質。brightness は 1 より大きくすると、光ってにじむ（Bloom）。シェーダーがなければ null</summary>
        public static Material CreateMaterial(string name, Color color, float brightness)
        {
            var shader = Shader.Find(ShaderName);
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            m.SetTexture("_BaseMap", SoftDot());
            m.SetColor("_BaseColor", color * brightness);
            // 足し算（Particles/Unlit の Additive と同じ設定）
            m.SetFloat("_Surface", 1);
            m.SetFloat("_Blend", 2);
            m.SetFloat("_SrcBlend", (float)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.One);
            m.SetFloat("_ZWrite", 0);
            m.SetOverrideTag("RenderType", "Transparent");
            m.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        /// <summary>
        /// 火の粉。center のまわり、半径 radius（m）の輪から出て、ゆらゆら舞い上がりながら、黄 → オレンジ → 赤になって消える。
        /// 速さに合わせて細長くのびる（すじになる）
        /// </summary>
        public static ParticleSystem CreateSparks(Transform parent, Material material, Vector3 localCenter, float radius)
        {
            var system = CreateSystem(parent, "FireSparks", material, localCenter, out var main);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.5f, 1.2f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.02f, 0.08f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.0018f, 0.0038f);
            main.gravityModifier = -0.05f; // 熱で、少しずつ上へ
            main.maxParticles = 400;

            var shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle; // 輪のふちから、外へ
            shape.radius = radius;
            shape.radiusThickness = 0.15f;
            shape.rotation = new Vector3(-90, 0, 0); // 輪を水平に

            var velocity = system.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.12f, 0.35f);
            velocity.z = new ParticleSystem.MinMaxCurve(-0.02f, 0.02f);

            var noise = system.noise;
            noise.enabled = true;
            noise.strength = 0.12f;
            noise.frequency = 3f;
            noise.scrollSpeed = 1.5f;

            var color = system.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(new Color(1f, 0.85f, 0.4f), 0), new GradientColorKey(new Color(1f, 0.45f, 0.1f), 0.4f),
                        new GradientColorKey(new Color(0.8f, 0.15f, 0.05f), 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.9f, 0.6f), new GradientAlphaKey(0, 1) });
            color.color = fade;

            var size = system.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(new Keyframe(0, 1), new Keyframe(1, 0.3f)));

            var renderer = system.GetComponent<ParticleSystemRenderer>();
            renderer.renderMode = ParticleSystemRenderMode.Stretch; // 速いほど、すじにのびる
            renderer.velocityScale = 0.05f;
            renderer.lengthScale = 1.5f;
            return system;
        }

        /// <summary>炎のにじみ：炎の輪のあたりに、大きくぼんやりした青い光の粒を、ふわっと出しては消す</summary>
        public static ParticleSystem CreateGlow(Transform parent, Material material, Vector3 localCenter, float radius)
        {
            var system = CreateSystem(parent, "FireGlow", material, localCenter, out var main);
            main.startLifetime = new ParticleSystem.MinMaxCurve(0.25f, 0.45f);
            main.startSpeed = 0;
            main.startSize = new ParticleSystem.MinMaxCurve(0.05f, 0.09f);
            main.startColor = new Color(1, 1, 1, 0.35f);
            main.maxParticles = 200;

            var shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Circle;
            shape.radius = radius;
            shape.radiusThickness = 0.3f;
            shape.rotation = new Vector3(-90, 0, 0);

            var velocity = system.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            // x・y・z は同じ形（2 つの値のあいだ）にそろえる（ちがうとエラーになる）
            velocity.x = new ParticleSystem.MinMaxCurve(0f, 0f);
            velocity.y = new ParticleSystem.MinMaxCurve(0.03f, 0.08f);
            velocity.z = new ParticleSystem.MinMaxCurve(0f, 0f);

            // ふわっと出て、ふわっと消える
            var color = system.colorOverLifetime;
            color.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(0, 0), new GradientAlphaKey(1, 0.3f), new GradientAlphaKey(0, 1) });
            color.color = fade;
            return system;
        }

        /// <summary>
        /// 火がつく瞬間：火の粉を、中心のまわりから四方へ勢いよく飛ばし、青い光を大きくふくらませる。
        /// center はバーナーの真ん中（ワールド座標）
        /// </summary>
        public static void Burst(ParticleSystem sparks, ParticleSystem glow, Vector3 center, float strength)
        {
            if (sparks != null)
            {
                int count = Mathf.RoundToInt(Mathf.Lerp(40, 110, strength));
                for (int i = 0; i < count; i++)
                {
                    float angle = Random.value * Mathf.PI * 2;
                    var outward = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
                    var emit = new ParticleSystem.EmitParams
                    {
                        position = center + outward * Random.Range(0.03f, 0.07f) + Vector3.up * 0.012f,
                        velocity = outward * Random.Range(0.25f, 0.7f) + Vector3.up * Random.Range(0.15f, 0.55f),
                        startLifetime = Random.Range(0.4f, 0.9f),
                        startSize = Random.Range(0.002f, 0.004f),
                        applyShapeToPosition = false,
                    };
                    sparks.Emit(emit, 1);
                }
            }
            if (glow != null)
            {
                for (int i = 0; i < 8; i++)
                {
                    float angle = Mathf.PI * 2 * i / 8;
                    var emit = new ParticleSystem.EmitParams
                    {
                        position = center + new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * 0.05f + Vector3.up * 0.015f,
                        startLifetime = 0.5f,
                        startSize = Random.Range(0.14f, 0.2f),
                        applyShapeToPosition = false,
                    };
                    glow.Emit(emit, 1);
                }
            }
        }

        static ParticleSystem CreateSystem(Transform parent, string name, Material material, Vector3 localCenter, out ParticleSystem.MainModule main)
        {
            var gameObject = new GameObject(name);
            gameObject.transform.SetParent(parent, false);
            gameObject.transform.localPosition = localCenter;
            var system = gameObject.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear); // 設定を変えるために、いったん止める

            main = system.main;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.playOnAwake = true;
            main.loop = true;
            main.duration = 1;
            main.startColor = Color.white;

            var emission = system.emission;
            emission.rateOverTime = 0;

            var renderer = gameObject.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            system.Play();
            return system;
        }

        /// <summary>まん中が明るく、ふちへなめらかに消える丸（粒の画像）。1 回だけ作る</summary>
        static Texture2D SoftDot()
        {
            if (softDot != null) return softDot;
            const int size = 64;
            softDot = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "SoftDot", wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2 - 1, dy = (y + 0.5f) / size * 2 - 1;
                    float d = Mathf.Clamp01(Mathf.Sqrt(dx * dx + dy * dy));
                    float a = Mathf.Pow(1 - d, 2.2f);
                    pixels[y * size + x] = new Color(1, 1, 1, a);
                }
            }
            softDot.SetPixels32(pixels);
            softDot.Apply();
            return softDot;
        }
    }
}
