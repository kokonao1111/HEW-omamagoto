using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>Mesh が平面のどちら側にあるかを調べる（+1 上側・-1 下側・0 平面にかかる）</summary>
    public static class MeshSide
    {
        /// <summary>外接箱の 8 つの角で調べる。速いので、切る前のふるい分けに使う</summary>
        public static int OfBounds(Bounds bounds, SlicePlane plane)
        {
            // 箱の中心の距離と、法線の向きへの箱の半径をくらべる
            float centerDistance = plane.Distance(bounds.center);
            Vector3 e = bounds.extents;
            Vector3 n = plane.Normal;
            float radius = Mathf.Abs(n.x) * e.x + Mathf.Abs(n.y) * e.y + Mathf.Abs(n.z) * e.z;
            if (centerDistance > radius) return 1;
            if (centerDistance < -radius) return -1;
            return 0;
        }

        /// <summary>平面から tolerance より離れた頂点が、両側にあるか</summary>
        public static bool SpansBothSides(Mesh mesh, SlicePlane plane, float tolerance)
        {
            bool above = false, below = false;
            foreach (Vector3 vertex in mesh.vertices)
            {
                float distance = plane.Distance(vertex);
                above |= distance > tolerance;
                below |= distance < -tolerance;
                if (above && below) return true;
            }
            return false;
        }

        /// <summary>頂点で調べる。平面からいちばん遠い頂点の側を返す</summary>
        public static int OfVertices(Mesh mesh, SlicePlane plane)
        {
            float farthest = 0f;
            foreach (Vector3 vertex in mesh.vertices)
            {
                float distance = plane.Distance(vertex);
                if (Mathf.Abs(distance) > Mathf.Abs(farthest)) farthest = distance;
            }
            return farthest >= 0f ? 1 : -1;
        }
    }
}
