using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 切ったあとの片側（上側か下側）の頂点と三角形。元の頂点は 1 回だけ写して使い回す（頂点を共有する）。
    /// まだ Mesh ではないので、別スレッドで作ってよい
    /// </summary>
    public sealed class PieceData
    {
        readonly MeshSnapshot source;
        readonly int[] remap;                              // 元の頂点の番号 → この片側の番号（-1 はまだ）
        readonly List<int> edgeRemap = new List<int>();    // 切り口の新しい頂点の番号 → この片側の番号

        public readonly List<Vector3> Positions;
        public readonly List<Vector3> Normals;
        public readonly List<Vector4> Tangents;
        public readonly List<Color> Colors;
        public readonly List<Vector4>[] Uvs = new List<Vector4>[MeshSnapshot.UvChannels];
        public readonly List<int> WeldIds;                 // 位置でまとめた番号（もう一度切るときの準備として引き継ぐ）
        public readonly List<int>[] Indices;               // サブメッシュごとの三角形

        public PieceData(MeshSnapshot source, int submeshCount)
        {
            this.source = source;
            remap = new int[source.VertexCount];
            for (int i = 0; i < remap.Length; i++) remap[i] = -1;
            int capacity = source.VertexCount / 2 + 16;
            Positions = new List<Vector3>(capacity);
            WeldIds = new List<int>(capacity);
            if (source.Normals != null) Normals = new List<Vector3>(capacity);
            if (source.Tangents != null) Tangents = new List<Vector4>(capacity);
            if (source.Colors != null) Colors = new List<Color>(capacity);
            for (int channel = 0; channel < Uvs.Length; channel++)
            {
                if (source.Uvs[channel] != null) Uvs[channel] = new List<Vector4>(capacity);
            }
            Indices = new List<int>[submeshCount];
            for (int submesh = 0; submesh < submeshCount; submesh++) Indices[submesh] = new List<int>();
        }

        public MeshSnapshot Source
        {
            get { return source; }
        }

        /// <summary>元の頂点 i のこの片側での番号（はじめて使うときに写す）</summary>
        public int MapOriginal(int i)
        {
            if (remap[i] >= 0) return remap[i];
            remap[i] = Positions.Count;
            Positions.Add(source.Positions[i]);
            WeldIds.Add(source.WeldIds[i]);
            if (Normals != null) Normals.Add(source.Normals[i]);
            if (Tangents != null) Tangents.Add(source.Tangents[i]);
            if (Colors != null) Colors.Add(source.Colors[i]);
            for (int channel = 0; channel < Uvs.Length; channel++)
            {
                if (Uvs[channel] != null) Uvs[channel].Add(source.Uvs[channel][i]);
            }
            return remap[i];
        }

        /// <summary>切り口の新しい頂点 edge のこの片側での番号（はじめて使うときに、辺の両はしの頂点を混ぜて作る）</summary>
        public int MapEdgePoint(EdgePoint edge)
        {
            while (edgeRemap.Count <= edge.Id) edgeRemap.Add(-1);
            if (edgeRemap[edge.Id] >= 0) return edgeRemap[edge.Id];
            edgeRemap[edge.Id] = Positions.Count;
            int a = edge.From, b = edge.To;
            float t = edge.T;
            Positions.Add(edge.Position);
            WeldIds.Add(edge.WeldId);
            if (Normals != null) Normals.Add(Vector3.Lerp(source.Normals[a], source.Normals[b], t).normalized);
            if (Tangents != null) Tangents.Add(LerpTangent(source.Tangents[a], source.Tangents[b], t));
            if (Colors != null) Colors.Add(Color.Lerp(source.Colors[a], source.Colors[b], t));
            for (int channel = 0; channel < Uvs.Length; channel++)
            {
                if (Uvs[channel] != null) Uvs[channel].Add(Vector4.Lerp(source.Uvs[channel][a], source.Uvs[channel][b], t));
            }
            return edgeRemap[edge.Id];
        }

        /// <summary>接線の xyz は混ぜて長さを 1 に、w（向きの符号）は近いほうの頂点のものを使う</summary>
        static Vector4 LerpTangent(Vector4 a, Vector4 b, float t)
        {
            Vector3 direction = Vector3.Lerp(a, b, t).normalized;
            return new Vector4(direction.x, direction.y, direction.z, t < 0.5f ? a.w : b.w);
        }

        /// <summary>ふたの頂点を足す（法線は平面の向き、UV は平面に投影した座標、頂点色は白）</summary>
        public int AddCapVertex(Vector3 position, int weldId, Vector3 normal, Vector4 tangent, Vector2 uv)
        {
            int index = Positions.Count;
            Positions.Add(position);
            WeldIds.Add(weldId);
            if (Normals != null) Normals.Add(normal);
            if (Tangents != null) Tangents.Add(tangent);
            if (Colors != null) Colors.Add(Color.white);
            for (int channel = 0; channel < Uvs.Length; channel++)
            {
                if (Uvs[channel] != null) Uvs[channel].Add(new Vector4(uv.x, uv.y, 0f, 0f));
            }
            return index;
        }

        /// <summary>
        /// 三角形を足す。2 つ以上の頂点がまったく同じ位置（面積 0）なら捨てる。
        /// Vector3 の == は 0.00001 以内を同じとみなすので使わず、Equals（完全一致）で比べる
        /// </summary>
        public bool AddTriangle(int submesh, int a, int b, int c)
        {
            Vector3 pa = Positions[a], pb = Positions[b], pc = Positions[c];
            if (pa.Equals(pb) || pb.Equals(pc) || pc.Equals(pa)) return false;
            List<int> list = Indices[submesh];
            list.Add(a);
            list.Add(b);
            list.Add(c);
            return true;
        }

        public int TriangleCount
        {
            get
            {
                int count = 0;
                foreach (List<int> list in Indices) count += list.Count / 3;
                return count;
            }
        }
    }
}
