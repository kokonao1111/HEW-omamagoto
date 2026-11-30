using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 切る平面（平面の上の点 1 つと、法線）。法線の向いている側を「上側」と呼ぶ。
    /// ワールド座標でもローカル座標でも使う。
    /// </summary>
    public readonly struct SlicePlane
    {
        public readonly Vector3 Point;
        public readonly Vector3 Normal;

        public SlicePlane(Vector3 point, Vector3 normal)
        {
            Point = point;
            Normal = normal.normalized;
        }

        /// <summary>点が平面からどれだけ上にあるか（法線の向きが正）</summary>
        public float Distance(Vector3 position)
        {
            return Vector3.Dot(Normal, position - Point);
        }

        /// <summary>ワールド座標の平面を、transform のローカル座標の平面に直す</summary>
        public SlicePlane ToLocal(Transform transform)
        {
            Vector3 localPoint = transform.InverseTransformPoint(Point);
            // 法線は「ローカル → ワールドの行列の転置」でローカルに直す（拡大・縮小があっても正しい向きになる）
            Vector3 localNormal = transform.localToWorldMatrix.transpose.MultiplyVector(Normal);
            return new SlicePlane(localPoint, localNormal);
        }

        public override string ToString()
        {
            return "point " + Point.ToString("F4") + " normal " + Normal.ToString("F3");
        }
    }
}
