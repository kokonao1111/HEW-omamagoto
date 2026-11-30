using System.Diagnostics;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 自作の切断（IMeshSlicer の第 2 実装）。EzySlice とくらべるため。
    /// 頂点を共有したまま切り分け、頂点の情報をぜんぶ引き継ぎ、輪をつないでふたを作る。
    /// 3 つの段階に分けてある：Read（メインスレッド）→ Compute（別スレッドでもよい）→ Build（メインスレッド）
    /// </summary>
    public sealed class OwnMeshSlicer : IMeshSlicer, ISliceDetails
    {
        readonly WeldCache weldCache = new WeldCache();
        SliceDetail lastDetail = new SliceDetail();

        public string Name
        {
            get { return "Own"; }
        }

        public SliceDetail LastDetail
        {
            get { return lastDetail; }
        }

        public void ForgetPreparedMeshes()
        {
            weldCache.Clear();
        }

        public MeshSliceOutput Slice(Mesh mesh, SlicePlane localPlane, int capSubmesh)
        {
            var watch = Stopwatch.StartNew();
            MeshSnapshot snapshot = Read(mesh);
            double readMs = watch.Elapsed.TotalMilliseconds;

            var computation = new SliceComputation();
            bool crossed = computation.Run(snapshot, localPlane, capSubmesh);
            computation.Detail.ReadMs = readMs;
            lastDetail = computation.Detail;
            if (!crossed) return null;
            return Build(mesh, snapshot, computation, capSubmesh);
        }

        /// <summary>メインスレッド：Mesh から配列を取り出す（準備ずみなら、まとめた番号もいっしょに）</summary>
        public MeshSnapshot Read(Mesh mesh)
        {
            return MeshSnapshot.Read(mesh, weldCache.Find(mesh));
        }

        /// <summary>メインスレッド：計算の結果から Mesh を作り、準備（まとめた番号）を覚える</summary>
        public MeshSliceOutput Build(Mesh source, MeshSnapshot snapshot, SliceComputation computation, int capSubmesh)
        {
            var watch = Stopwatch.StartNew();
            if (snapshot.WeldIds != null) weldCache.Store(source, snapshot.WeldIds);
            Mesh upper = MeshAssembler.Build(computation.Upper, source.name + " (upper)");
            Mesh lower = MeshAssembler.Build(computation.Lower, source.name + " (lower)");
            weldCache.Store(upper, computation.Upper.WeldIds.ToArray());
            weldCache.Store(lower, computation.Lower.WeldIds.ToArray());
            computation.Detail.BuildMs = watch.Elapsed.TotalMilliseconds;
            lastDetail = computation.Detail;
            return new MeshSliceOutput { Upper = upper, Lower = lower, CapSubmesh = capSubmesh };
        }
    }
}
