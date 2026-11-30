using System.Collections.Generic;
using System.Diagnostics;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// いくつもの MeshFilter でできたモデルを、1 つの物としてワールドの平面 1 枚で切る。
    /// 結果は「上側のモデル」「下側のモデル」の 2 つの GameObject（どちらにも SliceModel が付くので、また切れる）。
    /// 平面の片側にしかない部品は切らずに、そのまま振り分ける。元のモデルは消す。
    /// </summary>
    public sealed partial class ModelSlicer
    {
        readonly IMeshSlicer slicer;
        readonly Material capMaterial;

        /// <summary>切ったあと 2 つを法線の向きに離す距離（m）。切り口が見えるように</summary>
        public float Gap = 0.01f;

        public ModelSlicer(IMeshSlicer slicer, Material capMaterial)
        {
            this.slicer = slicer;
            this.capMaterial = capMaterial;
        }

        public string SlicerName
        {
            get { return slicer.Name; }
        }

        /// <summary>切る仕組みが覚えている準備を忘れる（計測で毎回まっさらから始めるため。EzySlice には準備がない）</summary>
        public void ForgetPreparedMeshes()
        {
            var details = slicer as ISliceDetails;
            if (details != null) details.ForgetPreparedMeshes();
        }

        /// <summary>モデルを切る。平面がモデルを横切らない（片側に全部ある）ときは null を返し、何も変えない</summary>
        public ModelSliceResult Slice(GameObject model, SlicePlane worldPlane)
        {
            var result = new ModelSliceResult();
            MeshFilter[] filters = model.GetComponentsInChildren<MeshFilter>();

            var watch = Stopwatch.StartNew();
            foreach (MeshFilter filter in filters)
            {
                result.Parts.Add(SlicePart(filter, worldPlane));
            }
            result.MeshMs = watch.Elapsed.TotalMilliseconds;
            return Finish(model, filters, result, worldPlane);
        }

        /// <summary>部品を切り終えたあと：2 つのモデルを作って、離して置き、元のモデルを消す。片側が空なら null</summary>
        ModelSliceResult Finish(GameObject model, MeshFilter[] filters, ModelSliceResult result, SlicePlane worldPlane)
        {
            if (!HasBothSides(result.Parts))
            {
                DestroyNewMeshes(result);
                return null;
            }

            var watch = Stopwatch.StartNew();
            result.UpperModel = BuildSide(model, filters, result.Parts, true);
            result.LowerModel = BuildSide(model, filters, result.Parts, false);
            result.ObjectsMs = watch.Elapsed.TotalMilliseconds;

            watch.Restart();
            foreach (Mesh mesh in result.NewMeshes())
            {
                mesh.UploadMeshData(false);
            }
            result.UploadMs = watch.Elapsed.TotalMilliseconds;

            MoveApart(result, worldPlane.Normal);
            DestroyOriginal(model, result.Parts);
            return result;
        }

        /// <summary>部品 1 つを切る。片側にしかなければ切らない</summary>
        PartSliceRecord SlicePart(MeshFilter filter, SlicePlane worldPlane)
        {
            PartSliceRecord record = NewRecord(filter, worldPlane);
            if (record.Outcome != PartOutcome.Cut) return record;
            Mesh mesh = record.Input;

            var watch = Stopwatch.StartNew();
            MeshSliceOutput output;
            try
            {
                output = slicer.Slice(mesh, record.LocalPlane, record.CapSubmesh);
            }
            catch (System.Exception exception)
            {
                // 失敗はにぎりつぶさずに記録する。部品は切らずに、外接箱の中心の側へ置く
                record.SliceMs = watch.Elapsed.TotalMilliseconds;
                MarkFailed(record, exception.GetType().Name + ": " + exception.Message);
                return record;
            }
            record.SliceMs = watch.Elapsed.TotalMilliseconds;
            var details = slicer as ISliceDetails;
            if (details != null) record.Detail = details.LastDetail;
            ApplyOutput(record, output);
            return record;
        }

        /// <summary>
        /// 部品の記録を作る。外接箱が平面の片側にあれば、切らずにその側へ（Outcome が WholeUpper / WholeLower）。
        /// 平面にかかれば Outcome は Cut のまま（これから切る）
        /// </summary>
        PartSliceRecord NewRecord(MeshFilter filter, SlicePlane worldPlane)
        {
            Mesh mesh = filter.sharedMesh;
            var record = new PartSliceRecord { Name = filter.name, Input = mesh, Outcome = PartOutcome.Cut };
            record.LocalPlane = worldPlane.ToLocal(filter.transform);
            record.CapSubmesh = CapSubmeshIndex(filter.GetComponent<MeshRenderer>(), mesh);
            record.InputTriangles = MeshCounts.Triangles(mesh);

            int boundsSide = MeshSide.OfBounds(mesh.bounds, record.LocalPlane);
            if (boundsSide != 0)
            {
                record.Outcome = boundsSide > 0 ? PartOutcome.WholeUpper : PartOutcome.WholeLower;
                CountWhole(record);
            }
            return record;
        }

        /// <summary>切る仕組みの結果を記録にうつす。null なら、切れなかった理由を調べて振り分ける</summary>
        void ApplyOutput(PartSliceRecord record, MeshSliceOutput output)
        {
            Mesh mesh = record.Input;
            if (output == null)
            {
                record.SlicerReturnedNull = true;
                if (MeshSide.SpansBothSides(mesh, record.LocalPlane, MeshCheck.PlaneTolerance))
                {
                    MarkFailed(record, "null だが平面の両側に頂点がある");
                    return;
                }
                // 外接箱は平面にかかるが、三角形は片側にしかなかった
                record.Outcome = MeshSide.OfVertices(mesh, record.LocalPlane) >= 0 ? PartOutcome.WholeUpper : PartOutcome.WholeLower;
                CountWhole(record);
                return;
            }
            record.Outcome = PartOutcome.Cut;
            record.Upper = output.Upper;
            record.Lower = output.Lower;
            record.Upper.name = mesh.name + " (upper)";
            record.Lower.name = mesh.name + " (lower)";
            record.UpperTriangles = MeshCounts.Triangles(record.Upper);
            record.LowerTriangles = MeshCounts.Triangles(record.Lower);
        }

        static void CountWhole(PartSliceRecord record)
        {
            if (record.Outcome == PartOutcome.WholeUpper || (record.Outcome == PartOutcome.Failed && record.FailedToUpper))
            {
                record.UpperTriangles = record.InputTriangles;
            }
            else
            {
                record.LowerTriangles = record.InputTriangles;
            }
        }

        static void MarkFailed(PartSliceRecord record, string reason)
        {
            record.Outcome = PartOutcome.Failed;
            record.Error = reason;
            record.FailedToUpper = record.LocalPlane.Distance(record.Input.bounds.center) >= 0f;
            CountWhole(record);
        }

        /// <summary>ふたを入れるサブメッシュ。前に切ったふたがあれば、そこにまとめる（サブメッシュが増え続けないように）</summary>
        int CapSubmeshIndex(MeshRenderer renderer, Mesh mesh)
        {
            Material[] materials = renderer.sharedMaterials;
            int index = System.Array.IndexOf(materials, capMaterial);
            return index >= 0 && index < mesh.subMeshCount ? index : mesh.subMeshCount;
        }

        static bool HasBothSides(List<PartSliceRecord> parts)
        {
            bool upper = false;
            bool lower = false;
            foreach (PartSliceRecord part in parts)
            {
                upper |= part.Outcome == PartOutcome.Cut || MeshForSide(part, true) != null;
                lower |= part.Outcome == PartOutcome.Cut || MeshForSide(part, false) != null;
            }
            return upper && lower;
        }

        /// <summary>上側か下側のモデルを作る。元のモデルと同じ親・同じ位置に置く</summary>
        GameObject BuildSide(GameObject model, MeshFilter[] filters, List<PartSliceRecord> parts, bool upper)
        {
            var root = new GameObject(model.name + (upper ? "_U" : "_L"));
            root.layer = model.layer;
            root.transform.SetParent(model.transform.parent, false);
            root.transform.localPosition = model.transform.localPosition;
            root.transform.localRotation = model.transform.localRotation;
            root.transform.localScale = model.transform.localScale;
            var owner = root.AddComponent<SliceModel>();
            var oldOwner = model.GetComponent<SliceModel>();

            for (int i = 0; i < parts.Count; i++)
            {
                Mesh mesh = MeshForSide(parts[i], upper);
                if (mesh == null) continue;
                CreatePart(root.transform, model.transform, filters[i], mesh, parts[i].CapSubmesh);
                // 新しく作った Mesh と、元のモデルが持っていて切らずに引き継いだ Mesh は、このモデルの持ち物
                bool inherited = oldOwner != null && oldOwner.Owns(mesh);
                if (parts[i].Outcome == PartOutcome.Cut || inherited) owner.Own(mesh);
            }
            return root;
        }

        static Mesh MeshForSide(PartSliceRecord part, bool upper)
        {
            switch (part.Outcome)
            {
                case PartOutcome.Cut: return upper ? part.Upper : part.Lower;
                case PartOutcome.WholeUpper: return upper ? part.Input : null;
                case PartOutcome.Failed: return upper == part.FailedToUpper ? part.Input : null;
                default: return upper ? null : part.Input;
            }
        }

        /// <summary>部品の GameObject を作る。元の部品と同じ場所（元のモデルからの相対）に置く</summary>
        void CreatePart(Transform newRoot, Transform originalRoot, MeshFilter source, Mesh mesh, int capSubmesh)
        {
            var part = new GameObject(source.name);
            part.layer = source.gameObject.layer;
            part.transform.SetParent(newRoot, false);
            Matrix4x4 relative = originalRoot.worldToLocalMatrix * source.transform.localToWorldMatrix;
            part.transform.localPosition = relative.GetPosition();
            part.transform.localRotation = relative.rotation;
            part.transform.localScale = relative.lossyScale;

            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var sourceRenderer = source.GetComponent<MeshRenderer>();
            var renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = MaterialsFor(mesh, sourceRenderer.sharedMaterials, capSubmesh);
            renderer.shadowCastingMode = sourceRenderer.shadowCastingMode;
            renderer.receiveShadows = sourceRenderer.receiveShadows;
        }

        /// <summary>サブメッシュ i には元のマテリアル i、ふたのサブメッシュには切り口のマテリアル</summary>
        Material[] MaterialsFor(Mesh mesh, Material[] original, int capSubmesh)
        {
            var materials = new Material[mesh.subMeshCount];
            for (int i = 0; i < materials.Length; i++)
            {
                materials[i] = i == capSubmesh ? capMaterial : original[Mathf.Min(i, original.Length - 1)];
            }
            return materials;
        }

        /// <summary>2 つを法線の向きに Gap だけ離す</summary>
        void MoveApart(ModelSliceResult result, Vector3 normal)
        {
            result.UpperModel.transform.position += normal * (Gap * 0.5f);
            result.LowerModel.transform.position -= normal * (Gap * 0.5f);
        }

        /// <summary>元のモデルを消す。切らずに引き継いだ部品の Mesh は、もう新しいモデルの持ち物なので消さない</summary>
        static void DestroyOriginal(GameObject model, List<PartSliceRecord> parts)
        {
            var oldOwner = model.GetComponent<SliceModel>();
            if (oldOwner == null)
            {
                model.SetActive(false);
                SliceModel.DestroyNow(model);
                return;
            }
            foreach (PartSliceRecord part in parts)
            {
                if (part.Outcome != PartOutcome.Cut) oldOwner.Disown(part.Input);
            }
            oldOwner.DestroyWithMeshes();
        }

        static void DestroyNewMeshes(ModelSliceResult result)
        {
            foreach (Mesh mesh in result.NewMeshes())
            {
                SliceModel.DestroyNow(mesh);
            }
        }
    }
}
