using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 切る前の Mesh が、平面でどんな断面になるかを調べる（切る仕組みとは別に、Mesh だけから）。
    /// 断面の輪がいくつあるか・そのうち穴（空洞）の輪はいくつか・閉じていない線（1 枚の面の断面）はいくつか
    /// </summary>
    public static class SectionContour
    {
        public struct Result
        {
            public int Loops;      // 閉じた輪の数
            public int OuterLoops; // そのうち外側の輪（向きが「外」）
            public int HoleLoops;  // そのうち穴の輪（向きが「外」と逆。空洞・輪っかの内側）
            public int OpenChains; // 閉じていない線（閉じていない面を切ったところ）
            public double Area;    // 閉じた輪の面積の合計（穴の分は引く。m²。向きのそろった閉じた Mesh のときだけ意味がある）
        }

        /// <summary>
        /// 平面をまたぐ辺の上の点を、三角形ごとに線でつなぎ、つながりで輪を数える。
        /// 頂点の側は「距離が 0 以上なら上」と決める（同じ頂点はいつも同じ側になるので、輪が切れない）
        /// </summary>
        public static Result Measure(Mesh mesh, SlicePlane plane)
        {
            Vector3[] positions = mesh.vertices;
            int weldedCount;
            int[] weld = VertexWelder.Weld(positions, Mathf.Max(mesh.bounds.size.magnitude * 1e-6f, 1e-9f), out weldedCount);
            var welded = new Vector3[weldedCount];
            for (int i = 0; i < positions.Length; i++) welded[weld[i]] = positions[i];

            var segments = new List<Segment>();
            var edgeUse = new Dictionary<long, int>(EdgeKeyComparer.Instance);
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                int[] indices = mesh.GetTriangles(submesh);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    Segment segment;
                    if (!TryCross(welded, weld[indices[i]], weld[indices[i + 1]], weld[indices[i + 2]], plane, out segment)) continue;
                    segments.Add(segment);
                    CountUse(edgeUse, segment.EdgeA);
                    CountUse(edgeUse, segment.EdgeB);
                }
            }
            return Summarize(segments, edgeUse, plane);
        }

        /// <summary>断面の線 1 本：三角形の中の、平面をまたぐ 2 つの辺の上の点を結ぶ（向きは面の表から決める）</summary>
        struct Segment
        {
            public long EdgeA, EdgeB;
            public Vector3 From, To;
        }

        static bool TryCross(Vector3[] welded, int a, int b, int c, SlicePlane plane, out Segment segment)
        {
            segment = default(Segment);
            if (a == b || b == c || c == a) return false;
            int[] corners = { a, b, c };
            var crossings = new List<long>(2);
            var points = new List<Vector3>(2);
            for (int k = 0; k < 3; k++)
            {
                int p = corners[k], q = corners[(k + 1) % 3];
                float dp = plane.Distance(welded[p]), dq = plane.Distance(welded[q]);
                if ((dp >= 0f) == (dq >= 0f)) continue;
                crossings.Add(EdgeKey(p, q));
                points.Add(Vector3.Lerp(welded[p], welded[q], dp / (dp - dq)));
            }
            if (crossings.Count != 2) return false;
            // 面の表の向きと平面の法線から、線の向きをそろえる（外側の輪と穴の輪で、面積の符号が逆になる）
            Vector3 faceNormal = Vector3.Cross(welded[b] - welded[a], welded[c] - welded[a]);
            Vector3 along = Vector3.Cross(faceNormal, plane.Normal);
            bool forward = Vector3.Dot(points[1] - points[0], along) >= 0f;
            segment.EdgeA = crossings[0];
            segment.EdgeB = crossings[1];
            segment.From = forward ? points[0] : points[1];
            segment.To = forward ? points[1] : points[0];
            return true;
        }

        static long EdgeKey(int p, int q)
        {
            int low = Mathf.Min(p, q), high = Mathf.Max(p, q);
            return ((long)low << 32) | (uint)high;
        }

        static void CountUse(Dictionary<long, int> uses, long key)
        {
            int count;
            uses.TryGetValue(key, out count);
            uses[key] = count + 1;
        }

        /// <summary>辺でつながった線をまとめて、輪ごとに面積と閉じているかを出す</summary>
        static Result Summarize(List<Segment> segments, Dictionary<long, int> edgeUse, SlicePlane plane)
        {
            var ids = new Dictionary<long, int>(EdgeKeyComparer.Instance);
            foreach (long key in edgeUse.Keys) ids[key] = ids.Count;
            var groups = new UnionFind(ids.Count);
            foreach (Segment segment in segments) groups.Join(ids[segment.EdgeA], ids[segment.EdgeB]);

            var area = new Dictionary<int, double>();
            var open = new HashSet<int>();
            foreach (Segment segment in segments)
            {
                int root = groups.Find(ids[segment.EdgeA]);
                double add = 0.5 * Vector3.Dot(Vector3.Cross(segment.From - plane.Point, segment.To - plane.Point), plane.Normal);
                double sum;
                area.TryGetValue(root, out sum);
                area[root] = sum + add;
                if (edgeUse[segment.EdgeA] != 2 || edgeUse[segment.EdgeB] != 2) open.Add(root);
            }
            return Classify(area, open);
        }

        /// <summary>いちばん大きい輪の符号を「外」として、輪を外側と穴に分ける</summary>
        static Result Classify(Dictionary<int, double> area, HashSet<int> open)
        {
            var result = new Result();
            double largest = 0.0;
            foreach (KeyValuePair<int, double> pair in area)
            {
                if (!open.Contains(pair.Key) && System.Math.Abs(pair.Value) > System.Math.Abs(largest)) largest = pair.Value;
            }
            foreach (KeyValuePair<int, double> pair in area)
            {
                if (open.Contains(pair.Key))
                {
                    result.OpenChains++;
                    continue;
                }
                result.Loops++;
                result.Area += pair.Value * System.Math.Sign(largest);
                if (pair.Value * largest >= 0) result.OuterLoops++;
                else result.HoleLoops++;
            }
            result.Area = System.Math.Abs(result.Area);
            return result;
        }
    }
}
