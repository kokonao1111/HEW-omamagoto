using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// フライパンの形（柄の向き・長さ・高さ）と、持って動かすときに、ほかの物にめりこまない高さの計算（2026-12-07）。
    ///
    /// 持って動かすとき（手で動かすので、ぶつかっても止まらない）は、フライパンの丸い底と柄の下にある物
    /// （コンロ・五徳・まな板・電子レンジ・皿・塩こしょうの入れ物）の、いちばん高い所より上を通す（FootprintTop）。
    /// キッチンの寸法（KitchenLayout）と、塩こしょうの形を囲む箱から計算する。
    /// 手をはなしたあとは、重力とぶつかる計算（物理）にまかせる（PanView）。
    /// </summary>
    public class PanPlacement
    {
        /// <summary>フライパンの丸い底の半径（m）。ふちの外側より少し大きく</summary>
        const float Radius = KitchenLayout.PanRadius / 1000f + 0.003f;
        /// <summary>五徳の上で、フライパンがのる範囲の半径（mm。五徳の輪の外側）</summary>
        const float TrivetRadiusMm = 92;
        /// <summary>皿の半径と高さ（mm。KitchenToolBuilder の皿の形）</summary>
        const float PlateRadiusMm = 77, PlateTopMm = 17;
        /// <summary>柄の下を調べる間かく（m）</summary>
        const float HandleStep = 0.015f;

        readonly Vector3 handleDirection; // 柄の向き（フライパンの向きで。水平）
        readonly float handleReach;       // 底の真ん中から、柄の先までの長さ（m）
        readonly float handleBottom;      // フライパンの底から、柄のいちばん下までの高さ（m）
        readonly float handleTop;         // フライパンの底から、柄のいちばん上までの高さ（m）

        /// <summary>柄の向き（フライパンの向きで。水平。柄がなければ 0）</summary>
        public Vector3 HandleDirection => handleDirection;
        /// <summary>底の真ん中から、柄の先までの長さ（m。柄がなければ 0）</summary>
        public float HandleReach => handleReach;
        /// <summary>フライパンの底から、柄のいちばん下・いちばん上までの高さ（m）</summary>
        public float HandleBottom => handleBottom;
        public float HandleTop => handleTop;
        readonly List<Renderer> shakers = new List<Renderer>();
        // 電子レンジ・皿を、マウスのテストで動かしたときの、はじめの位置（動いた分だけ、寸法の位置をずらす。2026-12-07）
        readonly Transform microwave, plate;
        readonly Vector3 microwaveStart, plateStart;

        /// <summary>pan：五徳の上に置いてあるフライパン（底の真ん中が原点）</summary>
        public PanPlacement(Transform pan)
        {
            // 柄（器 Vessel ではない部品）を囲む箱から、柄の向き・長さ・高さを測る
            Bounds? handle = null;
            foreach (var r in pan.GetComponentsInChildren<MeshRenderer>())
            {
                if (r.name.StartsWith("Vessel")) continue;
                if (handle == null) handle = r.bounds;
                else
                {
                    Bounds b = handle.Value;
                    b.Encapsulate(r.bounds);
                    handle = b;
                }
            }
            if (handle != null)
            {
                Bounds b = handle.Value;
                Vector3 flat = Vector3.ProjectOnPlane(b.center - pan.position, Vector3.up);
                if (flat.magnitude > 0.01f)
                {
                    Vector3 direction = flat.normalized;
                    float reach = 0;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = new Vector3((i & 1) == 0 ? b.min.x : b.max.x, 0, (i & 2) == 0 ? b.min.z : b.max.z);
                        reach = Mathf.Max(reach, Vector3.Dot(corner - new Vector3(pan.position.x, 0, pan.position.z), direction));
                    }
                    handleDirection = Quaternion.Inverse(pan.rotation) * direction;
                    handleReach = reach;
                    handleBottom = Mathf.Max(0, b.min.y - pan.position.y);
                    handleTop = Mathf.Max(handleBottom + 0.005f, b.max.y - pan.position.y);
                }
            }

            foreach (var shaker in Object.FindObjectsByType<ShakerView>(FindObjectsSortMode.None))
                shakers.AddRange(shaker.GetComponentsInChildren<Renderer>());
            var microwaveObject = GameObject.Find("Microwave");
            if (microwaveObject != null)
            {
                microwave = microwaveObject.transform;
                microwaveStart = microwave.position;
            }
            var plateObject = GameObject.Find("Plate");
            if (plateObject != null)
            {
                plate = plateObject.transform;
                plateStart = plate.position;
            }
        }

        /// <summary>
        /// フライパン（底の真ん中が position、向き rotation）の下にある物の、いちばん高い所（m）。
        /// 柄の下の物は、柄の高さの分だけ低く数える（柄は底より上にあるので）
        /// </summary>
        public float FootprintTop(Vector3 position, Quaternion rotation, bool includeTilt = false)
        {
            float top = CircleTop(position, Radius);
            // 低い側の底・縁が五徳を抜けない分だけ中心を持ち上げる。
            Vector3 up = includeTilt ? rotation * Vector3.up : Vector3.up;
            float slope = new Vector2(up.x, up.z).magnitude;
            top += Radius * slope;
            if (handleReach > Radius)
            {
                Vector3 direction = rotation * handleDirection;
                if (!includeTilt) direction = Vector3.ProjectOnPlane(direction, Vector3.up).normalized;
                for (float d = Radius; ; d += HandleStep)
                {
                    Vector3 offset = direction * Mathf.Min(d, handleReach) + up * handleBottom;
                    top = Mathf.Max(top, CircleTop(position + offset, 0.012f) - offset.y + 0.012f * slope);
                    if (d >= handleReach) break;
                }
            }
            return top;
        }

        /// <summary>中心 center（m）・半径 radius（m）の円の下にある物の、いちばん高い所（m）。台の上なら 0</summary>
        float CircleTop(Vector3 center, float radius)
        {
            float x = center.x * 1000, y = center.z * 1000, r = radius * 1000;
            float top = 0;
            // ガスコンロ（天板）と五徳
            if (CircleHitsRect(x, y, r, KitchenLayout.StoveX, KitchenLayout.StoveY, KitchenLayout.StoveWidth, KitchenLayout.StoveDepth))
                top = Mathf.Max(top, KitchenLayout.StoveTopZ);
            Vector2 burner = KitchenLayout.PanRestCenterMm; // 五徳はいつもの場所（フライパンを動かしても動かない）
            if (Vector2.Distance(new Vector2(x, y), burner) < r + TrivetRadiusMm) top = Mathf.Max(top, KitchenLayout.TrivetTopZ);
            // まな板・電子レンジ・皿
            if (CircleHitsRect(x, y, r, KitchenLayout.BoardX, KitchenLayout.BoardY, KitchenLayout.BoardWidth, KitchenLayout.BoardDepth))
                top = Mathf.Max(top, KitchenLayout.BoardThickness);
            Vector3 microwaveMoved = microwave != null ? (microwave.position - microwaveStart) * 1000 : Vector3.zero;
            if (CircleHitsRect(x, y, r, KitchenLayout.MicrowaveX + microwaveMoved.x, KitchenLayout.MicrowaveY + microwaveMoved.z,
                    KitchenLayout.MicrowaveWidth, KitchenLayout.MicrowaveDepth))
                top = Mathf.Max(top, KitchenLayout.MicrowaveHeight);
            Vector3 plateMoved = plate != null ? (plate.position - plateStart) * 1000 : Vector3.zero;
            Vector2 plateCenter = new Vector2(KitchenLayout.PlateX + KitchenLayout.PlateWidth / 2 + plateMoved.x,
                KitchenLayout.PlateY + KitchenLayout.PlateDepth / 2 + plateMoved.z);
            if (plate != null && Vector2.Distance(new Vector2(x, y), plateCenter) < r + PlateRadiusMm) top = Mathf.Max(top, PlateTopMm); // 皿があるときだけ（12-21 に皿をなくした）
            top /= 1000f;

            // 塩・こしょうの入れ物（振るときに動くので、今の形を囲む箱で見る）
            foreach (var shaker in shakers)
            {
                if (shaker == null || !shaker.enabled) continue;
                Bounds b = shaker.bounds;
                if (CircleHitsRect(center.x, center.z, radius, b.min.x, b.min.z, b.size.x, b.size.z)) top = Mathf.Max(top, b.max.y);
            }
            return top;
        }

        /// <summary>円（中心 x, y・半径 r）と、長方形（左下 rx, ry・はば w・奥行き d）が重なるか。単位はそろっていればよい</summary>
        static bool CircleHitsRect(float x, float y, float r, float rx, float ry, float w, float d)
        {
            float nearestX = Mathf.Clamp(x, rx, rx + w), nearestY = Mathf.Clamp(y, ry, ry + d);
            float dx = x - nearestX, dy = y - nearestY;
            return dx * dx + dy * dy < r * r;
        }
    }
}
