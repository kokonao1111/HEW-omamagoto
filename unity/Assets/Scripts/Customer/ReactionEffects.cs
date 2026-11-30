using UnityEngine;

namespace Omamagoto.Customer
{
    /// <summary>
    /// くまの気持ちを出すエフェクト（表情のかわり。2026-11-30 にユーザーと決めた「ふきだし＋エフェクト」）。
    /// - Hearts：ハートが頭のまわりから、ふわふわ上がる（おいしい）
    /// - Sparkles：きらきらが頭のまわりで光る（おいしい・料理の蓋が開いた）
    /// - Drops：汗のしずくが、頭の横から落ちる（しょっぱい・こげた など）
    /// 粒の形の画像は tools/make_textures.py の fx_*.png
    /// </summary>
    public class ReactionEffects : MonoBehaviour
    {
        [SerializeField] Material heartMaterial;
        [SerializeField] Material dropMaterial;
        [SerializeField] Material sparkleMaterial;

        ParticleSystem hearts, drops, sparkles;

        /// <summary>出ている粒の数（テスト用）</summary>
        public int ParticleCount => Count(hearts) + Count(drops) + Count(sparkles);

        static int Count(ParticleSystem system) => system != null ? system.particleCount : 0;

        void Awake()
        {
            // 大きさは、大きなくま（座って頭まで 1.5 m）に合わせる
            hearts = Create("Hearts", heartMaterial, new Color(1f, 0.38f, 0.5f), size: 0.17f, lifetime: 2.2f, gravity: -0.05f, speed: 0.3f, spread: 0.6f);
            drops = Create("Drops", dropMaterial, new Color(0.55f, 0.82f, 1f), size: 0.1f, lifetime: 1.2f, gravity: 0.5f, speed: 0.45f, spread: 0.45f);
            sparkles = Create("Sparkles", sparkleMaterial, new Color(1f, 0.92f, 0.55f), size: 0.16f, lifetime: 1.0f, gravity: 0, speed: 0.1f, spread: 0.7f);
        }

        public void Hearts(int count = 12) => Burst(hearts, count);
        public void Drops(int count = 6) => Burst(drops, count);
        public void Sparkles(int count = 14) => Burst(sparkles, count);

        public void Clear()
        {
            foreach (var system in new[] { hearts, drops, sparkles }) if (system != null) system.Clear();
        }

        static void Burst(ParticleSystem system, int count)
        {
            if (system != null) system.Emit(count);
        }

        /// <summary>
        /// 自分（頭のあたり）のまわりの、横に広い箱から出る粒。spread は箱の幅（m）。
        /// gravity が負なら上がり、正なら落ちる
        /// </summary>
        ParticleSystem Create(string objectName, Material material, Color color, float size, float lifetime, float gravity, float speed, float spread)
        {
            var obj = new GameObject(objectName);
            obj.transform.SetParent(transform, false);
            var system = obj.AddComponent<ParticleSystem>();
            system.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = system.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime * 0.7f, lifetime);
            main.startSpeed = new ParticleSystem.MinMaxCurve(speed * 0.5f, speed);
            main.startSize = new ParticleSystem.MinMaxCurve(size * 0.7f, size);
            main.startColor = color;
            main.gravityModifier = gravity;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles = 100;

            var emission = system.emission;
            emission.enabled = false; // Emit で出すだけ

            var shape = system.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(spread, 0.1f, 0.1f);
            shape.randomDirectionAmount = 0.6f;

            // 出てすぐ大きくなり、消える前に小さく・薄くなる
            var sizeOverLife = system.sizeOverLifetime;
            sizeOverLife.enabled = true;
            sizeOverLife.size = new ParticleSystem.MinMaxCurve(1, new AnimationCurve(
                new Keyframe(0, 0.3f), new Keyframe(0.15f, 1.1f), new Keyframe(0.3f, 1f), new Keyframe(1, 0.6f)));
            var colorOverLife = system.colorOverLifetime;
            colorOverLife.enabled = true;
            var fade = new Gradient();
            fade.SetKeys(
                new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(1, 0.7f), new GradientAlphaKey(0, 1) });
            colorOverLife.color = fade;

            var renderer = obj.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = material;
            renderer.renderMode = ParticleSystemRenderMode.Billboard;
            // 粒は顔の前（くまより手前）に出すので、並べる順はそのまま（前に出しすぎると、ふきだしの文字の上に重なる）
            return system;
        }
    }
}
