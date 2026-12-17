using UnityEditor;
using Omamagoto.Kitchen;
using UnityEngine;
using static Omamagoto.Editor.KitchenBuildTools;

namespace Omamagoto.Editor
{
    /// <summary>道具：まな板・皿・フライパン・塩とこしょうの入れ物</summary>
    public static class KitchenToolBuilder
    {
        /// <summary>作ったもののうち、再生中に動かすもの（PanView・ShakerView を付ける所）</summary>
        public struct Result
        {
            public Transform Pan;
            public Transform SaltShaker;
            public Transform PepperShaker;
        }

        public static Result Build(Transform parent)
        {
            BuildBoard(parent);
            BuildPlate(parent);
            var result = new Result { Pan = BuildPan(parent) };
            BuildShakers(parent, out result.SaltShaker, out result.PepperShaker);
            return result;
        }

        /// <summary>まな板：明るい木。角を 6 mm 丸める</summary>
        static void BuildBoard(Transform parent)
        {
            float x = KitchenLayout.BoardX, y = KitchenLayout.BoardY;
            float w = KitchenLayout.BoardWidth, d = KitchenLayout.BoardDepth, t = KitchenLayout.BoardThickness;
            RoundedBox(parent, "CuttingBoard", new Vector3(x + w / 2, y + d / 2, t / 2), new Vector3(w, d, t), 6,
                KitchenMaterials.BoardOak, collider: true);
        }

        /// <summary>直径 150 mm の白い平皿。裏に高台（輪の足）がある</summary>
        static void BuildPlate(Transform parent)
        {
            var parts = new[]
            {
                Part(Mm(0, 1), Mm(45, 1)),                                                  // 高台の内側の底
                Part(Mm(45, 1), Mm(46, 0), Mm(50, 0), Mm(52, 2)),                           // 高台
                Part(Mm(52, 2), Mm(62, 6), Mm(71, 12), Mm(75, 14.5f)),                      // 裏
                Part(Mm(75, 14.5f), Mm(76, 15.3f), Mm(75.6f, 16.3f), Mm(74.2f, 16.6f)),     // ふち（丸くする）
                Part(Mm(74.2f, 16.6f), Mm(70, 14.5f), Mm(60, 8.5f), Mm(50, 5.2f), Mm(44, 4.8f)), // 内側のふち
                Part(Mm(44, 4.8f), Mm(0, 4.6f)),                                            // 料理をのせる面
            };
            Vector3 center = new Vector3(KitchenLayout.PlateX + KitchenLayout.PlateWidth / 2, KitchenLayout.PlateY + KitchenLayout.PlateDepth / 2, 0);
            Lathe(parent, "Plate", parts, center, KitchenMaterials.PlateGlaze, collider: true);
        }

        /// <summary>フライパンの 3D モデル（GLB。直径 260 mm・柄は +X の向きに作ってある）</summary>
        const string PanModelPath = "Assets/Art/Models/Utensils/frying_pan.glb";

        /// <summary>モデルを縮める割合。画面の寸法（KitchenLayout.PanRadius = 90 mm）に合わせて、直径 260 → 180 mm にする</summary>
        const float PanModelScale = KitchenLayout.PanRadius * 2 / 260f;

        /// <summary>
        /// モデルを回す角度（上から見て右回り）。柄を手前の右 30 度に向ける。
        /// GLB の柄は +X 向きだが、glTFast が左右を Unity に合わせて読むので、Unity では -X 向きになる。だから 60 + 180 度
        /// </summary>
        const float PanHandleYaw = 240;

        /// <summary>
        /// フライパン（右のガスコンロの五徳の上）。形は GLB のモデル（Art/Models/Utensils/frying_pan.glb）。
        /// 原点（Pan）は底の真ん中。PanView はここに付く。ピースが中に落ちてのるように、器の部分に当たり判定を付ける
        /// </summary>
        static Transform BuildPan(Transform parent)
        {
            var pan = new GameObject("Pan").transform;
            pan.SetParent(parent, false);
            pan.position = KitchenLayout.PanRestBottomCenter;

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PanModelPath);
            if (prefab == null)
            {
                Debug.LogWarning($"フライパンのモデルがない：{PanModelPath}");
                return pan;
            }

            var model = (GameObject)PrefabUtility.InstantiatePrefab(prefab, pan);
            model.name = "PanModel";
            model.transform.localPosition = Vector3.zero;
            model.transform.localRotation = Quaternion.Euler(0, PanHandleYaw, 0);
            model.transform.localScale = Vector3.one * PanModelScale;

            AddVesselColliders(model.transform);
            return pan;
        }

        /// <summary>器（Vessel で始まる部品）に、形どおりの当たり判定を付ける。柄には付けない</summary>
        static void AddVesselColliders(Transform model)
        {
            foreach (var filter in model.GetComponentsInChildren<MeshFilter>())
            {
                if (!filter.name.StartsWith("Vessel")) continue;
                filter.gameObject.AddComponent<MeshCollider>().sharedMesh = filter.sharedMesh;
            }
        }

        /// <summary>
        /// 塩とこしょうのガラスの入れ物（中身が見える）。ふたはステンレス。台の上にじかに置く
        /// （2026-11-30：下の木のトレイは、いらないので外した）。
        /// 入れ物は再生中に動く（ShakerView）ので、底の真ん中を原点にした入れ物にまとめ、動かない印（static）を外す
        /// </summary>
        static void BuildShakers(Transform parent, out Transform salt, out Transform pepper)
        {
            float x = KitchenLayout.SpiceX, y = KitchenLayout.SpiceY;
            float d = KitchenLayout.SpiceDepth;

            var glassParts = new[]
            {
                Part(Mm(0, 0), Mm(19, 0)),
                Part(Mm(19, 0), Mm(20, 1.5f), Mm(20, 68)),
                Part(Mm(20, 68), Mm(0, 68)),
            };
            var contentParts = new[]
            {
                Part(Mm(0, 1.5f), Mm(18, 1.5f)),
                Part(Mm(18, 1.5f), Mm(18, 42)),
                Part(Mm(18, 42), Mm(0, 44)),                 // 上の面は少しだけ盛り上がる
            };
            var capParts = new[]
            {
                Part(Mm(0, 66), Mm(20.7f, 66)),
                Part(Mm(20.7f, 66), Mm(20.7f, 80), Mm(19.5f, 84), Mm(15, 87), Mm(8, 88.3f), Mm(0, 88.5f)),
            };

            salt = pepper = null;
            foreach (bool isSalt in new[] { true, false })
            {
                string label = isSalt ? "Salt" : "Pepper";
                var position = new Vector3(x + (isSalt ? 45 : 135), y + d / 2, 0);
                var shaker = Group(parent, $"{label}Shaker");
                shaker.position = KitchenLayout.ToWorld(position.x, position.y, position.z);

                Lathe(shaker, $"{label}Content", contentParts, position, isSalt ? KitchenMaterials.Salt : KitchenMaterials.Pepper,
                    meshName: "ShakerContent");
                Lathe(shaker, $"{label}Glass", glassParts, position, KitchenMaterials.Glass, meshName: "ShakerGlass");
                Lathe(shaker, $"{label}Cap", capParts, position, KitchenMaterials.Stainless, meshName: "ShakerCap");
                foreach (Transform part in shaker) part.gameObject.isStatic = false;

                if (isSalt) salt = shaker;
                else pepper = shaker;
            }
        }
    }
}
