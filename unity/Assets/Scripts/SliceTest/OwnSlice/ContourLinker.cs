using System.Collections.Generic;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 向きのついた切り口の線分（点の番号 from → to）をつないで、輪にする。
    /// 閉じた輪だけをふたに使う。終わりのある線（厚みのない面の断面）は数だけ数えて、無理につながない
    /// </summary>
    public sealed class ContourLinker
    {
        public readonly List<List<int>> Loops = new List<List<int>>();
        public int OpenChains { get; private set; }

        public ContourLinker(int pointCount, List<int> segmentFrom, List<int> segmentTo)
        {
            // 点ごとに、そこから出る線分の一覧（たいていは 1 本）
            var outgoing = new List<int>[pointCount];
            var incoming = new int[pointCount];
            for (int s = 0; s < segmentFrom.Count; s++)
            {
                int from = segmentFrom[s];
                if (outgoing[from] == null) outgoing[from] = new List<int>(1);
                outgoing[from].Add(s);
                incoming[segmentTo[s]]++;
            }
            var used = new bool[segmentFrom.Count];
            // 先に、入ってくる線分のない点から歩く（終わりのある線）
            for (int point = 0; point < pointCount; point++)
            {
                if (incoming[point] == 0 && outgoing[point] != null) Walk(point, outgoing, used, segmentTo);
            }
            for (int s = 0; s < segmentFrom.Count; s++)
            {
                if (!used[s]) Walk(segmentFrom[s], outgoing, used, segmentTo);
            }
        }

        /// <summary>start から、まだ使っていない線分をたどる。start に戻れば輪、戻れなければ終わりのある線</summary>
        void Walk(int start, List<int>[] outgoing, bool[] used, List<int> segmentTo)
        {
            var points = new List<int> { start };
            int current = start;
            while (true)
            {
                int next = NextUnused(outgoing[current], used);
                if (next < 0) break;
                used[next] = true;
                current = segmentTo[next];
                if (current == start) break;
                points.Add(current);
            }
            if (current == start && points.Count >= 2) Loops.Add(points);
            else OpenChains++;
        }

        static int NextUnused(List<int> segments, bool[] used)
        {
            if (segments == null) return -1;
            foreach (int s in segments)
            {
                if (!used[s]) return s;
            }
            return -1;
        }
    }
}
