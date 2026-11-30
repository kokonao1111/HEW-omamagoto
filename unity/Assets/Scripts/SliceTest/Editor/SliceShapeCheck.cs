using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 小さなテスト用の形を EzySlice で切って、ふたの作り方（凹・空洞・島・32 bit・サブメッシュ）を数と絵で確かめる。
    /// 結果：Logs/SliceTest/shapes_check.csv と shape_*.png
    /// </summary>
    public static class SliceShapeCheck
    {
        // 形は、にんじんから離れた所に置く（スクリーンショットに写りこまないように）
        static readonly Vector3 Place = new Vector3(5f, 1f, 0f);

        struct ShapeCase
        {
            public string Label;
            public System.Func<Mesh> Build;
            public Vector3 Normal;
            public float Offset; // 平面を中心から法線の向きにずらす距離（m）
        }

        static ShapeCase[] Cases()
        {
            return new[]
            {
                new ShapeCase { Label = "convex_box", Build = TestShapes.ConvexBox, Normal = Vector3.up },
                new ShapeCase { Label = "concave_u", Build = TestShapes.ConcaveU, Normal = Vector3.up },
                new ShapeCase { Label = "tube_ring", Build = TestShapes.Tube, Normal = Vector3.up },
                // 中心を通る縦の面は、筒の頂点の列（x = 0）をちょうど通る。ずらした面とくらべる
                new ShapeCase { Label = "tube_two_islands_on_vertices", Build = TestShapes.Tube, Normal = Vector3.right },
                new ShapeCase { Label = "tube_two_islands_offset", Build = TestShapes.Tube, Normal = Vector3.right, Offset = 0.013f },
                new ShapeCase { Label = "hollow_box", Build = TestShapes.HollowBox, Normal = Vector3.up },
                new ShapeCase { Label = "two_islands", Build = TestShapes.TwoIslands, Normal = Vector3.up },
                // 中心を通る水平の面は、球の赤道の頂点の列をちょうど通る。ずらした面とくらべる
                new ShapeCase { Label = "sphere_32bit_on_vertices", Build = TestShapes.Sphere32, Normal = Vector3.up },
                new ShapeCase { Label = "sphere_32bit_offset", Build = TestShapes.Sphere32, Normal = Vector3.up, Offset = 0.013f },
                new ShapeCase { Label = "two_submesh_box", Build = TestShapes.TwoSubmeshBox, Normal = Vector3.right },
            };
        }

        [MenuItem("Omamagoto/切断の検証/テスト用の形を切る")]
        public static void Run()
        {
            Run(false);
        }

        [MenuItem("Omamagoto/切断の検証/テスト用の形を切る（自作）")]
        public static void RunOwn()
        {
            Run(true);
        }

        /// <summary>own：自作の切断で切る（ファイル名の頭に own_ が付く）</summary>
        public static void Run(bool own)
        {
            string prefix = own ? "own_" : "";
            var rows = new List<string>();
            Material side = SliceCapMaterial.Create(new Color(0.55f, 0.6f, 0.65f));
            Material sideSecond = SliceCapMaterial.Create(new Color(0.3f, 0.45f, 0.9f));
            Material cap = SliceCapMaterial.Create(SliceCapMaterial.DefaultColor);
            IMeshSlicer meshSlicer = own ? (IMeshSlicer)new OwnMeshSlicer() : new EzyMeshSlicer();
            var slicer = new ModelSlicer(meshSlicer, cap) { Gap = 0.04f };
            foreach (ShapeCase shape in Cases())
            {
                RunCase(shape, slicer, new[] { side, sideSecond }, rows, prefix);
            }
            foreach (Material material in new[] { side, sideSecond, cap }) Object.DestroyImmediate(material);
            string path = SliceLog.WriteCsv(prefix + "shapes_check.csv", SliceCheckCsv.Header, rows);
            Debug.Log("[SliceTest] テスト用の形の結果：" + path);
        }

        static void RunCase(ShapeCase shape, ModelSlicer slicer, Material[] sideMaterials, List<string> rows, string prefix)
        {
            Mesh mesh = shape.Build();
            GameObject model = CreateModel(shape.Label, mesh, sideMaterials);
            var input = MeshCheck.Check(mesh, mesh.bounds.center, null, -1);
            rows.Add(SliceCheckCsv.Row(shape.Label, 0, mesh.name, "input", input, mesh.subMeshCount));

            var plane = new SlicePlane(model.transform.position + shape.Normal * shape.Offset, shape.Normal);
            ModelSliceResult result = slicer.Slice(model, plane);
            if (result == null)
            {
                Debug.LogWarning("[SliceTest] " + shape.Label + " は切れなかった");
                Object.DestroyImmediate(model);
                Object.DestroyImmediate(mesh);
                return;
            }
            PartSliceRecord part = result.Parts[0];
            AddOutputRows(shape.Label, part, mesh.bounds.center, rows);
            SliceSnapshot.CaptureCut(prefix + "shape_" + shape.Label, result, plane);

            result.UpperModel.GetComponent<SliceModel>().DestroyWithMeshes();
            result.LowerModel.GetComponent<SliceModel>().DestroyWithMeshes();
            Object.DestroyImmediate(mesh);
        }

        static void AddOutputRows(string label, PartSliceRecord part, Vector3 volumeOrigin, List<string> rows)
        {
            if (part.Outcome != PartOutcome.Cut)
            {
                rows.Add(SliceLog.Row(label, 1, part.Name, part.Outcome));
                return;
            }
            var upper = MeshCheck.Check(part.Upper, volumeOrigin, part.LocalPlane, part.CapSubmesh);
            var lower = MeshCheck.Check(part.Lower, volumeOrigin, part.LocalPlane, part.CapSubmesh);
            rows.Add(SliceCheckCsv.Row(label, 1, part.Name, "upper", upper, part.Upper.subMeshCount));
            rows.Add(SliceCheckCsv.Row(label, 1, part.Name, "lower", lower, part.Lower.subMeshCount));
        }

        static GameObject CreateModel(string label, Mesh mesh, Material[] sideMaterials)
        {
            var model = new GameObject("shape_" + label);
            model.transform.position = Place;
            model.AddComponent<SliceModel>();
            var part = new GameObject(mesh.name);
            part.transform.SetParent(model.transform, false);
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var materials = new Material[mesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++) materials[i] = sideMaterials[Mathf.Min(i, sideMaterials.Length - 1)];
            part.AddComponent<MeshRenderer>().sharedMaterials = materials;
            return model;
        }
    }
}
