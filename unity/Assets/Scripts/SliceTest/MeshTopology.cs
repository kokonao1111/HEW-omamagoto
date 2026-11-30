using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>位置が（ほぼ）同じ頂点に、同じ番号を付ける</summary>
    public static class VertexWelder
    {
        /// <summary>positions[i] の新しい番号を返す。tolerance 以内の頂点は同じ番号になる</summary>
        public static int[] Weld(Vector3[] positions, float tolerance, out int weldedCount)
        {
            // tolerance の大きさの升目に分けて、まわりの 27 升だけを探す
            var heads = new Dictionary<Vector3Int, int>(positions.Length, CellComparer.Instance);
            var next = new List<int>();
            var representatives = new List<Vector3>();
            var result = new int[positions.Length];
            float squared = tolerance * tolerance;

            for (int i = 0; i < positions.Length; i++)
            {
                Vector3 p = positions[i];
                Vector3Int cell = Vector3Int.FloorToInt(p / tolerance);
                int found = FindNear(heads, next, representatives, cell, p, squared);
                if (found < 0)
                {
                    found = representatives.Count;
                    representatives.Add(p);
                    int head;
                    next.Add(heads.TryGetValue(cell, out head) ? head : -1);
                    heads[cell] = found;
                }
                result[i] = found;
            }
            weldedCount = representatives.Count;
            return result;
        }

        static int FindNear(Dictionary<Vector3Int, int> heads, List<int> next, List<Vector3> representatives,
            Vector3Int cell, Vector3 p, float squared)
        {
            for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dz = -1; dz <= 1; dz++)
            {
                int index;
                if (!heads.TryGetValue(new Vector3Int(cell.x + dx, cell.y + dy, cell.z + dz), out index)) continue;
                for (; index >= 0; index = next[index])
                {
                    if ((representatives[index] - p).sqrMagnitude <= squared) return index;
                }
            }
            return -1;
        }
    }

    /// <summary>
    /// 升目の番号の比べ方。Vector3Int のもとのハッシュは近い升目どうしでぶつかりやすく、
    /// 100 万頂点をこえると遅くなるので、よく混ぜたハッシュを使う
    /// </summary>
    sealed class CellComparer : IEqualityComparer<Vector3Int>
    {
        public static readonly CellComparer Instance = new CellComparer();

        public bool Equals(Vector3Int a, Vector3Int b)
        {
            return a.x == b.x && a.y == b.y && a.z == b.z;
        }

        public int GetHashCode(Vector3Int cell)
        {
            unchecked
            {
                return (cell.x * 73856093) ^ (cell.y * 19349663) ^ (cell.z * 83492791);
            }
        }
    }

    /// <summary>
    /// 辺の番号（2 つの頂点の番号をつないだ long）の比べ方。long のもとのハッシュは上と下の 32 bit の xor で、
    /// となりどうしの頂点の辺がほとんど同じ値になる（ブロッコリーでは 500 万本の辺が 5 千通りにしかならず、何時間も止まった）。
    /// よく混ぜたハッシュを使う
    /// </summary>
    public sealed class EdgeKeyComparer : IEqualityComparer<long>
    {
        public static readonly EdgeKeyComparer Instance = new EdgeKeyComparer();

        public bool Equals(long a, long b)
        {
            return a == b;
        }

        public int GetHashCode(long key)
        {
            unchecked
            {
                ulong x = (ulong)key;
                x ^= x >> 33;
                x *= 0xff51afd7ed558ccdUL;
                x ^= x >> 33;
                x *= 0xc4ceb9fe1a85ec53UL;
                x ^= x >> 33;
                return (int)x ^ (int)(x >> 32);
            }
        }
    }

    /// <summary>辺がいくつの三角形に、どちらの向きで使われているかを数える表</summary>
    public sealed class EdgeTable
    {
        public struct Use
        {
            public int Count; // 使われている三角形の数
            public int Net;   // 向き（小さい番号 → 大きい番号を +1、逆を -1）の合計。表裏がそろっていれば 0
            public int From;  // 最初に使われたときの向き
            public int To;
        }

        public readonly Dictionary<long, Use> Uses = new Dictionary<long, Use>(EdgeKeyComparer.Instance);

        public void AddTriangle(int a, int b, int c)
        {
            AddEdge(a, b);
            AddEdge(b, c);
            AddEdge(c, a);
        }

        void AddEdge(int from, int to)
        {
            int low = Mathf.Min(from, to), high = Mathf.Max(from, to);
            long key = ((long)low << 32) | (uint)high;
            Use use;
            if (!Uses.TryGetValue(key, out use)) use = new Use { From = from, To = to };
            use.Count++;
            use.Net += from < to ? 1 : -1;
            Uses[key] = use;
        }
    }

    /// <summary>つながっている点のまとまりの数を数える（切り口の輪の数を出すため）</summary>
    public sealed class UnionFind
    {
        readonly int[] parent;
        readonly HashSet<int> touched = new HashSet<int>();

        public UnionFind(int count)
        {
            parent = new int[count];
            for (int i = 0; i < count; i++) parent[i] = i;
        }

        public void Join(int a, int b)
        {
            touched.Add(a);
            touched.Add(b);
            parent[Root(a)] = Root(b);
        }

        /// <summary>Join で出てきた点が、いくつのまとまりに分かれているか</summary>
        public int GroupCount
        {
            get
            {
                var roots = new HashSet<int>();
                foreach (int node in touched) roots.Add(Root(node));
                return roots.Count;
            }
        }

        /// <summary>node が入っているまとまりの代表</summary>
        public int Find(int node)
        {
            return Root(node);
        }

        int Root(int node)
        {
            while (parent[node] != node)
            {
                parent[node] = parent[parent[node]];
                node = parent[node];
            }
            return node;
        }
    }
}
