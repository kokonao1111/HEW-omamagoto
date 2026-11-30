using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>部品（MeshFilter 1 つ）が、切ったあとどうなったか</summary>
    public enum PartOutcome
    {
        Cut,        // 平面で 2 つに切れた
        WholeUpper, // 切らずに、まるごと上側へ
        WholeLower, // 切らずに、まるごと下側へ
        Failed,     // 切る仕組みが例外を出した・平面の両側に頂点があるのに null を返した（外接箱の中心の側へまるごと置く）
    }

    /// <summary>部品 1 つぶんの記録</summary>
    public sealed class PartSliceRecord
    {
        public string Name;
        public PartOutcome Outcome;
        public Mesh Input;
        public Mesh Upper;          // Cut のときだけ（新しく作った Mesh）
        public Mesh Lower;          // Cut のときだけ
        public int CapSubmesh;      // ふたのサブメッシュの番号
        public SlicePlane LocalPlane;
        public double SliceMs;      // IMeshSlicer.Slice にかかった時間
        public int InputTriangles;  // 数は切ったときに数えておく（元の Mesh はあとで消えることがあるので）
        public int UpperTriangles;  // 上側に行った三角形（まるごと行った部品もふくむ）
        public int LowerTriangles;
        public bool SlicerReturnedNull; // 外接箱は平面にかかるのに、切る仕組みが null を返した
        public string Error;            // Failed のときの理由
        public bool FailedToUpper;      // Failed のとき、どちらに置いたか
        public SliceDetail Detail;      // 時間の内訳（自作の切断のときだけ）
    }

    /// <summary>モデル 1 つを 1 回切った記録</summary>
    public sealed class ModelSliceResult
    {
        public GameObject UpperModel;
        public GameObject LowerModel;
        public readonly List<PartSliceRecord> Parts = new List<PartSliceRecord>();

        public double MeshMs;     // メッシュの計算（全部品の IMeshSlicer.Slice の合計。Mesh オブジェクトを作るところまで）
        public double ObjectsMs;  // GameObject・MeshRenderer を作ってマテリアルを付ける
        public double UploadMs;   // Mesh.UploadMeshData（GPU へ送る命令）を呼んだ時間
        public bool Threaded;     // 別スレッド版で切った（MeshMs はメインスレッドの分だけ）
        public double ThreadMs;   // 別スレッド版：計算を始めてから終わるまでの時間（そのあいだフレームは進む）

        public double TotalMs
        {
            get { return MeshMs + ObjectsMs + UploadMs; }
        }

        /// <summary>全部品の時間の内訳の合計（自作の切断のときだけ。EzySlice なら null）</summary>
        public SliceDetail TotalDetail()
        {
            SliceDetail total = null;
            foreach (PartSliceRecord part in Parts)
            {
                if (part.Detail == null) continue;
                if (total == null) total = new SliceDetail();
                total.Add(part.Detail);
            }
            return total;
        }

        /// <summary>新しく作った Mesh（切れた部品の上側・下側）</summary>
        public IEnumerable<Mesh> NewMeshes()
        {
            foreach (PartSliceRecord part in Parts)
            {
                if (part.Outcome != PartOutcome.Cut) continue;
                yield return part.Upper;
                yield return part.Lower;
            }
        }
    }
}
