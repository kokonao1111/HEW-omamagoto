using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// 物理（重さ・ぶつかる）のための当たり判定を、再生したときに足す（2026-12-07）。
    ///
    /// フライパンを手からはなすと、本物と同じように重力で落ちて、下の物の上にのる（皿にかかれば斜めになり、台のはしからはみ出せば落ちる）。
    /// そのために、キッチンを作るとき（KitchenSceneBuilder）に当たり判定を付けていなかった物にも付ける：
    ///   - ガスコンロ（GasStove）の全部の部品：五徳の爪・輪、バーナー、つまみなど（前は箱と天板だけ）
    ///   - 電子レンジ（Microwave）
    ///   - 塩・こしょうの入れ物（ShakerView）
    /// 「キッチンを作り直す」をしなくても効くように、再生中に付ける。炎（GasFlameCone の材質）には付けない。
    /// </summary>
    public static class KitchenPhysics
    {
        static bool added;

        /// <summary>当たり判定のない物に付ける（1 回だけ）</summary>
        public static void AddMissingColliders()
        {
            if (added) return;
            added = true;
            var stove = GameObject.Find("GasStove");
            if (stove != null) AddTo(stove.transform);
            var microwave = GameObject.Find("Microwave");
            if (microwave != null) AddTo(microwave.transform);
            foreach (var shaker in Object.FindObjectsByType<ShakerView>(FindObjectsSortMode.None)) AddTo(shaker.transform);
        }

        /// <summary>再生をやめて、また始めたとき用（シーンが新しくなるので、もう一度付ける）</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetOnPlay() => added = false;

        static void AddTo(Transform root)
        {
            foreach (var filter in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || filter.GetComponent<Collider>() != null) continue;
                var meshRenderer = filter.GetComponent<MeshRenderer>();
                if (meshRenderer == null) continue;
                if (GasFlameLook.IsFlameMaterial(meshRenderer.sharedMaterial)) continue; // 炎
                if (filter.GetComponentInParent<GasBurnerView>() != null && filter.transform.parent != null
                    && filter.transform.parent.name.Contains("Flame")) continue;      // 炎（古い材質のまま）
                if (filter.sharedMesh.isReadable) filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
                else
                {
                    var box = filter.gameObject.AddComponent<BoxCollider>();
                    box.center = filter.sharedMesh.bounds.center;
                    box.size = filter.sharedMesh.bounds.size;
                }
            }
        }
    }
}
