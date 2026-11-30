using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.SliceTest
{
    /// <summary>
    /// 切断の検証シーンのまとめ役（Play モード）。
    /// source（シーンに置いたモデル）を Play のはじめにかくして、切ってよい複製を作る。R でやり直すときも複製から。
    /// </summary>
    public sealed class SliceTestController : MonoBehaviour
    {
        [Tooltip("切る対象のモデル（GLB を置いたもの）。Play 中はかくして、複製を切る")]
        [SerializeField] GameObject source;
        [SerializeField] Color capColor = new Color(1.0f, 0.9f, 0.55f);
        [Tooltip("切ったあと 2 つを離す距離（m）")]
        [SerializeField] float gap = 0.01f;

        ModelSlicer ezySlicer;
        ModelSlicer ownSlicer;
        ModelSlicer slicer;
        bool threaded;

        /// <summary>今使っている切る仕組みの名前（EzySlice か Own）</summary>
        public string SlicerName
        {
            get { return slicer.SlicerName; }
        }

        /// <summary>切り方の名前（EzySlice・Own・Own（別スレッド））</summary>
        public string ModeName
        {
            get { return slicer.SlicerName + (threaded ? " (thread)" : ""); }
        }

        /// <summary>別スレッド版で切っている途中（そのあいだは次を切らない）</summary>
        public bool Busy { get; private set; }

        /// <summary>直近に切ったときの記録（HUD に出す）</summary>
        public readonly List<ModelSliceResult> LastResults = new List<ModelSliceResult>();

        public GameObject Source
        {
            get { return source; }
        }

        void Awake()
        {
            Material cap = SliceCapMaterial.Create(capColor);
            ezySlicer = new ModelSlicer(new EzyMeshSlicer(), cap) { Gap = gap };
            ownSlicer = new ModelSlicer(new OwnMeshSlicer(), cap) { Gap = gap };
            slicer = ezySlicer;
        }

        void Start()
        {
            ResetModels();
        }

        /// <summary>今ある切れるモデルを全部消して、source の複製を 1 つ作る</summary>
        public GameObject ResetModels()
        {
            foreach (SliceModel model in FindObjectsByType<SliceModel>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (model.gameObject != source) model.DestroyWithMeshes();
            }
            LastResults.Clear();
            source.SetActive(false);
            GameObject copy = Instantiate(source, source.transform.parent);
            copy.name = source.name;
            copy.SetActive(true);
            copy.AddComponent<SliceModel>();
            return copy;
        }

        /// <summary>切る仕組みを選ぶ（own：自作、false：EzySlice。useThread：自作を別スレッドで）</summary>
        public void UseOwnSlicer(bool own, bool useThread = false)
        {
            slicer = own ? ownSlicer : ezySlicer;
            threaded = own && useThread;
        }

        /// <summary>キー T：EzySlice → 自作 → 自作（別スレッド）→ EzySlice … と切りかえる</summary>
        public void NextMode()
        {
            if (slicer == ezySlicer) UseOwnSlicer(true, false);
            else if (!threaded) UseOwnSlicer(true, true);
            else UseOwnSlicer(false);
        }

        /// <summary>
        /// 切るコルーチン（計測からも使う入口）。別スレッド版なら計算が終わるまで待ち、ほかは同じフレームで切る。
        /// 終わったら done を呼ぶ（切れなければ null）
        /// </summary>
        public IEnumerator CutRoutine(GameObject model, SlicePlane worldPlane, System.Action<ModelSliceResult> done)
        {
            if (!threaded)
            {
                done(Cut(model, worldPlane));
                yield break;
            }
            Busy = true;
            ModelSliceResult result = null;
            yield return slicer.SliceThreaded(model, worldPlane, r => result = r);
            if (result != null) LastResults.Add(result);
            Busy = false;
            done(result);
        }

        /// <summary>計測のときだけ使う：切る対象を入れかえて、やり直す（Play 中にエディターのコードから呼ぶ）</summary>
        public GameObject UseSource(GameObject newSource)
        {
            if (source != null && source != newSource) source.SetActive(false);
            source = newSource;
            return ResetModels();
        }

        /// <summary>モデル 1 つを切る（計測からも呼ぶ入口）。切れなければ null</summary>
        public ModelSliceResult Cut(GameObject model, SlicePlane worldPlane)
        {
            ModelSliceResult result = slicer.Slice(model, worldPlane);
            if (result != null) LastResults.Add(result);
            return result;
        }

        /// <summary>画面の線で切る。線にかかったモデルを全部切る</summary>
        public void SliceAlongScreenLine(Camera camera, Vector2 start, Vector2 end)
        {
            SlicePlane plane;
            if (Busy || !ScreenCut.TryMakePlane(camera, start, end, out plane)) return;
            LastResults.Clear();
            var targets = new List<GameObject>();
            foreach (SliceModel model in FindObjectsByType<SliceModel>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
            {
                if (ScreenCut.LineCrossesModel(camera, start, end, model.gameObject)) targets.Add(model.gameObject);
            }
            StartCoroutine(CutAll(targets, plane));
        }

        IEnumerator CutAll(List<GameObject> targets, SlicePlane plane)
        {
            foreach (GameObject target in targets)
            {
                yield return CutRoutine(target, plane, result => { });
            }
        }

        /// <summary>今ある切れるモデルの数</summary>
        public int ModelCount()
        {
            return FindObjectsByType<SliceModel>(FindObjectsInactive.Exclude, FindObjectsSortMode.None).Length;
        }
    }
}
