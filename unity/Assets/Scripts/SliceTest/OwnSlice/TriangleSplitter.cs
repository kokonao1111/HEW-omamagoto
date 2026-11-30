using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>切られた辺の上にできる新しい頂点（辺 1 本につき 1 つ。上側と下側で共有する）</summary>
    public sealed class EdgePoint
    {
        public int Id;
        public int From, To;      // 元の頂点の番号（小さいほうが From）
        public float T;           // From から To へどれだけ進んだか（0〜1）
        public Vector3 Position;
        public int WeldId;        // 位置でまとめた番号
        public int ContourId;     // 切り口の点の番号（位置が同じ辺どうしは同じ番号。輪をつなぐのに使う）
    }

    /// <summary>
    /// 頂点を平面の上（距離 0 以上）と下（負）の 2 つだけに分け、平面をまたぐ三角形を切り分ける。
    /// 「平面の上にのっている」という第 3 の分類は作らない。切り口の線分は向きをそろえて集める
    /// （平面の法線の側から見て、中身が左になる向き）
    /// </summary>
    public sealed class TriangleSplitter
    {
        readonly MeshSnapshot source;
        readonly SlicePlane plane;
        readonly double[] distance;
        readonly Dictionary<long, EdgePoint> edgePoints = new Dictionary<long, EdgePoint>(EdgeKeyComparer.Instance);
        readonly Dictionary<long, int> contourIds = new Dictionary<long, int>(EdgeKeyComparer.Instance);
        int nextWeldId;

        public readonly PieceData Upper;
        public readonly PieceData Lower;
        public readonly List<Vector3> ContourPositions = new List<Vector3>();
        public readonly List<int> ContourWeldIds = new List<int>();
        public readonly List<int> SegmentFrom = new List<int>();
        public readonly List<int> SegmentTo = new List<int>();

        public TriangleSplitter(MeshSnapshot source, SlicePlane plane, int submeshCount)
        {
            this.source = source;
            this.plane = plane;
            distance = new double[source.VertexCount];
            Upper = new PieceData(source, submeshCount);
            Lower = new PieceData(source, submeshCount);
            nextWeldId = MaxOf(source.WeldIds) + 1;
        }

        /// <summary>ぜんぶの三角形を切り分ける。平面をまたぐ三角形が 1 つもなければ false</summary>
        public bool Run()
        {
            Vector3 n = plane.Normal;
            double offset = Vector3.Dot(n, plane.Point);
            Vector3[] positions = source.Positions;
            for (int i = 0; i < positions.Length; i++)
            {
                distance[i] = (double)n.x * positions[i].x + (double)n.y * positions[i].y + (double)n.z * positions[i].z - offset;
            }
            bool crossed = false;
            for (int submesh = 0; submesh < source.Submeshes.Length; submesh++)
            {
                int[] indices = source.Submeshes[submesh];
                for (int i = 0; i < indices.Length; i += 3)
                {
                    crossed |= SplitTriangle(submesh, indices[i], indices[i + 1], indices[i + 2]);
                }
            }
            return crossed;
        }

        bool IsUpper(int vertex)
        {
            return distance[vertex] >= 0.0;
        }

        /// <summary>三角形 1 つを振り分ける。平面をまたいでいれば 3 つに切って true</summary>
        bool SplitTriangle(int submesh, int a, int b, int c)
        {
            bool ua = IsUpper(a), ub = IsUpper(b), uc = IsUpper(c);
            if (ua == ub && ub == uc)
            {
                PieceData piece = ua ? Upper : Lower;
                piece.AddTriangle(submesh, piece.MapOriginal(a), piece.MapOriginal(b), piece.MapOriginal(c));
                return false;
            }
            // ひとりだけ反対側にいる頂点（lone）が先頭になるように、並びの順をたもったまま回す
            if (ua != ub && ua != uc) Cut(submesh, a, b, c, ua);
            else if (ub != ua && ub != uc) Cut(submesh, b, c, a, ub);
            else Cut(submesh, c, a, b, uc);
            return true;
        }

        /// <summary>lone の側に 1 つ（lone, P, Q）、反対側に 2 つ（P, b, c）（P, c, Q）。P は辺 lone-b、Q は辺 lone-c の上</summary>
        void Cut(int submesh, int lone, int b, int c, bool loneIsUpper)
        {
            EdgePoint p = PointOnEdge(lone, b);
            EdgePoint q = PointOnEdge(lone, c);
            PieceData loneSide = loneIsUpper ? Upper : Lower;
            PieceData otherSide = loneIsUpper ? Lower : Upper;

            loneSide.AddTriangle(submesh, loneSide.MapOriginal(lone), loneSide.MapEdgePoint(p), loneSide.MapEdgePoint(q));
            int op = otherSide.MapEdgePoint(p), ob = otherSide.MapOriginal(b), oc = otherSide.MapOriginal(c);
            otherSide.AddTriangle(submesh, op, ob, oc);
            otherSide.AddTriangle(submesh, op, oc, otherSide.MapEdgePoint(q));

            // 三角形の並び（表から見て反時計回り）では、P→Q の左が lone の側。上側が左になる向きで記録する
            if (loneIsUpper) AddSegment(p.ContourId, q.ContourId);
            else AddSegment(q.ContourId, p.ContourId);
        }

        void AddSegment(int from, int to)
        {
            SegmentFrom.Add(from);
            SegmentTo.Add(to);
        }

        /// <summary>辺 a-b の上の新しい頂点（同じ辺ならいつも同じものを返す）</summary>
        EdgePoint PointOnEdge(int a, int b)
        {
            int from = Mathf.Min(a, b), to = Mathf.Max(a, b);
            long key = ((long)from << 32) | (uint)to;
            EdgePoint point;
            if (edgePoints.TryGetValue(key, out point)) return point;

            double df = distance[from], dt = distance[to];
            float t = (float)(df / (df - dt));
            point = new EdgePoint { Id = edgePoints.Count, From = from, To = to, T = t };
            point.Position = t <= 0f ? source.Positions[from] : t >= 1f ? source.Positions[to]
                : Vector3.LerpUnclamped(source.Positions[from], source.Positions[to], t);
            point.ContourId = ContourIdOf(from, to, point);
            point.WeldId = ContourWeldIds[point.ContourId];
            edgePoints.Add(key, point);
            return point;
        }

        /// <summary>
        /// 切り口の点の番号。位置でまとめた番号どうしの辺で見分ける（UV の境目で頂点が分かれていても、同じ位置なら同じ点）
        /// </summary>
        int ContourIdOf(int from, int to, EdgePoint point)
        {
            int wf = source.WeldIds[from], wt = source.WeldIds[to];
            long key = ((long)Mathf.Min(wf, wt) << 32) | (uint)Mathf.Max(wf, wt);
            int id;
            if (contourIds.TryGetValue(key, out id)) return id;
            id = ContourPositions.Count;
            contourIds.Add(key, id);
            ContourPositions.Add(point.Position);
            // 交点が元の頂点とちょうど重なったら、その頂点の番号を使う（次に切るときも同じ位置としてつながる）
            ContourWeldIds.Add(point.T <= 0f ? wf : point.T >= 1f ? wt : nextWeldId++);
            return id;
        }

        static int MaxOf(int[] values)
        {
            int max = -1;
            foreach (int value in values) max = Mathf.Max(max, value);
            return max;
        }
    }
}
