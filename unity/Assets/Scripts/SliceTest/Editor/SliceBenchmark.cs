using UnityEditor;
using UnityEngine;

namespace Omamagoto.SliceTest.Editor
{
    /// <summary>
    /// 決まった手順の計測のメニュー。中身は SliceBenchmarkRunner。
    /// 第 1 段階：にんじん（シーンの source）。第 2 段階：丸ごと版 8 本（GLB をその場で置いて、終わったら消す）
    /// </summary>
    public static class SliceBenchmark
    {
        const string FoodFolder = "Assets/Art/Models/Food/";

        /// <summary>第 2 段階で主に見る 3 本（正面と斜めの絵を (a)(b)(c) で撮る）。ほかは (b) の正面だけ</summary>
        static readonly string[] MainModels = { "green_pepper/whole_green_pepper", "onion/whole_onion", "broccoli/whole_broccoli" };

        public static readonly string[] WholeModels =
        {
            "green_pepper/whole_green_pepper", "onion/whole_onion", "broccoli/whole_broccoli", "carrot/whole_carrot_aligned",
            "chili/whole_chili", "eggplant/whole_eggplant", "napa_cabbage/whole_napa_cabbage", "corn/whole_corn",
        };

        [MenuItem("Omamagoto/切断の検証/にんじんを計測する")]
        public static void RunCarrot()
        {
            var controller = Object.FindFirstObjectByType<SliceTestController>(FindObjectsInactive.Include);
            if (controller == null || controller.Source == null)
            {
                Debug.LogError("[SliceTest] SliceTest シーンを開いてから実行する（SliceTestController の source が要る）");
                return;
            }
            GameObject source = controller.Source;
            CaptureBaseline("carrot_baseline.png", source);
            CarrotCrown.Capture("carrot_crown_before.png", source);
            var plan = new BenchmarkPlan
            {
                Label = "carrot",
                AfterCheckedCut = (sliceCase, step, result) =>
                {
                    if (sliceCase == SliceCase.Vertical) CarrotCrown.Capture("carrot_crown_b_after.png", result.UpperModel);
                },
            };
            Run(plan, source);
        }

        [MenuItem("Omamagoto/切断の検証/丸ごと版をぜんぶ計測する（第 2 段階・EzySlice）")]
        public static void RunAllWholeModels()
        {
            foreach (string model in WholeModels) RunWholeModel(model, 5, true);
        }

        [MenuItem("Omamagoto/切断の検証/丸ごと版をぜんぶ計測する（第 3 段階・自作）")]
        public static void RunAllWholeModelsOwn()
        {
            foreach (string model in WholeModels) RunWholeModel(model, 5, true, true);
        }

        /// <summary>
        /// 丸ごと版 1 本を、シーンに一時的に置いて計測する（終わったら消す。シーンには残さない）。
        /// modelPath：Food フォルダーからの場所（拡張子なし）。runs：くり返す回数。
        /// own：自作の切断で切る（ファイル名の頭に own_ が付く）。false なら EzySlice
        /// </summary>
        public static void RunWholeModel(string modelPath, int runs, bool warmup, bool own = false)
        {
            GameObject source = PlaceTemporarily(modelPath);
            bool isMain = System.Array.IndexOf(MainModels, modelPath) >= 0;
            bool isCarrot = modelPath.Contains("carrot");
            string label = (own ? "own_" : "") + source.name;
            try
            {
                if (isMain && !own) CaptureBaselineAlone(source.name + "_baseline.png", source);
                var plan = new BenchmarkPlan
                {
                    Label = label,
                    Runs = runs,
                    Warmup = warmup,
                    Shots = sliceCase => ShotsFor(sliceCase, isMain),
                };
                // にんじんは、葉の付け根（頂点色）を (b) のあとに近くから撮る
                if (isCarrot)
                {
                    plan.AfterCheckedCut = (sliceCase, step, result) =>
                    {
                        if (sliceCase == SliceCase.Vertical) CarrotCrown.Capture(label + "_crown_b_after.png", result.UpperModel);
                    };
                }
                Run(plan, source, own);
            }
            finally
            {
                Object.DestroyImmediate(source);
            }
        }

        static int ShotsFor(SliceCase sliceCase, bool isMain)
        {
            if (sliceCase == SliceCase.Repeat3) return 0;
            if (isMain) return 2;
            return sliceCase == SliceCase.Vertical ? 1 : 0;
        }

        /// <summary>GLB をそのまま置く（GLB は変えない）。にんじんの source と同じように、床から 0.2 m 上げる</summary>
        public static GameObject PlaceTemporarily(string modelPath)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(FoodFolder + modelPath + ".glb");
            GameObject source = Object.Instantiate(asset);
            source.name = asset.name;
            source.transform.position += Vector3.up * 0.2f;
            return source;
        }

        /// <summary>own：自作の切断を使う</summary>
        static void Run(BenchmarkPlan plan, GameObject source, bool own = false)
        {
            // にんじんの source はシーンの真ん中にあるので、ほかのモデルを測るあいだはかくす
            var controller = Object.FindFirstObjectByType<SliceTestController>(FindObjectsInactive.Include);
            GameObject sceneSource = controller != null ? controller.Source : null;
            bool sceneSourceActive = sceneSource != null && sceneSource.activeSelf;
            if (sceneSource != null && sceneSource != source) sceneSource.SetActive(false);
            Material cap = SliceCapMaterial.Create(SliceCapMaterial.DefaultColor);
            try
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                IMeshSlicer meshSlicer = own ? (IMeshSlicer)new OwnMeshSlicer() : new EzyMeshSlicer();
                var runner = new SliceBenchmarkRunner(plan, new ModelSlicer(meshSlicer, cap) { Gap = 0.01f });
                runner.Run(source);
                // モデルごとに、かかった時間と打ち切りの有無を書き足す
                SliceLog.AppendCsv("benchmark_runs.csv", "model,runs,warmup,seconds,timed_out",
                    new[] { SliceLog.Row(plan.Label, plan.Runs, plan.Warmup, SliceLog.Number(watch.Elapsed.TotalSeconds, 1), runner.TimedOut) });
                Debug.Log("[SliceTest] 計測が終わった：" + plan.Label + "（" + watch.Elapsed.TotalSeconds.ToString("F1") + " 秒"
                    + (runner.TimedOut ? "・打ち切り" : "") + "）");
            }
            finally
            {
                Object.DestroyImmediate(cap);
                if (sceneSource != null) sceneSource.SetActive(sceneSourceActive);
            }
        }

        /// <summary>シーンのにんじん（source）をかくしてから、切る前の姿を撮る（重なって写らないように）</summary>
        static void CaptureBaselineAlone(string fileName, GameObject source)
        {
            var controller = Object.FindFirstObjectByType<SliceTestController>(FindObjectsInactive.Include);
            GameObject sceneSource = controller != null ? controller.Source : null;
            bool active = sceneSource != null && sceneSource.activeSelf;
            if (sceneSource != null) sceneSource.SetActive(false);
            CaptureBaseline(fileName, source);
            if (sceneSource != null) sceneSource.SetActive(active);
        }

        /// <summary>切る前の姿を 1 枚（斜め上から）</summary>
        static void CaptureBaseline(string fileName, GameObject source)
        {
            bool active = source.activeSelf;
            source.SetActive(true);
            Bounds bounds = SliceScenario.WorldBounds(source);
            SliceSnapshot.Capture(fileName, bounds.center, new Vector3(1f, 0.6f, -1f), bounds.extents.magnitude);
            source.SetActive(active);
        }
    }

    /// <summary>にんじんの葉の付け根（頂点色だけで色が付いている部品）を近くから撮る</summary>
    static class CarrotCrown
    {
        /// <summary>glTFast が付けた部品の名前</summary>
        const string PartName = "Whole carrot | trimmed crown_1";

        public static void Capture(string fileName, GameObject nearModel)
        {
            bool active = nearModel.activeSelf;
            nearModel.SetActive(true);
            foreach (MeshRenderer renderer in nearModel.GetComponentsInChildren<MeshRenderer>())
            {
                if (renderer.name != PartName) continue;
                SliceSnapshot.Capture(fileName, renderer.bounds.center, new Vector3(-1f, 1.2f, -1f), 0.02f);
                nearModel.SetActive(active);
                return;
            }
            nearModel.SetActive(active);
            Debug.LogWarning("[SliceTest] 葉の付け根の部品が見つからない：" + PartName);
        }
    }
}
