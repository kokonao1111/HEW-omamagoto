using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>1 回の切断（モデル 1 つ）を測った値</summary>
    public sealed class SliceStepSample
    {
        public bool Failed;          // 平面がモデルを横切らず、切れなかった
        public double MeshMs, ObjectsMs, UploadMs;
        public long HeapDelta;       // GC.GetTotalMemory(false) の増え（GC が走らなければ、割り当てたバイト数に近い）
        public bool GcRan;           // 測っているあいだに GC が走った（HeapDelta は信用できない）
        public long NativeDelta;     // Profiler.GetTotalAllocatedMemoryLong の増え（Unity 全体）
        public long OutputMeshBytes; // 新しく作った Mesh の Profiler.GetRuntimeMemorySizeLong の合計
        public int PartsCut, PartsWhole;
        public int PartsFailed;       // 切る仕組みが失敗した部品の数（名前は FailedParts）
        public int PartsNull;         // 外接箱は平面にかかるのに null が返った部品の数（失敗もふくむ）
        public string FailedParts = "";
        public SliceDetail Detail;    // 自作の切断の時間の内訳（EzySlice なら null）
        public ModelCounts Input, Upper, Lower;
        public int UpperCapTriangles, LowerCapTriangles; // ふたのサブメッシュの三角形（前の切り口もふくむ）

        public double TotalMs
        {
            get { return MeshMs + ObjectsMs + UploadMs; }
        }

        /// <summary>切った結果から、数と時間とメモリをうつす</summary>
        public void Fill(ModelSliceResult result)
        {
            MeshMs = result.MeshMs;
            Detail = result.TotalDetail();
            ObjectsMs = result.ObjectsMs;
            UploadMs = result.UploadMs;
            Upper = ModelCounts.Of(result.UpperModel);
            Lower = ModelCounts.Of(result.LowerModel);
            foreach (PartSliceRecord part in result.Parts)
            {
                if (part.SlicerReturnedNull) PartsNull++;
                if (part.Outcome == PartOutcome.Failed)
                {
                    PartsFailed++;
                    FailedParts += (FailedParts.Length > 0 ? " / " : "") + part.Name + "（" + part.Error + "）";
                    continue;
                }
                if (part.Outcome != PartOutcome.Cut)
                {
                    PartsWhole++;
                    continue;
                }
                PartsCut++;
                UpperCapTriangles += MeshCounts.SubmeshTriangles(part.Upper, part.CapSubmesh);
                LowerCapTriangles += MeshCounts.SubmeshTriangles(part.Lower, part.CapSubmesh);
            }
            foreach (Mesh mesh in result.NewMeshes()) OutputMeshBytes += Profiler.GetRuntimeMemorySizeLong(mesh);
        }
    }

    /// <summary>モデル全体（全部の MeshFilter）の三角形と頂点の数</summary>
    public struct ModelCounts
    {
        public int Triangles;
        public int Vertices;

        public static ModelCounts Of(GameObject model)
        {
            var counts = new ModelCounts();
            foreach (MeshFilter filter in model.GetComponentsInChildren<MeshFilter>())
            {
                counts.Triangles += MeshCounts.Triangles(filter.sharedMesh);
                counts.Vertices += filter.sharedMesh.vertexCount;
            }
            return counts;
        }
    }

    /// <summary>くり返した回の値から、中央値・最小・最大を出す</summary>
    public static class SampleStats
    {
        public static string MedianMinMax(List<double> values, int digits)
        {
            var sorted = new List<double>(values);
            sorted.Sort();
            double median = sorted.Count % 2 == 1
                ? sorted[sorted.Count / 2]
                : (sorted[sorted.Count / 2 - 1] + sorted[sorted.Count / 2]) * 0.5;
            return SliceLog.Number(median, digits) + "," + SliceLog.Number(sorted[0], digits) + ","
                + SliceLog.Number(sorted[sorted.Count - 1], digits);
        }

        /// <summary>くり返した回の値を「;」でつなぐ（生データとして残す）</summary>
        public static string Joined(List<double> values, int digits)
        {
            var parts = new string[values.Count];
            for (int i = 0; i < values.Count; i++) parts[i] = SliceLog.Number(values[i], digits);
            return string.Join(";", parts);
        }
    }
}
