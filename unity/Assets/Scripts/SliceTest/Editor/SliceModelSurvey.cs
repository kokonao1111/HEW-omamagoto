using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 切る前の GLB の作りを、部品ごとに調べる（「GLB にどんな加工が要るか」の材料）。
    /// 閉じているか・ひとかたまりの数・頂点の情報・マテリアル・平面 (a)(b) での断面の輪・外接箱が重なる部品の数。
    /// 結果：Logs/SliceTest/survey_parts.csv
    /// </summary>
    public static class SliceModelSurvey
    {
        const string Header =
            "model,part,triangles,vertices,submeshes,index,islands,boundary_edges,nonmanifold_edges,flipped_edges,closed,volume_cm3,"
            + "size_mm,attributes,materials,"
            + "a_loops,a_outer,a_holes,a_open_chains,a_area_cm2,b_loops,b_outer,b_holes,b_open_chains,b_area_cm2,aabb_overlaps,part_ms";

        /// <summary>1 モデルの上限（秒）。こえたら残りの部品は調べずに「打ち切り」と書く（エディターが止まらないように）</summary>
        const double TimeLimitSeconds = 120.0;

        [MenuItem("Omamagoto/切断の検証/丸ごと版の作りを調べる（第 2 段階）")]
        public static void RunAll()
        {
            foreach (string modelPath in SliceBenchmark.WholeModels) RunModel(modelPath);
        }

        /// <summary>1 モデルを調べて、survey_parts.csv に書き足す</summary>
        public static void RunModel(string modelPath)
        {
            GameObject model = SliceBenchmark.PlaceTemporarily(modelPath);
            var rows = new List<string>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                AddRows(model, rows, watch);
            }
            finally
            {
                Object.DestroyImmediate(model);
            }
            string path = SliceLog.AppendCsv("survey_parts.csv", Header, rows);
            Debug.Log("[SliceTest] GLB の作りを調べた：" + modelPath + "（" + watch.Elapsed.TotalSeconds.ToString("F1") + " 秒）" + path);
        }

        static void AddRows(GameObject model, List<string> rows, System.Diagnostics.Stopwatch watch)
        {
            Bounds modelBounds = SliceScenario.WorldBounds(model);
            SlicePlane planeA = SliceScenario.PlaneFor(SliceCase.Horizontal, 0, modelBounds);
            SlicePlane planeB = SliceScenario.PlaneFor(SliceCase.Vertical, 0, modelBounds);
            MeshRenderer[] renderers = model.GetComponentsInChildren<MeshRenderer>();
            foreach (MeshRenderer renderer in renderers)
            {
                if (watch.Elapsed.TotalSeconds > TimeLimitSeconds)
                {
                    rows.Add(SliceLog.Row(model.name, Quote(renderer.name), "打ち切り（" + TimeLimitSeconds + " 秒をこえた）"));
                    continue;
                }
                double startMs = watch.Elapsed.TotalMilliseconds;
                Mesh mesh = renderer.GetComponent<MeshFilter>().sharedMesh;
                MeshCheckResult check = MeshCheck.Check(mesh, mesh.bounds.center, null, -1);
                SectionContour.Result a = SectionContour.Measure(mesh, planeA.ToLocal(renderer.transform));
                SectionContour.Result b = SectionContour.Measure(mesh, planeB.ToLocal(renderer.transform));
                // 部品の Transform に拡大・縮小があるので、体積と面積はワールドの大きさに直す
                float scale = renderer.transform.lossyScale.x;
                rows.Add(SliceLog.Row(model.name, Quote(renderer.name), check.Triangles, check.Vertices, mesh.subMeshCount,
                    mesh.indexFormat, check.Islands, check.BoundaryEdges, check.NonManifoldEdges, check.FlippedEdges, check.Closed,
                    SliceLog.Number(check.Volume * scale * scale * scale * 1e6, 4), Quote(SizeMillimeters(renderer.bounds.size)),
                    Quote(check.Attributes), Quote(DescribeMaterials(renderer.sharedMaterials)),
                    a.Loops, a.OuterLoops, a.HoleLoops, a.OpenChains, SliceLog.Number(a.Area * scale * scale * 1e4, 3),
                    b.Loops, b.OuterLoops, b.HoleLoops, b.OpenChains, SliceLog.Number(b.Area * scale * scale * 1e4, 3),
                    CountOverlaps(renderer, renderers), SliceLog.Number(watch.Elapsed.TotalMilliseconds - startMs, 0)));
            }
        }

        /// <summary>外接箱（ワールド）がこの部品と重なる、ほかの部品の数（外接箱だけなので、本当に重なっているとはかぎらない）</summary>
        static int CountOverlaps(MeshRenderer target, MeshRenderer[] all)
        {
            int count = 0;
            foreach (MeshRenderer other in all)
            {
                if (other != target && other.bounds.Intersects(target.bounds)) count++;
            }
            return count;
        }

        /// <summary>マテリアルの種類（シェーダー・不透明か透明か・両面か・クリアコートなど・テクスチャ）</summary>
        static string DescribeMaterials(Material[] materials)
        {
            var seen = new HashSet<Material>();
            var parts = new List<string>();
            foreach (Material material in materials)
            {
                if (material == null || !seen.Add(material)) continue;
                string surface = material.HasProperty("_Surface") && material.GetFloat("_Surface") > 0.5f ? "透明" : "不透明";
                string cull = material.HasProperty("_Cull") && material.GetFloat("_Cull") < 0.5f ? "両面" : "片面";
                var textures = new List<string>();
                foreach (string name in material.GetTexturePropertyNames())
                {
                    if (material.GetTexture(name) != null) textures.Add(name);
                }
                parts.Add(material.name + "[" + material.shader.name.Replace("Shader Graphs/", "") + " " + surface + " " + cull
                    + " kw:" + string.Join("|", material.shaderKeywords) + " tex:" + string.Join("|", textures.ToArray()) + "]");
            }
            return string.Join(" ", parts.ToArray());
        }

        static string SizeMillimeters(Vector3 size)
        {
            return (size.x * 1000f).ToString("F1") + "x" + (size.y * 1000f).ToString("F1") + "x" + (size.z * 1000f).ToString("F1");
        }

        static string Quote(string text)
        {
            return "\"" + text.Replace("\"", "'") + "\"";
        }
    }
}
