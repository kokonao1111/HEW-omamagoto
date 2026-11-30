using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// Mesh 1 つを平面で 2 つに切る仕組みの入れ替え口。
    /// 今は EzySlice（EzyMeshSlicer）だけ。あとで自作の切断を同じ計測で比べられるようにするため。
    /// </summary>
    public interface IMeshSlicer
    {
        /// <summary>計測の記録に書く名前</summary>
        string Name { get; }

        /// <summary>
        /// mesh をローカル座標の平面で切る。平面が mesh を横切らないときは null を返す。
        /// capSubmesh：切り口のふたを入れるサブメッシュの番号。mesh.subMeshCount と同じなら、いちばん後ろに足す。
        /// </summary>
        MeshSliceOutput Slice(Mesh mesh, SlicePlane localPlane, int capSubmesh);
    }

    /// <summary>
    /// 切った結果。出力のサブメッシュ i は、入力のサブメッシュ i と同じマテリアルを使う。
    /// CapSubmesh 番のサブメッシュがふた（そのサブメッシュがないときは、ふたが作られなかった）。
    /// </summary>
    public sealed class MeshSliceOutput
    {
        public Mesh Upper;
        public Mesh Lower;
        public int CapSubmesh;
    }

    /// <summary>
    /// 時間の内訳などをくわしく返せる切る仕組み（自作の切断）。EzySlice にはない
    /// </summary>
    public interface ISliceDetails
    {
        /// <summary>直近の Slice の内訳</summary>
        SliceDetail LastDetail { get; }

        /// <summary>準備（位置で頂点をまとめた表）を忘れる。計測で毎回まっさらから始めるため</summary>
        void ForgetPreparedMeshes();
    }

    /// <summary>1 回の切断（Mesh 1 つ）の時間の内訳（ms）と、断面の輪の数</summary>
    public sealed class SliceDetail
    {
        public double ReadMs;   // Mesh から配列を取り出す
        public double PrepMs;   // 準備：位置が同じ頂点をまとめる（その Mesh で初めて切るときだけ）
        public double SplitMs;  // 頂点の分類と三角形の切り分け
        public double LoopMs;   // 切り口の線分をつないで輪にする
        public double TessMs;   // 輪の中を三角形に分ける（ふた）
        public double BuildMs;  // Mesh を作る
        public int Loops;       // 閉じた輪の数
        public int OpenChains;  // 閉じていない線の数（ふたを作らない）

        public void Add(SliceDetail other)
        {
            ReadMs += other.ReadMs;
            PrepMs += other.PrepMs;
            SplitMs += other.SplitMs;
            LoopMs += other.LoopMs;
            TessMs += other.TessMs;
            BuildMs += other.BuildMs;
            Loops += other.Loops;
            OpenChains += other.OpenChains;
        }
    }
}
