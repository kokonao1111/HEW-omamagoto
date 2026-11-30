using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 別スレッド版（自作の切断だけ）。メインスレッドでは「配列の取り出し」と「Mesh・GameObject を作る」だけをして、
    /// 切り分け・輪・三角形分けは Task.Run で外に出す。計算が終わるまでフレームは止めない（コルーチンで待つ）
    /// </summary>
    public sealed partial class ModelSlicer
    {
        /// <summary>1 つの部品の、別スレッドでの計算</summary>
        sealed class ThreadJob
        {
            public PartSliceRecord Record;
            public MeshSnapshot Snapshot;
            public SliceComputation Computation;
            public bool Crossed;
            public Exception Error;
        }

        /// <summary>
        /// 別スレッドで切るコルーチン。終わったら done を呼ぶ（切れなければ null）。
        /// 切る仕組みが自作でなければ、ふつうに切る
        /// </summary>
        public IEnumerator SliceThreaded(GameObject model, SlicePlane worldPlane, Action<ModelSliceResult> done)
        {
            var own = slicer as OwnMeshSlicer;
            if (own == null)
            {
                done(Slice(model, worldPlane));
                yield break;
            }
            var result = new ModelSliceResult { Threaded = true };
            MeshFilter[] filters = model.GetComponentsInChildren<MeshFilter>();
            var watch = Stopwatch.StartNew();
            List<ThreadJob> jobs = ReadParts(own, filters, worldPlane, result);
            result.MeshMs = watch.Elapsed.TotalMilliseconds;

            var threadWatch = Stopwatch.StartNew();
            Task task = Task.Run(() => Compute(jobs));
            while (!task.IsCompleted) yield return null;
            result.ThreadMs = threadWatch.Elapsed.TotalMilliseconds;

            watch.Restart();
            BuildParts(own, jobs);
            result.MeshMs += watch.Elapsed.TotalMilliseconds;
            done(Finish(model, filters, result, worldPlane));
        }

        /// <summary>メインスレッド：部品を振り分け、切る部品の配列を取り出す</summary>
        List<ThreadJob> ReadParts(OwnMeshSlicer own, MeshFilter[] filters, SlicePlane worldPlane, ModelSliceResult result)
        {
            var jobs = new List<ThreadJob>();
            foreach (MeshFilter filter in filters)
            {
                PartSliceRecord record = NewRecord(filter, worldPlane);
                result.Parts.Add(record);
                if (record.Outcome != PartOutcome.Cut) continue;
                jobs.Add(new ThreadJob { Record = record, Snapshot = own.Read(record.Input), Computation = new SliceComputation() });
            }
            return jobs;
        }

        /// <summary>別スレッド：計算だけ（Unity の Object には触らない）</summary>
        static void Compute(List<ThreadJob> jobs)
        {
            foreach (ThreadJob job in jobs)
            {
                try
                {
                    job.Crossed = job.Computation.Run(job.Snapshot, job.Record.LocalPlane, job.Record.CapSubmesh);
                }
                catch (Exception exception)
                {
                    job.Error = exception;
                }
            }
        }

        /// <summary>メインスレッド：計算の結果から Mesh を作り、記録にうつす</summary>
        void BuildParts(OwnMeshSlicer own, List<ThreadJob> jobs)
        {
            foreach (ThreadJob job in jobs)
            {
                job.Record.Detail = job.Computation.Detail;
                if (job.Error != null)
                {
                    MarkFailed(job.Record, job.Error.GetType().Name + ": " + job.Error.Message);
                    continue;
                }
                MeshSliceOutput output = job.Crossed ? own.Build(job.Record.Input, job.Snapshot, job.Computation, job.Record.CapSubmesh) : null;
                ApplyOutput(job.Record, output);
            }
        }
    }
}
