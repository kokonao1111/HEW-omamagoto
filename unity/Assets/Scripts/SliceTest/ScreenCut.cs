using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>画面に引いた線（始点・終点）から、切る平面を作る</summary>
    public static class ScreenCut
    {
        /// <summary>この長さ（px）より短い線は無視する</summary>
        public const float MinLinePixels = 10f;

        /// <summary>始点と終点を通るカメラからの 2 本のレイが作る平面（カメラの位置を通る）</summary>
        public static bool TryMakePlane(Camera camera, Vector2 start, Vector2 end, out SlicePlane plane)
        {
            plane = default(SlicePlane);
            if ((end - start).magnitude < MinLinePixels) return false;
            Ray rayA = camera.ScreenPointToRay(start);
            Ray rayB = camera.ScreenPointToRay(end);
            Vector3 normal = Vector3.Cross(rayA.direction, rayB.direction);
            if (normal.sqrMagnitude < 1e-12f) return false;
            plane = new SlicePlane(rayA.origin, normal);
            return true;
        }

        /// <summary>画面の線が、モデルの外接箱を画面に写した四角にかかっているか（線にかかったものだけ切る）</summary>
        public static bool LineCrossesModel(Camera camera, Vector2 start, Vector2 end, GameObject model)
        {
            Rect rect;
            if (!TryScreenRect(camera, SliceScenario.WorldBounds(model), out rect)) return true;
            return SegmentHitsRect(start, end, rect);
        }

        /// <summary>外接箱の 8 つの角を画面に写した四角。カメラの後ろに角があるときは false</summary>
        static bool TryScreenRect(Camera camera, Bounds bounds, out Rect rect)
        {
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);
            for (int i = 0; i < 8; i++)
            {
                Vector3 corner = bounds.center + Vector3.Scale(bounds.extents,
                    new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                Vector3 screen = camera.WorldToScreenPoint(corner);
                if (screen.z <= 0f)
                {
                    rect = default(Rect);
                    return false;
                }
                min = Vector2.Min(min, screen);
                max = Vector2.Max(max, screen);
            }
            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }

        /// <summary>線分が四角にかかるか（端が中にある、または四角の辺と交わる）</summary>
        static bool SegmentHitsRect(Vector2 a, Vector2 b, Rect rect)
        {
            if (rect.Contains(a) || rect.Contains(b)) return true;
            Vector2 p0 = new Vector2(rect.xMin, rect.yMin), p1 = new Vector2(rect.xMax, rect.yMin);
            Vector2 p2 = new Vector2(rect.xMax, rect.yMax), p3 = new Vector2(rect.xMin, rect.yMax);
            return SegmentsCross(a, b, p0, p1) || SegmentsCross(a, b, p1, p2)
                || SegmentsCross(a, b, p2, p3) || SegmentsCross(a, b, p3, p0);
        }

        static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            float d1 = Cross(b - a, c - a), d2 = Cross(b - a, d - a);
            float d3 = Cross(d - c, a - c), d4 = Cross(d - c, b - c);
            return d1 * d2 <= 0f && d3 * d4 <= 0f;
        }

        static float Cross(Vector2 u, Vector2 v)
        {
            return u.x * v.y - u.y * v.x;
        }
    }
}
