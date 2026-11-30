using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// ふたが本当の断面（切り口のふちが囲む所）をどれだけおおっているかを、平面を細かい升目に分けてぬって調べる。
    /// おおえていない所＝ふたの欠け（中が見える穴）、断面の外にはみ出した所＝はみ出し
    /// </summary>
    public static class CapCoverage
    {
        /// <summary>長い方の辺を、この数の升目に分ける</summary>
        const int Resolution = 1500;

        public struct Result
        {
            public double UncoveredArea;        // 断面のうち、ふたがない所の面積（m²）
            public double LargestUncoveredArea; // そのうち、いちばん大きいひとかたまり（升目のふちの細かいずれと見分けるため）
            public double OverhangArea;         // ふたのうち、断面の外にはみ出した所の面積（m²）
        }

        /// <summary>sectionEdges：断面のふちの辺（2 点ずつ）。capTriangles：ふたの三角形（3 点ずつ）</summary>
        public static Result Measure(List<Vector3> sectionEdges, List<Vector3> capTriangles, SlicePlane plane)
        {
            var result = new Result();
            if (sectionEdges.Count == 0) return result;
            var grid = new PlaneGrid(plane, sectionEdges, capTriangles);
            bool[,] inSection = grid.FillEdges(sectionEdges);
            bool[,] inCap = grid.FillTriangles(capTriangles);

            var uncovered = new bool[grid.Width, grid.Height];
            int uncoveredCells = 0, overhangCells = 0;
            for (int x = 0; x < grid.Width; x++)
            {
                for (int y = 0; y < grid.Height; y++)
                {
                    uncovered[x, y] = inSection[x, y] && !inCap[x, y];
                    if (uncovered[x, y]) uncoveredCells++;
                    if (inCap[x, y] && !inSection[x, y]) overhangCells++;
                }
            }
            result.UncoveredArea = uncoveredCells * grid.CellArea;
            result.OverhangArea = overhangCells * grid.CellArea;
            result.LargestUncoveredArea = LargestGroup(uncovered) * grid.CellArea;
            return result;
        }

        /// <summary>true の升目が上下左右でつながったかたまりのうち、いちばん大きいものの升目の数</summary>
        static int LargestGroup(bool[,] cells)
        {
            int width = cells.GetLength(0), height = cells.GetLength(1);
            var seen = new bool[width, height];
            var stack = new Stack<Vector2Int>();
            int largest = 0;
            for (int x = 0; x < width; x++)
            {
                for (int y = 0; y < height; y++)
                {
                    if (!cells[x, y] || seen[x, y]) continue;
                    int size = 0;
                    seen[x, y] = true;
                    stack.Push(new Vector2Int(x, y));
                    while (stack.Count > 0)
                    {
                        Vector2Int cell = stack.Pop();
                        size++;
                        foreach (Vector2Int next in new[] { cell + Vector2Int.right, cell + Vector2Int.left, cell + Vector2Int.up, cell + Vector2Int.down })
                        {
                            if (next.x < 0 || next.y < 0 || next.x >= width || next.y >= height) continue;
                            if (!cells[next.x, next.y] || seen[next.x, next.y]) continue;
                            seen[next.x, next.y] = true;
                            stack.Push(next);
                        }
                    }
                    largest = Mathf.Max(largest, size);
                }
            }
            return largest;
        }

        /// <summary>平面の上の 2 次元の升目</summary>
        sealed class PlaneGrid
        {
            readonly Vector3 axisU, axisV;
            readonly Vector2 min;
            readonly float cell;
            public readonly int Width, Height;

            public double CellArea
            {
                get { return (double)cell * cell; }
            }

            public PlaneGrid(SlicePlane plane, List<Vector3> edges, List<Vector3> triangles)
            {
                axisU = Vector3.Cross(plane.Normal, Mathf.Abs(plane.Normal.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
                axisV = Vector3.Cross(plane.Normal, axisU);
                Vector2 low = new Vector2(float.MaxValue, float.MaxValue), high = new Vector2(float.MinValue, float.MinValue);
                foreach (Vector3 p in edges) { low = Vector2.Min(low, To2D(p)); high = Vector2.Max(high, To2D(p)); }
                foreach (Vector3 p in triangles) { low = Vector2.Min(low, To2D(p)); high = Vector2.Max(high, To2D(p)); }
                Vector2 size = high - low;
                cell = Mathf.Max(Mathf.Max(size.x, size.y) / Resolution, 1e-7f);
                min = low;
                Width = Mathf.CeilToInt(size.x / cell) + 1;
                Height = Mathf.CeilToInt(size.y / cell) + 1;
            }

            Vector2 To2D(Vector3 p)
            {
                return new Vector2(Vector3.Dot(p, axisU), Vector3.Dot(p, axisV));
            }

            Vector2 CellCenter(int x, int y)
            {
                return min + new Vector2((x + 0.5f) * cell, (y + 0.5f) * cell);
            }

            /// <summary>辺で囲まれた所をぬる（横の線ごとに、辺と交わる点の間を交互にぬる）</summary>
            public bool[,] FillEdges(List<Vector3> edges)
            {
                var filled = new bool[Width, Height];
                var crossings = new List<float>();
                for (int y = 0; y < Height; y++)
                {
                    float rowV = CellCenter(0, y).y;
                    crossings.Clear();
                    for (int i = 0; i < edges.Count; i += 2)
                    {
                        Vector2 a = To2D(edges[i]), b = To2D(edges[i + 1]);
                        if ((a.y > rowV) == (b.y > rowV)) continue;
                        crossings.Add(a.x + (rowV - a.y) / (b.y - a.y) * (b.x - a.x));
                    }
                    crossings.Sort();
                    for (int k = 0; k + 1 < crossings.Count; k += 2)
                    {
                        int from = Mathf.Max(0, Mathf.CeilToInt((crossings[k] - min.x) / cell - 0.5f));
                        int to = Mathf.Min(Width - 1, Mathf.FloorToInt((crossings[k + 1] - min.x) / cell - 0.5f));
                        for (int x = from; x <= to; x++) filled[x, y] = true;
                    }
                }
                return filled;
            }

            /// <summary>三角形の中の升目をぬる</summary>
            public bool[,] FillTriangles(List<Vector3> triangles)
            {
                var filled = new bool[Width, Height];
                for (int i = 0; i < triangles.Count; i += 3)
                {
                    Vector2 a = To2D(triangles[i]), b = To2D(triangles[i + 1]), c = To2D(triangles[i + 2]);
                    Vector2 low = Vector2.Min(a, Vector2.Min(b, c)), high = Vector2.Max(a, Vector2.Max(b, c));
                    int x0 = Mathf.Max(0, Mathf.FloorToInt((low.x - min.x) / cell)), x1 = Mathf.Min(Width - 1, Mathf.CeilToInt((high.x - min.x) / cell));
                    int y0 = Mathf.Max(0, Mathf.FloorToInt((low.y - min.y) / cell)), y1 = Mathf.Min(Height - 1, Mathf.CeilToInt((high.y - min.y) / cell));
                    for (int x = x0; x <= x1; x++)
                    {
                        for (int y = y0; y <= y1; y++)
                        {
                            if (Inside(CellCenter(x, y), a, b, c)) filled[x, y] = true;
                        }
                    }
                }
                return filled;
            }

            static bool Inside(Vector2 p, Vector2 a, Vector2 b, Vector2 c)
            {
                float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
                return (d1 >= 0f && d2 >= 0f && d3 >= 0f) || (d1 <= 0f && d2 <= 0f && d3 <= 0f);
            }

            static float Cross(Vector2 u, Vector2 v)
            {
                return u.x * v.y - u.y * v.x;
            }
        }
    }
}
