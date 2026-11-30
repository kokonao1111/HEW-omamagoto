using System.Collections.Generic;
using LibTessDotNet;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 輪の中を三角形に分ける（ふた）。LibTessDotNet（GLU のテッセレーターの移植）を使う。
    /// 巻き数のルールは Positive：外の輪（反時計回り）の中を数え、穴の輪（時計回り）は引く。
    /// めりこんだ 2 つのかたまりの輪が重なっても、1 つに合わさる
    /// </summary>
    public sealed class CapTriangulator
    {
        /// <summary>ふたの頂点。Point が 0 以上なら切り口の点の番号、-1 ならテッセレーターが足した点（輪どうしの交わり）</summary>
        public struct CapVertex
        {
            public int Point;
            public Vector3 Position;
        }

        public readonly List<CapVertex> Vertices = new List<CapVertex>();
        public readonly List<int> Triangles = new List<int>();

        /// <summary>平面の上の 2 次元の向き（u × v ＝ 平面の法線。外の輪が反時計回りになる）</summary>
        public readonly Vector3 AxisU;
        public readonly Vector3 AxisV;
        readonly Vector3 origin;

        public CapTriangulator(SlicePlane plane)
        {
            origin = plane.Point;
            AxisU = Vector3.Cross(plane.Normal, Mathf.Abs(plane.Normal.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            AxisV = Vector3.Cross(plane.Normal, AxisU);
        }

        /// <summary>平面の上の 2 次元の座標（ふたの UV にも使う）</summary>
        public Vector2 To2D(Vector3 position)
        {
            Vector3 offset = position - origin;
            return new Vector2(Vector3.Dot(offset, AxisU), Vector3.Dot(offset, AxisV));
        }

        public void Run(List<List<int>> loops, List<Vector3> pointPositions)
        {
            // 既定の物の使い回し（DefaultPool）は点が増えると遅くなる（4,000 点の輪で 1 秒）。使い回さない NullPool なら 5.5 ms
            var tess = new Tess(new NullPool());
            foreach (List<int> loop in loops)
            {
                ContourVertex[] contour = ToContour(loop, pointPositions);
                if (contour.Length >= 3) tess.AddContour(contour, ContourOrientation.Original);
            }
            tess.Tessellate(WindingRule.Positive, ElementType.Polygons, 3, null, new Vec3(0f, 0f, 1f));
            if (tess.Vertices == null) return;

            for (int i = 0; i < tess.VertexCount; i++)
            {
                ContourVertex vertex = tess.Vertices[i];
                int point = vertex.Data != null ? (int)vertex.Data : -1;
                Vector3 position = point >= 0 ? pointPositions[point]
                    : origin + AxisU * vertex.Position.X + AxisV * vertex.Position.Y;
                Vertices.Add(new CapVertex { Point = point, Position = position });
            }
            for (int i = 0; i < tess.ElementCount * 3; i++) Triangles.Add(tess.Elements[i]);
        }

        /// <summary>輪の点を 2 次元にする。続けて同じ位置の点（長さ 0 の線分）は 1 つにする</summary>
        ContourVertex[] ToContour(List<int> loop, List<Vector3> pointPositions)
        {
            var contour = new List<ContourVertex>(loop.Count);
            Vector2 previous = new Vector2(float.NaN, float.NaN);
            foreach (int point in loop)
            {
                Vector2 p = To2D(pointPositions[point]);
                if (p.Equals(previous)) continue;
                contour.Add(new ContourVertex { Position = new Vec3(p.x, p.y, 0f), Data = point });
                previous = p;
            }
            if (contour.Count > 1 && To2DEquals(contour[0], contour[contour.Count - 1])) contour.RemoveAt(contour.Count - 1);
            return contour.ToArray();
        }

        static bool To2DEquals(ContourVertex a, ContourVertex b)
        {
            return a.Position.X == b.Position.X && a.Position.Y == b.Position.Y;
        }
    }
}
