using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 自作の切断の計算（Unity の Mesh には触らないので、別スレッドで動かしてよい）。
    /// 準備（位置で頂点をまとめる）→ 切り分け → 輪をつなぐ → 三角形分け → ふたを両側に足す
    /// </summary>
    public sealed class SliceComputation
    {
        public PieceData Upper;
        public PieceData Lower;
        public readonly SliceDetail Detail = new SliceDetail();

        /// <summary>計算する。平面が Mesh を横切らない（どちらかが空になる）ときは false</summary>
        public bool Run(MeshSnapshot source, SlicePlane plane, int capSubmesh)
        {
            var watch = Stopwatch.StartNew();
            if (source.WeldIds == null)
            {
                int welded;
                float tolerance = Mathf.Max(BoundsSize(source.Positions) * 1e-6f, 1e-9f);
                source.WeldIds = VertexWelder.Weld(source.Positions, tolerance, out welded);
                Detail.PrepMs = watch.Elapsed.TotalMilliseconds;
            }

            watch.Restart();
            int submeshCount = Mathf.Max(source.Submeshes.Length, capSubmesh + 1);
            var splitter = new TriangleSplitter(source, plane, submeshCount);
            splitter.Run();
            Detail.SplitMs = watch.Elapsed.TotalMilliseconds;
            // 三角形が 1 つも平面をまたがなくても、両側に三角形があれば 2 つに分ける（離れたかたまりの間を平面が通るとき）
            if (splitter.Upper.TriangleCount == 0 || splitter.Lower.TriangleCount == 0) return false;

            watch.Restart();
            var linker = new ContourLinker(splitter.ContourPositions.Count, splitter.SegmentFrom, splitter.SegmentTo);
            Detail.Loops = linker.Loops.Count;
            Detail.OpenChains = linker.OpenChains;
            Detail.LoopMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            var triangulator = new CapTriangulator(plane);
            if (linker.Loops.Count > 0) triangulator.Run(linker.Loops, splitter.ContourPositions);
            var weldIds = WeldIdsOfCap(triangulator, splitter.ContourWeldIds, source.WeldIds);
            AddCap(splitter.Lower, triangulator, weldIds, plane.Normal, capSubmesh);
            AddCap(splitter.Upper, triangulator, weldIds, -plane.Normal, capSubmesh);
            Detail.TessMs = watch.Elapsed.TotalMilliseconds;

            Upper = splitter.Upper;
            Lower = splitter.Lower;
            return true;
        }

        /// <summary>ふたの頂点の「位置でまとめた番号」。切り口の点ならその番号、テッセレーターが足した点なら新しい番号</summary>
        static int[] WeldIdsOfCap(CapTriangulator triangulator, List<int> contourWeldIds, int[] sourceWeldIds)
        {
            int next = 0;
            foreach (int id in sourceWeldIds) next = Mathf.Max(next, id + 1);
            foreach (int id in contourWeldIds) next = Mathf.Max(next, id + 1);
            var result = new int[triangulator.Vertices.Count];
            for (int i = 0; i < result.Length; i++)
            {
                int point = triangulator.Vertices[i].Point;
                result[i] = point >= 0 ? contourWeldIds[point] : next++;
            }
            return result;
        }

        /// <summary>
        /// ふたを片側に足す。facing は、ふたの表が向く向き（下側は平面の法線の向き、上側はその逆）。
        /// テッセレーターの三角形はどれも同じ回りの向きなので、いちばん大きい三角形で表裏を決めて、全部に同じ並びを使う
        /// （面積がほぼ 0 の三角形で 1 つずつ決めると、向きがばらばらになる）
        /// </summary>
        static void AddCap(PieceData piece, CapTriangulator triangulator, int[] weldIds, Vector3 facing, int capSubmesh)
        {
            var tangent = new Vector4(triangulator.AxisU.x, triangulator.AxisU.y, triangulator.AxisU.z, 1f);
            var local = new int[triangulator.Vertices.Count];
            for (int i = 0; i < local.Length; i++)
            {
                Vector3 position = triangulator.Vertices[i].Position;
                local[i] = piece.AddCapVertex(position, weldIds[i], facing, tangent, triangulator.To2D(position));
            }
            List<int> triangles = triangulator.Triangles;
            bool flip = FacesAway(triangulator, facing);
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                int a = local[triangles[i]], b = local[triangles[i + 1]], c = local[triangles[i + 2]];
                if (flip) piece.AddTriangle(capSubmesh, a, c, b);
                else piece.AddTriangle(capSubmesh, a, b, c);
            }
        }

        /// <summary>いちばん大きい三角形の表が facing と逆を向いていれば true</summary>
        static bool FacesAway(CapTriangulator triangulator, Vector3 facing)
        {
            List<int> triangles = triangulator.Triangles;
            Vector3 largest = Vector3.zero;
            for (int i = 0; i + 2 < triangles.Count; i += 3)
            {
                Vector3 a = triangulator.Vertices[triangles[i]].Position;
                Vector3 b = triangulator.Vertices[triangles[i + 1]].Position;
                Vector3 c = triangulator.Vertices[triangles[i + 2]].Position;
                Vector3 normal = Vector3.Cross(b - a, c - a);
                if (normal.sqrMagnitude > largest.sqrMagnitude) largest = normal;
            }
            return Vector3.Dot(largest, facing) < 0f;
        }

        static float BoundsSize(Vector3[] positions)
        {
            if (positions.Length == 0) return 0f;
            Vector3 min = positions[0], max = positions[0];
            foreach (Vector3 p in positions)
            {
                min = Vector3.Min(min, p);
                max = Vector3.Max(max, p);
            }
            return (max - min).magnitude;
        }
    }
}
