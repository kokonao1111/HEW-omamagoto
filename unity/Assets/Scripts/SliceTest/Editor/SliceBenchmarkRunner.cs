using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Profiling;
using Object = UnityEngine.Object;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 決まった手順で source（切る前のモデル）を切って測る（エディター・Play しない）。
    /// 毎回まっさらな複製から始めて、同じ条件を plan.Runs 回くり返す。
    /// 結果：Logs/SliceTest/&lt;Label&gt;_timing.csv（条件・何回目ごとに 1 行）、&lt;Label&gt;_check.csv（部品ごと）、&lt;Label&gt;_*.png
    /// </summary>
    public sealed class SliceBenchmarkRunner
    {
        readonly BenchmarkPlan plan;
        readonly ModelSlicer slicer;
        readonly System.Diagnostics.Stopwatch clock = new System.Diagnostics.Stopwatch();

        /// <summary>上限の時間をこえて、途中でやめたか</summary>
        public bool TimedOut { get; private set; }

        bool OverTime
        {
            get
            {
                if (clock.Elapsed.TotalSeconds > plan.TimeLimitSeconds) TimedOut = true;
                return TimedOut;
            }
        }

        public SliceBenchmarkRunner(BenchmarkPlan plan, ModelSlicer slicer)
        {
            this.plan = plan;
            this.slicer = slicer;
        }

        /// <summary>source を切って測り、CSV を書く。source は計測のあいだかくす</summary>
        public void Run(GameObject source)
        {
            bool wasActive = source.activeSelf;
            var timingRows = new List<string>();
            var checkRows = new List<string>();
            clock.Restart();
            try
            {
                source.SetActive(false);
                if (plan.Warmup)
                {
                    foreach (SliceCase sliceCase in plan.Cases)
                    {
                        if (!OverTime) RunOnce(sliceCase, source, null);
                    }
                }
                foreach (SliceCase sliceCase in plan.Cases)
                {
                    if (OverTime)
                    {
                        timingRows.Add(SliceLog.Row(SliceScenario.Label(sliceCase), 0, "打ち切り（" + plan.TimeLimitSeconds + " 秒をこえた）"));
                        continue;
                    }
                    MeasureCase(sliceCase, source, timingRows, checkRows);
                }
            }
            finally
            {
                DestroyPieces();
                source.SetActive(wasActive);
            }
            SliceLog.WriteCsv(plan.Label + "_timing.csv", TimingHeader, timingRows);
            if (plan.Checks) SliceLog.WriteCsv(plan.Label + "_check.csv", SliceCheckCsv.Header, checkRows);
        }

        /// <summary>1 つの条件を Runs 回くり返して、何回目の切断ごとに 1 行にまとめる</summary>
        void MeasureCase(SliceCase sliceCase, GameObject source, List<string> timingRows, List<string> checkRows)
        {
            var runs = new List<List<SliceStepSample>>();
            for (int run = 0; run < plan.Runs; run++)
            {
                if (run > 0 && OverTime) break; // 1 回目は必ず測る。2 回目からは上限をこえたらやめる（回数は CSV の runs に出る）
                runs.Add(RunOnce(sliceCase, source, run == 0 && plan.Checks ? checkRows : null));
            }
            for (int step = 0; step < SliceScenario.StepCount(sliceCase); step++)
            {
                var samples = new List<SliceStepSample>();
                foreach (List<SliceStepSample> run in runs)
                {
                    if (step < run.Count) samples.Add(run[step]);
                }
                timingRows.Add(TimingRow(sliceCase, step, samples));
            }
        }

        /// <summary>まっさらな複製を作って、その条件の手順を 1 回とおす。checkRows があれば、切り口も調べて絵も撮る</summary>
        List<SliceStepSample> RunOnce(SliceCase sliceCase, GameObject source, List<string> checkRows)
        {
            var samples = new List<SliceStepSample>();
            slicer.ForgetPreparedMeshes(); // 毎回、準備なしの状態から（1 回目の切断に準備の時間が入る）
            GameObject target = CloneOf(source);
            try
            {
                int steps = SliceScenario.StepCount(sliceCase);
                for (int step = 0; step < steps; step++)
                {
                    SlicePlane plane = SliceScenario.PlaneFor(sliceCase, step, SliceScenario.WorldBounds(target));
                    Dictionary<string, Vector3> origins = checkRows != null ? CheckInputs(sliceCase, step, target, checkRows) : null;
                    ModelSliceResult result;
                    SliceStepSample sample = MeasureSlice(target, plane, out result);
                    samples.Add(sample);
                    if (sample.Failed) break;
                    if (checkRows != null) AfterCheckedCut(sliceCase, step, steps, result, plane, origins, checkRows);
                    target = SliceScenario.NextTarget(step, result);
                }
            }
            finally
            {
                DestroyPieces();
            }
            return samples;
        }

        void AfterCheckedCut(SliceCase sliceCase, int step, int steps, ModelSliceResult result, SlicePlane plane,
            Dictionary<string, Vector3> origins, List<string> checkRows)
        {
            CheckOutputs(sliceCase, step, result, origins, checkRows);
            int shots = plan.Shots(sliceCase);
            if (step == steps - 1 && shots > 0)
            {
                SliceSnapshot.CaptureCut(plan.Label + "_" + SliceScenario.Label(sliceCase), result, plane, shots >= 2);
            }
            if (plan.AfterCheckedCut != null) plan.AfterCheckedCut(sliceCase, step, result);
        }

        /// <summary>1 回切って測る。測る前に GC をすませておき、測っているあいだに GC が走ったかも記録する</summary>
        SliceStepSample MeasureSlice(GameObject target, SlicePlane plane, out ModelSliceResult result)
        {
            var sample = new SliceStepSample { Input = ModelCounts.Of(target) };
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            int collections = GC.CollectionCount(0);
            long heap = GC.GetTotalMemory(false);
            long native = Profiler.GetTotalAllocatedMemoryLong();

            result = slicer.Slice(target, plane);

            sample.HeapDelta = GC.GetTotalMemory(false) - heap;
            sample.NativeDelta = Profiler.GetTotalAllocatedMemoryLong() - native;
            sample.GcRan = GC.CollectionCount(0) != collections;
            if (result == null)
            {
                sample.Failed = true;
                return sample;
            }
            sample.Fill(result);
            return sample;
        }

        /// <summary>切る前の部品を調べる。体積の原点（部品の外接箱の中心）を、出力を調べるときのために返す</summary>
        static Dictionary<string, Vector3> CheckInputs(SliceCase sliceCase, int step, GameObject target, List<string> rows)
        {
            var origins = new Dictionary<string, Vector3>();
            foreach (MeshFilter filter in target.GetComponentsInChildren<MeshFilter>())
            {
                Mesh mesh = filter.sharedMesh;
                origins[filter.name] = mesh.bounds.center;
                MeshCheckResult input = MeshCheck.Check(mesh, mesh.bounds.center, null, -1);
                rows.Add(SliceCheckCsv.Row(SliceScenario.Label(sliceCase), step + 1, filter.name, "input", input, mesh.subMeshCount));
            }
            return origins;
        }

        static void CheckOutputs(SliceCase sliceCase, int step, ModelSliceResult result, Dictionary<string, Vector3> origins, List<string> rows)
        {
            string label = SliceScenario.Label(sliceCase);
            foreach (PartSliceRecord part in result.Parts)
            {
                if (part.Outcome != PartOutcome.Cut)
                {
                    rows.Add(SliceLog.Row(label, step + 1, "\"" + part.Name + "\"", part.Outcome, "\"" + part.Error + "\""));
                    continue;
                }
                Vector3 origin = origins[part.Name];
                MeshCheckResult upper = MeshCheck.Check(part.Upper, origin, part.LocalPlane, part.CapSubmesh);
                MeshCheckResult lower = MeshCheck.Check(part.Lower, origin, part.LocalPlane, part.CapSubmesh);
                rows.Add(SliceCheckCsv.Row(label, step + 1, part.Name, "upper", upper, part.Upper.subMeshCount));
                rows.Add(SliceCheckCsv.Row(label, step + 1, part.Name, "lower", lower, part.Lower.subMeshCount));
            }
        }

        const string TimingHeader =
            "case,step,slicer,runs,failed_runs,parts_cut,parts_whole,parts_failed,parts_null,in_tris,in_verts,up_tris,up_verts,lo_tris,lo_verts,"
            + "cap_tris_up,cap_tris_lo,"
            + "mesh_ms_med,mesh_ms_min,mesh_ms_max,objects_ms_med,objects_ms_min,objects_ms_max,"
            + "upload_ms_med,upload_ms_min,upload_ms_max,total_ms_med,total_ms_min,total_ms_max,total_ms_runs,"
            + "gc_heap_delta_mb_med,gc_heap_delta_mb_min,gc_heap_delta_mb_max,gc_ran_runs,"
            + "native_delta_mb_med,native_delta_mb_min,native_delta_mb_max,output_mesh_mb,failed_parts,"
            + "read_ms_med,prep_ms_med,split_ms_med,loop_ms_med,tess_ms_med,build_ms_med,loops,open_chains";

        string TimingRow(SliceCase sliceCase, int step, List<SliceStepSample> samples)
        {
            var ok = samples.FindAll(s => !s.Failed);
            string head = SliceLog.Row(SliceScenario.Label(sliceCase), step + 1, slicer.SlicerName, samples.Count, samples.Count - ok.Count);
            if (ok.Count == 0) return head;
            SliceStepSample first = ok[0];
            const double mb = 1024.0 * 1024.0;
            return head + "," + SliceLog.Row(first.PartsCut, first.PartsWhole, first.PartsFailed, first.PartsNull,
                    first.Input.Triangles, first.Input.Vertices,
                    first.Upper.Triangles, first.Upper.Vertices, first.Lower.Triangles, first.Lower.Vertices,
                    first.UpperCapTriangles, first.LowerCapTriangles)
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.MeshMs), 2)
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.ObjectsMs), 2)
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.UploadMs), 2)
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.TotalMs), 2)
                + "," + SampleStats.Joined(ok.ConvertAll(s => s.TotalMs), 2)
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.HeapDelta / mb), 2)
                + "," + ok.FindAll(s => s.GcRan).Count
                + "," + SampleStats.MedianMinMax(ok.ConvertAll(s => s.NativeDelta / mb), 2)
                + "," + SliceLog.Number(first.OutputMeshBytes / mb, 2)
                + ",\"" + first.FailedParts + "\""
                + DetailColumns(ok);
        }

        /// <summary>自作の切断の時間の内訳（中央値）と輪の数。EzySlice のときは空</summary>
        static string DetailColumns(List<SliceStepSample> ok)
        {
            if (ok[0].Detail == null) return ",,,,,,,,";
            SliceDetail first = ok[0].Detail;
            return "," + Median(ok, d => d.ReadMs) + "," + Median(ok, d => d.PrepMs) + "," + Median(ok, d => d.SplitMs)
                + "," + Median(ok, d => d.LoopMs) + "," + Median(ok, d => d.TessMs) + "," + Median(ok, d => d.BuildMs)
                + "," + first.Loops + "," + first.OpenChains;
        }

        static string Median(List<SliceStepSample> samples, System.Func<SliceDetail, double> pick)
        {
            var values = samples.ConvertAll(s => pick(s.Detail));
            values.Sort();
            return SliceLog.Number(values[values.Count / 2], 2);
        }

        /// <summary>source の複製（切ってよいもの）。SliceModel を付ける</summary>
        static GameObject CloneOf(GameObject source)
        {
            GameObject copy = Object.Instantiate(source, source.transform.parent);
            copy.name = source.name;
            copy.SetActive(true);
            copy.AddComponent<SliceModel>();
            return copy;
        }

        /// <summary>切ってできたものを、Mesh ごと全部消す</summary>
        public static void DestroyPieces()
        {
            foreach (SliceModel model in Object.FindObjectsByType<SliceModel>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                model.DestroyWithMeshes();
            }
        }
    }
}
