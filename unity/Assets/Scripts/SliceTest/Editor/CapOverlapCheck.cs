using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 部品ごとのふたが、同じ平面の上でどれだけ重なっているかを測る（重なった所はちらつく）。
    /// 下側の切れはしの、今回の平面の上にあるふたの三角形を、平面の升目にぬって、2 つ以上の部品がぬった面積を数える。
    /// 結果：Logs/SliceTest/cap_overlap.csv（1 回の切断ごとに 1 行を書き足す）
    /// </summary>
    public static class CapOverlapCheck
    {
        const int Resolution = 1500;
        const string Header = "slicer,model,case,parts_with_cap,cap_union_mm2,overlap_mm2,overlap_ratio";

        /// <summary>モデルを (a)(b)(c) で 1 回ずつ切って測る。own：自作の切断</summary>
        public static void Run(string modelPath, bool own)
        {
            var controller = Object.FindFirstObjectByType<SliceTestController>(FindObjectsInactive.Include);
            GameObject carrot = controller != null ? controller.Source : null;
            bool carrotActive = carrot != null && carrot.activeSelf;
            if (carrot != null) carrot.SetActive(false);
            GameObject source = SliceBenchmark.PlaceTemporarily(modelPath);
            Material cap = SliceCapMaterial.Create(SliceCapMaterial.DefaultColor);
            IMeshSlicer meshSlicer = own ? (IMeshSlicer)new OwnMeshSlicer() : new EzyMeshSlicer();
            var slicer = new ModelSlicer(meshSlicer, cap);
            var rows = new List<string>();
            try
            {
                source.SetActive(false);
                foreach (SliceCase sliceCase in new[] { SliceCase.Horizontal, SliceCase.Vertical, SliceCase.Tilted30 })
                {
                    GameObject target = Object.Instantiate(source);
                    target.SetActive(true);
                    target.AddComponent<SliceModel>();
                    SlicePlane plane = SliceScenario.PlaneFor(sliceCase, 0, SliceScenario.WorldBounds(target));
                    ModelSliceResult result = slicer.Slice(target, plane);
                    if (result != null) rows.Add(Measure(slicer.SlicerName, source.name, sliceCase, result, plane, -slicer.Gap * 0.5f));
                    SliceBenchmarkRunner.DestroyPieces();
                }
            }
            finally
            {
                SliceBenchmarkRunner.DestroyPieces();
                Object.DestroyImmediate(source);
                Object.DestroyImmediate(cap);
                if (carrot != null) carrot.SetActive(carrotActive);
            }
            SliceLog.AppendCsv("cap_overlap.csv", Header, rows);
        }

        static string Measure(string slicerName, string model, SliceCase sliceCase, ModelSliceResult result, SlicePlane plane, float lowerOffset)
        {
            List<List<Vector3>> caps = CollectLowerCaps(result, plane, lowerOffset);
            Vector3 u = Vector3.Cross(plane.Normal, Mathf.Abs(plane.Normal.y) < 0.9f ? Vector3.up : Vector3.forward).normalized;
            Vector3 v = Vector3.Cross(plane.Normal, u);
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue), max = new Vector2(float.MinValue, float.MinValue);
            foreach (List<Vector3> part in caps)
            {
                foreach (Vector3 p in part)
                {
                    var q = new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v));
                    min = Vector2.Min(min, q);
                    max = Vector2.Max(max, q);
                }
            }
            if (caps.Count == 0) return SliceLog.Row(slicerName, model, SliceScenario.Label(sliceCase), 0, 0, 0, 0);
            float cell = Mathf.Max(Mathf.Max(max.x - min.x, max.y - min.y) / Resolution, 1e-7f);
            int width = Mathf.CeilToInt((max.x - min.x) / cell) + 1, height = Mathf.CeilToInt((max.y - min.y) / cell) + 1;
            var counts = new byte[width, height];
            var mark = new bool[width, height];
            foreach (List<Vector3> part in caps)
            {
                System.Array.Clear(mark, 0, mark.Length);
                for (int i = 0; i + 2 < part.Count; i += 3)
                {
                    Fill(mark, min, cell, Project(part[i], u, v), Project(part[i + 1], u, v), Project(part[i + 2], u, v));
                }
                for (int x = 0; x < width; x++)
                for (int y = 0; y < height; y++)
                {
                    if (mark[x, y] && counts[x, y] < 255) counts[x, y]++;
                }
            }
            int union = 0, overlap = 0;
            foreach (byte count in counts)
            {
                if (count >= 1) union++;
                if (count >= 2) overlap++;
            }
            double cellMm2 = (double)cell * cell * 1e6;
            return SliceLog.Row(slicerName, model, SliceScenario.Label(sliceCase), caps.Count, SliceLog.Number(union * cellMm2, 1),
                SliceLog.Number(overlap * cellMm2, 1), SliceLog.Number(union > 0 ? (double)overlap / union : 0, 4));
        }

        /// <summary>下側の切れはしの部品ごとに、今回の平面の上にあるふたの三角形（ワールド座標）</summary>
        static List<List<Vector3>> CollectLowerCaps(ModelSliceResult result, SlicePlane plane, float lowerOffset)
        {
            var caps = new List<List<Vector3>>();
            foreach (MeshFilter filter in result.LowerModel.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                int capIndex = System.Array.FindIndex(renderer.sharedMaterials, m => m != null && m.name.StartsWith("SliceCap"));
                if (capIndex < 0 || capIndex >= mesh.subMeshCount) continue;
                Vector3[] vertices = mesh.vertices;
                int[] triangles = mesh.GetTriangles(capIndex);
                var world = new List<Vector3>();
                for (int i = 0; i < triangles.Length; i += 3)
                {
                    Vector3 a = filter.transform.TransformPoint(vertices[triangles[i]]);
                    Vector3 b = filter.transform.TransformPoint(vertices[triangles[i + 1]]);
                    Vector3 c = filter.transform.TransformPoint(vertices[triangles[i + 2]]);
                    // 下側の切れはしは法線と逆向きに Gap/2 だけ離して置いてあるので、今回のふたは平面から lowerOffset の所にある
                    if (!Near(plane.Distance(a), lowerOffset) || !Near(plane.Distance(b), lowerOffset) || !Near(plane.Distance(c), lowerOffset)) continue;
                    world.Add(a);
                    world.Add(b);
                    world.Add(c);
                }
                if (world.Count > 0) caps.Add(world);
            }
            return caps;
        }

        static bool Near(float distance, float expected)
        {
            return Mathf.Abs(distance - expected) < 2e-4f;
        }

        static Vector2 Project(Vector3 p, Vector3 u, Vector3 v)
        {
            return new Vector2(Vector3.Dot(p, u), Vector3.Dot(p, v));
        }

        static void Fill(bool[,] mark, Vector2 min, float cell, Vector2 a, Vector2 b, Vector2 c)
        {
            int width = mark.GetLength(0), height = mark.GetLength(1);
            Vector2 low = Vector2.Min(a, Vector2.Min(b, c)), high = Vector2.Max(a, Vector2.Max(b, c));
            int x0 = Mathf.Max(0, Mathf.FloorToInt((low.x - min.x) / cell)), x1 = Mathf.Min(width - 1, Mathf.CeilToInt((high.x - min.x) / cell));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((low.y - min.y) / cell)), y1 = Mathf.Min(height - 1, Mathf.CeilToInt((high.y - min.y) / cell));
            for (int x = x0; x <= x1; x++)
            for (int y = y0; y <= y1; y++)
            {
                var p = min + new Vector2((x + 0.5f) * cell, (y + 0.5f) * cell);
                float d1 = Cross(b - a, p - a), d2 = Cross(c - b, p - b), d3 = Cross(a - c, p - c);
                if ((d1 >= 0f && d2 >= 0f && d3 >= 0f) || (d1 <= 0f && d2 <= 0f && d3 <= 0f)) mark[x, y] = true;
            }
        }

        static float Cross(Vector2 a, Vector2 b)
        {
            return a.x * b.y - a.y * b.x;
        }
    }
}
