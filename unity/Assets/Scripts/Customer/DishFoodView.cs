using System;
using System.Collections.Generic;
using Omamagoto.Kitchen;
using UnityEngine;

namespace Omamagoto.Customer
{
    /// <summary>
    /// お客さんの皿の上の料理（2026-12-21）。serve の dish（フライパンに入った野菜）の 3D モデル（切った半分）を皿に並べ、
    /// 焼き加減（doneness）で色を変える（CookablePiece）。食べるたびに、ピースを 1 つずつ減らす。
    /// 野菜がわからない・モデルがないときは、前からの仮の山（mound）を出す
    /// </summary>
    public class DishFoodView : MonoBehaviour
    {
        [Serializable]
        public struct PieceModel
        {
            public string item;
            [Tooltip("切った半分のモデル（Art/Models/Food の *_halves.glb）")]
            public GameObject halves;
        }

        [SerializeField] PieceModel[] models = new PieceModel[0];
        [Tooltip("前からの仮の山（野菜がわからないときに出す）")]
        [SerializeField] GameObject mound;
        [Tooltip("1 つの野菜の、皿の上での大きさ（m。いちばん長い所）")]
        [SerializeField] float pieceSize = 0.075f;
        [Tooltip("ピースを並べる輪の半径（m。皿の真ん中から）")]
        [SerializeField] float ringRadius = 0.035f;
        [Tooltip("1 種類あたり、皿にのせる数（半分のモデルを何回置くか）")]
        [SerializeField] int copiesPerItem = 2;

        readonly List<GameObject> pieces = new List<GameObject>();
        readonly List<PieceModel> pieceKinds = new List<PieceModel>();
        float cookedNow = CookablePiece.Cooked;

        /// <summary>
        /// ひとくちの形の大きさ（仮の山の模型の、もとの広さ）。GuestBearMeal は仮の山の模型と同じ倍率でひとくちを小さくするので、
        /// ピースのひとくちも、この広さに作っておく
        /// </summary>
        public float MorselUnit
        {
            get
            {
                var filter = mound != null ? mound.GetComponent<MeshFilter>() : null;
                if (filter == null || filter.sharedMesh == null) return 0.14f;
                var size = filter.sharedMesh.bounds.size;
                return Mathf.Max(0.001f, Mathf.Max(size.x, size.z));
            }
        }

        /// <summary>今のピースの数（テスト用）</summary>
        public int PieceCount => pieces.Count;
        /// <summary>今見えているピースの数（テスト用）</summary>
        public int VisibleCount => pieces.FindAll(p => p != null && p.activeSelf).Count;

        /// <summary>料理を作り直す。dish が空・モデルがなければ、仮の山を出す</summary>
        public void Show(string[] dish, string doneness)
        {
            Clear();
            var kinds = new List<PieceModel>();
            if (dish != null)
            {
                foreach (string item in dish)
                {
                    foreach (var m in models)
                    {
                        if (m.item == item && m.halves != null && !kinds.Exists(k => k.item == item)) kinds.Add(m);
                    }
                }
            }
            if (kinds.Count > 4) kinds.RemoveRange(4, kinds.Count - 4); // 皿にのる分だけ
            if (mound != null) mound.SetActive(kinds.Count == 0);
            if (kinds.Count == 0) return;

            float cooked = DonenessValue(doneness);
            cookedNow = cooked;
            int total = kinds.Count * copiesPerItem;
            for (int i = 0; i < total; i++)
            {
                var kind = kinds[i % kinds.Count];
                // 輪の上に、種類が交互になるように並べる（1 種類なら少し寄せる）
                float angle = i * Mathf.PI * 2 / total + 0.3f;
                float radius = total == 1 ? 0 : ringRadius;
                var offset = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle)) * radius;
                pieces.Add(MakePiece(kind, offset, angle * Mathf.Rad2Deg, cooked));
                pieceKinds.Add(kind);
            }
        }

        /// <summary>残りの割合（1 → 0）に合わせて、ピースを減らす（最後のピースから）</summary>
        public void SetLeft(float left)
        {
            if (pieces.Count == 0)
            {
                if (mound != null) mound.SetActive(left > 0.001f);
                return;
            }
            int keep = Mathf.CeilToInt(pieces.Count * Mathf.Clamp01(left) - 0.001f);
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i] != null) pieces[i].SetActive(i < keep);
            }
        }

        /// <summary>次に食べるピースの上（フォークを持っていく所）。なければ null</summary>
        public Vector3? NextTop()
        {
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                if (pieces[i] == null || !pieces[i].activeSelf) continue;
                if (!TryBounds(pieces[i].transform, out Bounds b)) return pieces[i].transform.position;
                return new Vector3(b.center.x, b.max.y + 0.01f, b.center.z);
            }
            return null;
        }

        public bool HasPieces => pieces.Count > 0;

        public void Clear()
        {
            foreach (var p in pieces)
            {
                if (p != null) Destroy(p);
            }
            pieces.Clear();
            pieceKinds.Clear();
            if (mound != null) mound.SetActive(true);
        }

        /// <summary>serve の doneness を、CookablePiece の焼け具合（0 = 生、1 = 焼けた、2.2 = こげた）にする</summary>
        public static float DonenessValue(string doneness)
        {
            switch (doneness)
            {
                case "raw": return 0f;
                case "undercooked": return 0.4f;
                case "overcooked": return 1.7f;
                case "burnt": return CookablePiece.Burnt;
                default: return CookablePiece.Cooked;
            }
        }

        /// <summary>見えているピースを囲む範囲（フォークですくう所）</summary>
        public bool TryVisibleBounds(out Bounds bounds)
        {
            bounds = default;
            bool any = false;
            foreach (var p in pieces)
            {
                if (p == null || !p.activeSelf || !TryBounds(p.transform, out Bounds b)) continue;
                if (any) bounds.Encapsulate(b);
                else bounds = b;
                any = true;
            }
            return any;
        }

        /// <summary>最後に食べるピース（見えている中のいちばん後ろ）の、底の真ん中・向き・ひとくちの大きさ（MorselUnit を 1 として）</summary>
        public bool TryLastPiece(out Vector3 position, out Quaternion rotation, out Vector3 scale)
        {
            for (int i = pieces.Count - 1; i >= 0; i--)
            {
                if (pieces[i] == null || !pieces[i].activeSelf) continue;
                position = pieces[i].transform.position;
                rotation = pieces[i].transform.rotation;
                scale = Vector3.one * (pieceSize / MorselUnit) * pieces[i].transform.lossyScale.x;
                return true;
            }
            position = default;
            rotation = Quaternion.identity;
            scale = Vector3.one;
            return false;
        }

        /// <summary>
        /// フォークの上のひとくち（GuestBearMeal 用）。皿のピースと同じ野菜・焼き色で、いちばん広い所が MorselUnit の形を、tip の子に作る。
        /// 大きさは GuestBearMeal が、この入れ物の localScale で決める
        /// </summary>
        public Transform MakeMorsel(Transform tip, Vector3 localPoint, Quaternion localAngle)
        {
            int index = pieceKinds.Count - 1;
            if (index < 0) return null;
            var kind = pieceKinds[index];
            var holder = new GameObject("ひとくち");
            var model = Instantiate(kind.halves, holder.transform, false).transform;
            Fit(model, holder.transform, MorselUnit);
            var cook = holder.AddComponent<CookablePiece>();
            cook.Measure();
            cook.SetDoneness(cookedNow);
            holder.transform.SetParent(tip, false);
            holder.transform.SetLocalPositionAndRotation(localPoint, localAngle);
            return holder.transform;
        }

        GameObject MakePiece(PieceModel kind, Vector3 offset, float yaw, float cooked)
        {
            var holder = new GameObject(kind.item);
            holder.transform.SetParent(transform, false);
            holder.transform.localPosition = offset;
            holder.transform.localRotation = Quaternion.Euler(0, yaw, 0);
            var model = Instantiate(kind.halves, holder.transform, false).transform;
            Fit(model, holder.transform, pieceSize);
            var cook = holder.AddComponent<CookablePiece>();
            cook.Measure();
            cook.SetDoneness(cooked);
            return holder;
        }

        /// <summary>モデルを寝かせて（いちばん薄い向きを上に）、いちばん長い所を size（m）にし、底の真ん中を holder にそろえる</summary>
        static void Fit(Transform model, Transform holder, float size)
        {
            model.gameObject.SetActive(true);
            foreach (var body in model.GetComponentsInChildren<Rigidbody>()) Destroy(body);
            foreach (var hit in model.GetComponentsInChildren<Collider>()) Destroy(hit);

            // モデルは、半分 2 つを立てて並べた形（いちばん薄い向きが、切り口の向き）。いちばん薄い向きを上にして、皿に寝かせる
            if (TryBounds(model, out Bounds b))
            {
                Vector3 extent = b.size;
                if (extent.z <= extent.x && extent.z <= extent.y) model.localRotation = Quaternion.Euler(-90, 0, 0) * model.localRotation;
                else if (extent.x <= extent.y && extent.x <= extent.z) model.localRotation = Quaternion.Euler(0, 0, 90) * model.localRotation;
            }
            // 大きさをそろえる（いちばん長い所を size に。holder の大きさの分を引く）
            if (TryBounds(model, out b))
            {
                float longest = Mathf.Max(b.size.x, b.size.z) / Mathf.Max(0.0001f, holder.lossyScale.x);
                if (longest > 0.0001f) model.localScale *= size / longest;
            }
            // 底を holder の高さに合わせて、真ん中を holder にそろえる
            if (TryBounds(model, out b))
            {
                Vector3 bottomCenter = new Vector3(b.center.x, b.min.y, b.center.z);
                model.position += holder.position - bottomCenter;
            }
        }

        static bool TryBounds(Transform root, out Bounds bounds)
        {
            bounds = default;
            var renderers = root.GetComponentsInChildren<Renderer>();
            if (renderers.Length == 0) return false;
            bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return true;
        }
    }
}
