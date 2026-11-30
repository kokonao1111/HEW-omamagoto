using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>MeshCheck.Check の結果。辺の数は「位置が同じ頂点をまとめた」あとで数える</summary>
    public sealed class MeshCheckResult
    {
        public int Vertices;              // Mesh の頂点の数（まとめる前）
        public int WeldedVertices;        // 位置が同じ頂点をまとめたあとの数
        public int Triangles;
        public int DegenerateTriangles;   // まとめたら 2 つ以上の頂点が重なった三角形（辺の数からは外す）
        public int BoundaryEdges;         // 1 つの三角形にしか使われていない辺（＝穴のふち）
        public int BoundaryEdgesOnPlane;  // そのうち、切った平面の上にある辺（＝切り口のすき間）
        public int NonManifoldEdges;      // 3 つ以上の三角形に使われている辺
        public int FlippedEdges;          // 2 つの三角形に同じ向きで使われている辺（面の向きがそろっていない）
        public int Islands;               // つながっていない、ひとかたまりの数
        public double Volume;             // 符号つき体積（m³。閉じていないときは参考の値）
        public int CapTrianglesOnPlane;   // ふたのサブメッシュのうち、今回の平面の上にある三角形
        public double CapArea;            // その三角形の面積の合計（m²）
        public double SectionArea;        // 今回のふたを除いた面のふちが平面の上で囲む面積（＝本当の断面の面積。m²）
        public int SectionLoops;          // そのふちがいくつの輪に分かれているか
        public CapCoverage.Result Coverage; // ふたの欠け（断面なのにふたがない所）・はみ出し（m²）
        public string Attributes;         // 頂点の情報（UV・法線・接線・UV2・頂点色）

        public bool Closed
        {
            get { return BoundaryEdges == 0 && NonManifoldEdges == 0; }
        }
    }

    /// <summary>
    /// Mesh が閉じているか（穴のふち・3 つ以上に使われる辺）と、体積・切り口の面積を調べる。
    /// 見た目だけに頼らずに、穴やふたの欠け・はみ出しを数で見るため。
    /// </summary>
    public static class MeshCheck
    {
        /// <summary>
        /// 「平面の上にある」とみなす距離（ローカル座標）。EzySlice は平面から 0.0001 以内の頂点を
        /// 平面の上として動かさないので、それより少し広くとる
        /// </summary>
        public const float PlaneTolerance = 1.5e-4f;

        /// <summary>
        /// mesh を調べる。volumeOrigin：体積を出すときの原点。
        /// plane・capSubmesh：切ったあとの Mesh のとき、その平面とふたのサブメッシュ（入力の Mesh なら plane は null）
        /// </summary>
        public static MeshCheckResult Check(Mesh mesh, Vector3 volumeOrigin, SlicePlane? plane, int capSubmesh)
        {
            Vector3[] positions = mesh.vertices;
            var result = new MeshCheckResult { Vertices = positions.Length, Attributes = DescribeAttributes(mesh) };
            int[] weld = VertexWelder.Weld(positions, WeldTolerance(mesh), out result.WeldedVertices);

            var all = new EdgeTable();
            var sides = new EdgeTable();
            var capTriangles = new List<Vector3>();
            var islands = new UnionFind(result.WeldedVertices);
            for (int submesh = 0; submesh < mesh.subMeshCount; submesh++)
            {
                int[] indices = mesh.GetTriangles(submesh);
                for (int i = 0; i < indices.Length; i += 3)
                {
                    int a = indices[i], b = indices[i + 1], c = indices[i + 2];
                    result.Triangles++;
                    result.Volume += TetraVolume(positions[a], positions[b], positions[c], volumeOrigin);
                    // 今回のふた＝ふたのサブメッシュのうち、今回の平面の上にある三角形（前に切ったふたは「面」として扱う）
                    bool isCap = submesh == capSubmesh && plane.HasValue
                        && IsCapOfThisCut(positions[a], positions[b], positions[c], plane.Value);
                    if (isCap) AddCapTriangle(result, capTriangles, positions[a], positions[b], positions[c]);

                    int wa = weld[a], wb = weld[b], wc = weld[c];
                    if (wa == wb || wb == wc || wc == wa)
                    {
                        result.DegenerateTriangles++;
                        continue;
                    }
                    all.AddTriangle(wa, wb, wc);
                    islands.Join(wa, wb);
                    islands.Join(wb, wc);
                    if (!isCap) sides.AddTriangle(wa, wb, wc);
                }
            }

            result.Islands = islands.GroupCount;
            CountEdges(result, all, positions, weld, plane);
            if (plane.HasValue)
            {
                List<Vector3> sectionEdges = MeasureSection(result, sides, positions, weld, plane.Value);
                result.Coverage = CapCoverage.Measure(sectionEdges, capTriangles, plane.Value);
            }
            return result;
        }

        /// <summary>まとめる距離：大きさの 100 万分の 1（にんじんなら約 0.2 µm）</summary>
        static float WeldTolerance(Mesh mesh)
        {
            return Mathf.Max(mesh.bounds.size.magnitude * 1e-6f, 1e-9f);
        }

        /// <summary>原点と三角形でできる四面体の符号つき体積。全部足すと閉じた Mesh の体積になる</summary>
        static double TetraVolume(Vector3 a, Vector3 b, Vector3 c, Vector3 origin)
        {
            Vector3 pa = a - origin, pb = b - origin, pc = c - origin;
            // 外向き（Unity の表）の閉じた Mesh で正になる。Unity の立方体（1 m）で +1 になることを確かめた
            return Vector3.Dot(pa, Vector3.Cross(pb, pc)) / 6.0;
        }

        static bool IsCapOfThisCut(Vector3 a, Vector3 b, Vector3 c, SlicePlane plane)
        {
            return OnPlane(a, plane) && OnPlane(b, plane) && OnPlane(c, plane);
        }

        static void AddCapTriangle(MeshCheckResult result, List<Vector3> capTriangles, Vector3 a, Vector3 b, Vector3 c)
        {
            capTriangles.Add(a);
            capTriangles.Add(b);
            capTriangles.Add(c);
            result.CapTrianglesOnPlane++;
            result.CapArea += Vector3.Cross(b - a, c - a).magnitude * 0.5;
        }

        static bool OnPlane(Vector3 position, SlicePlane plane)
        {
            return Mathf.Abs(plane.Distance(position)) <= PlaneTolerance;
        }

        static void CountEdges(MeshCheckResult result, EdgeTable edges, Vector3[] positions, int[] weld, SlicePlane? plane)
        {
            Vector3[] welded = WeldedPositions(positions, weld, result.WeldedVertices);
            foreach (KeyValuePair<long, EdgeTable.Use> pair in edges.Uses)
            {
                EdgeTable.Use use = pair.Value;
                if (use.Count >= 3) result.NonManifoldEdges++;
                if (use.Count == 2 && use.Net != 0) result.FlippedEdges++;
                if (use.Count != 1) continue;
                result.BoundaryEdges++;
                if (plane.HasValue && OnPlane(welded[use.From], plane.Value) && OnPlane(welded[use.To], plane.Value))
                {
                    result.BoundaryEdgesOnPlane++;
                }
            }
        }

        /// <summary>
        /// ふたを除いた三角形のふちのうち、平面の上にあるものを集めて、断面の面積と輪の数を出す。
        /// 向きのついた辺で面積を足すので、穴（空洞）の分は自然に引かれる。集めた辺（2 点ずつ）を返す
        /// </summary>
        static List<Vector3> MeasureSection(MeshCheckResult result, EdgeTable sides, Vector3[] positions, int[] weld, SlicePlane plane)
        {
            Vector3[] welded = WeldedPositions(positions, weld, result.WeldedVertices);
            var loops = new UnionFind(result.WeldedVertices);
            var edges = new List<Vector3>();
            double area = 0.0;
            foreach (KeyValuePair<long, EdgeTable.Use> pair in sides.Uses)
            {
                EdgeTable.Use use = pair.Value;
                if (use.Count != 1) continue;
                Vector3 from = welded[use.From], to = welded[use.To];
                if (!OnPlane(from, plane) || !OnPlane(to, plane)) continue;
                area += 0.5 * Vector3.Dot(Vector3.Cross(from - plane.Point, to - plane.Point), plane.Normal);
                loops.Join(use.From, use.To);
                edges.Add(from);
                edges.Add(to);
            }
            result.SectionArea = System.Math.Abs(area);
            result.SectionLoops = loops.GroupCount;
            return edges;
        }

        static Vector3[] WeldedPositions(Vector3[] positions, int[] weld, int weldedCount)
        {
            var welded = new Vector3[weldedCount];
            for (int i = 0; i < positions.Length; i++) welded[weld[i]] = positions[i];
            return welded;
        }

        static string DescribeAttributes(Mesh mesh)
        {
            return "uv:" + mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord0)
                + " normal:" + mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Normal)
                + " tangent:" + mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Tangent)
                + " uv2:" + mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.TexCoord1)
                + " color:" + mesh.HasVertexAttribute(UnityEngine.Rendering.VertexAttribute.Color)
                + " index:" + mesh.indexFormat;
        }
    }
}
