using Omamagoto.Events;
using Omamagoto.Kitchen;
using Omamagoto.Kitchen.Shapes;
using Omamagoto.Testing;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using static Omamagoto.Editor.KitchenBuildTools;

namespace Omamagoto.Editor
{
    /// <summary>
    /// メニュー「Omamagoto → キッチンを作り直す」で、今のシーンにキッチンを並べる。
    /// 寸法は KitchenLayout（＝ tools/kitchen_plan.py の P）のとおり。現実のキッチンと同じ配置になる。
    ///
    /// 作り直すと「Kitchen」の中は全部消えて作り直されるので、手で直したい所は、ここから呼んでいるコードを直す：
    ///   KitchenRoomBuilder（天板・引き出し・壁）、KitchenStoveBuilder（ガスコンロ）、KitchenMicrowaveBuilder（電子レンジ）、
    ///   KitchenToolBuilder（まな板・皿・フライパン・塩こしょう）、KitchenLightingSetup（カメラ・光・空・描画）、
    ///   KitchenMaterials（色・つや）
    ///
    /// 再生中に動くもの（電子レンジの扉・炎・フライパン・塩こしょう・包丁・にんじん）には、ここで動かすスクリプトを付ける
    /// </summary>
    public static class KitchenSceneBuilder
    {
        const string RootName = "Kitchen";

        /// <summary>
        /// にんじんをかくす（2026-11-24 ユーザーの希望。カメラで見たピーマン・ブロッコリーをコンロで試している間）。
        /// まな板は 11-30 にまた出した（真ん中の、塩・こしょうの手前）。false にして作り直すと、にんじんも出る。
        /// 2026-12-01：まな板のにんじんは、本番のモデル（BoardVegetableView）を使うとユーザーが決めた。この仮のにんじん（CarrotView）は
        /// かくしたままにする（出すと、にんじんの position に両方が反応して 2 本出る）
        /// </summary>
        const bool HideCarrot = true;

        /// <summary>名前で探して、かくす（消さないので、Hierarchy で ✓ を入れれば、すぐに出せる）</summary>
        static void HideObjects(Transform root, params string[] names)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                if (System.Array.IndexOf(names, child.name) >= 0) child.gameObject.SetActive(false);
            }
        }

        [MenuItem("Omamagoto/キッチンを作り直す")]
        public static void Build()
        {
            var router = Object.FindFirstObjectByType<EventRouter>();
            if (router == null)
            {
                EditorUtility.DisplayDialog("キッチンを作り直す", "シーンに EventRouter（ServerEvents）がありません。先に置いてください。", "OK");
                return;
            }

            var old = GameObject.Find(RootName);
            if (old != null) Object.DestroyImmediate(old);

            var root = new GameObject(RootName).transform;
            KitchenRoomBuilder.Build(Group(root, "Room"));
            var appliances = Group(root, "Appliances");
            var stove = KitchenStoveBuilder.Build(appliances);
            var microwaveDoor = KitchenMicrowaveBuilder.Build(appliances);
            var tools = KitchenToolBuilder.Build(Group(root, "Tools"));

            AddMicrowaveDoor(microwaveDoor, router);
            var burner = AddBurner(stove, router);
            var pan = AddPan(tools.Pan, burner, router);
            AddShaker(tools.SaltShaker, "salt", KitchenMaterials.SaltGrain, sideOffset: -0.02f, router);
            AddShaker(tools.PepperShaker, "pepper", KitchenMaterials.PepperGrain, sideOffset: 0.02f, router);

            var items = Group(root, "Items");
            BuildKnife(items, router);
            BuildCarrot(items, router, pan);
            BuildStoveItems(items, router);
            BuildBoardVegetable(items, router, pan);
            if (HideCarrot) HideObjects(root, "Carrot");

            KitchenLightingSetup.Apply();
            AllowMoving(root, "Plate", "Microwave");

            AssetDatabase.SaveAssets();
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Selection.activeGameObject = root.gameObject;
            Debug.Log("[キッチン] 作り直しました。シーンを保存してください");
        }

        /// <summary>
        /// 再生中にマウスで動かす物（皿・電子レンジ）から、「描画をまとめる（BatchingStatic）」の印を外す（2026-12-07。中間発表用）。
        /// この印があると、Unity が描画をまとめてしまい、動かしても見た目が元の場所に残る。ほかの static の印（光の計算など）は残す
        /// </summary>
        static void AllowMoving(Transform root, params string[] names)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (System.Array.IndexOf(names, t.name) < 0) continue;
                foreach (var part in t.GetComponentsInChildren<Transform>(true))
                {
                    var flags = GameObjectUtility.GetStaticEditorFlags(part.gameObject);
                    GameObjectUtility.SetStaticEditorFlags(part.gameObject, flags & ~StaticEditorFlags.BatchingStatic);
                }
            }
        }

        /// <summary>電子レンジの扉（door で開く・閉まる）</summary>
        static void AddMicrowaveDoor(Transform door, EventRouter router)
        {
            var view = door.gameObject.AddComponent<MicrowaveDoorView>();
            SetFields(view, ("router", router));
        }

        /// <summary>バーナーの炎（再生したときに GasBurnerView が炎を作る）と、つまみ・火の強さの表示・火の音</summary>
        static GasBurnerView AddBurner(KitchenStoveBuilder.Result stove, EventRouter router)
        {
            var view = stove.Burner.gameObject.AddComponent<GasBurnerView>();
            SetFields(view,
                ("router", router),
                ("flameMaterial", KitchenMaterials.GasFlame),
                ("coreMaterial", KitchenMaterials.GasFlameCore),
                ("knob", stove.Knob));

            // 火の音。火の強さの文字の表示（FireLevelHud「弱火・中火・強火」）は、2026-12-07 にユーザー「この表記いらない」で付けないことにした
            // （部品は残してある。戻すなら、ここで AddComponent<FireLevelHud>() して burner を入れる）
            SetFields(stove.Burner.gameObject.AddComponent<FireSound>(), ("burner", view));
            return view;
        }

        /// <summary>フライパン（入れる・焼ける・湯気・皿へ移す）</summary>
        static PanView AddPan(Transform pan, GasBurnerView burner, EventRouter router)
        {
            var view = pan.gameObject.AddComponent<PanView>();
            SetFields(view,
                ("router", router),
                ("burner", burner),
                ("steamMaterial", KitchenMaterials.Steam));
            return view;
        }

        /// <summary>塩・こしょうの入れ物（振る）。sideOffset はフライパンの真ん中から、どちらに寄せて振るか（m）</summary>
        static void AddShaker(Transform shaker, string item, Material grainMaterial, float sideOffset, EventRouter router)
        {
            var view = shaker.gameObject.AddComponent<ShakerView>();
            SetFields(view,
                ("router", router),
                ("grainMaterial", grainMaterial));
            var serialized = new SerializedObject(view);
            serialized.FindProperty("item").stringValue = item;
            serialized.FindProperty("sideOffset").floatValue = sideOffset;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>包丁（再生したときに KnifeView が形を作る）</summary>
        static void BuildKnife(Transform parent, EventRouter router)
        {
            var knife = new GameObject("Knife");
            knife.transform.SetParent(parent, false);
            var view = knife.AddComponent<KnifeView>();
            SetFields(view,
                ("router", router),
                ("bladeMaterial", KitchenMaterials.KnifeBlade),
                ("handleMaterial", KitchenMaterials.KnifeHandle));
        }

        /// <summary>カメラで見た物（ピーマン・ブロッコリー）をコンロの上に出す（試し。形は仮）</summary>
        static void BuildStoveItems(Transform parent, EventRouter router)
        {
            var stoveItems = new GameObject("StoveItems");
            stoveItems.transform.SetParent(parent, false);
            var view = stoveItems.AddComponent<StoveItemsView>();
            SetFields(view,
                ("router", router),
                ("pepperMaterial", KitchenMaterials.GreenPepper),
                ("broccoliMaterial", KitchenMaterials.Broccoli),
                ("stemMaterial", KitchenMaterials.VegetableStem));

            // 本番の野菜のモデル（丸ごと版）。長い野菜は寝かせる
            var serialized = new SerializedObject(view);
            var list = serialized.FindProperty("models");
            list.arraySize = 0;
            foreach (var (item, folder, whole, _, lieDown) in Vegetables)
            {
                var model = LoadVegetable(folder, whole);
                if (model == null) continue;
                list.arraySize++;
                var entry = list.GetArrayElementAtIndex(list.arraySize - 1);
                entry.FindPropertyRelative("item").stringValue = item;
                entry.FindPropertyRelative("model").objectReferenceValue = model;
                entry.FindPropertyRelative("lieDown").boolValue = lieDown;
                entry.FindPropertyRelative("scale").floatValue = SizeOf(item);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();

            // カメラなしで試す用：V キーで、マウスで野菜を動かす（items を送る）
            if (router.GetComponent<VegetableTestSender>() == null) router.gameObject.AddComponent<VegetableTestSender>();
            // マウスで押せるテストのボタン（F2 キーで出す / 消す。中身はキーの操作と同じ）
            if (router.GetComponent<TestButtonPanel>() == null) router.gameObject.AddComponent<TestButtonPanel>();
        }

        /// <summary>
        /// 野菜の本番のモデル（Art/Models/Food）。item は items・position の名前。
        /// 長い野菜（lieDown）は、丸ごと版を横に寝かせて置く（モデルは立った向きで入っている）
        /// </summary>
        internal static readonly (string item, string folder, string whole, string halves, bool lieDown)[] Vegetables =
        {
            ("pepper", "green_pepper", "whole_green_pepper", "pepper_halves", false),
            ("broccoli", "broccoli", "whole_broccoli", "broccoli_halves", false),
            ("onion", "onion", "whole_onion", "onion_halves", false),
            ("carrot", "carrot", "whole_carrot_aligned", "carrot_halves", true),
            ("eggplant", "eggplant", "whole_eggplant", "eggplant_halves", true),
            ("corn", "corn", "whole_corn", "corn_halves", true),
            ("chili", "chili", "whole_chili", "chili_halves", true),
            ("napa_cabbage", "napa_cabbage", "whole_napa_cabbage", "napa_cabbage_halves", true),
            // レタス（カメラの学習モデル kitchen.onnx が見つける。2026-12-01）。レタスのモデルがまだないので、白菜のモデルで代わりに出す
            ("lettuce", "napa_cabbage", "whole_napa_cabbage", "napa_cabbage_halves", true),
        };

        internal static GameObject LoadVegetable(string folder, string file)
        {
            var model = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Art/Models/Food/{folder}/{file}.glb");
            if (model == null) Debug.LogWarning($"野菜のモデルがない：{folder}/{file}.glb");
            return model;
        }

        /// <summary>まな板の上の野菜（本番のモデル。切ると二つに割れる）</summary>
        static void BuildBoardVegetable(Transform parent, EventRouter router, PanView pan)
        {
            var board = new GameObject("BoardVegetable");
            board.transform.SetParent(parent, false);
            var view = board.AddComponent<BoardVegetableView>();
            SetFields(view, ("router", router), ("pan", pan));

            var serialized = new SerializedObject(view);
            var list = serialized.FindProperty("models");
            list.arraySize = 0;
            foreach (var (item, folder, whole, halves, lieDown) in Vegetables)
            {
                var wholeModel = LoadVegetable(folder, whole);
                if (wholeModel == null) continue;
                list.arraySize++;
                var entry = list.GetArrayElementAtIndex(list.arraySize - 1);
                entry.FindPropertyRelative("item").stringValue = item;
                entry.FindPropertyRelative("whole").objectReferenceValue = wholeModel;
                entry.FindPropertyRelative("halves").objectReferenceValue = LoadVegetable(folder, halves);
                entry.FindPropertyRelative("lieDown").boolValue = lieDown;
                entry.FindPropertyRelative("scale").floatValue = SizeOf(item);
            }
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 野菜ごとの大きさの倍率。レタスは白菜のモデルで代わりに出すので、おもちゃのレタス（8 cm くらい）に合わせて小さくする
        /// （そのままだとフライパンからはみ出した。2026-12-01）
        /// </summary>
        static float SizeOf(string item) => item == "lettuce" ? 0.5f : 1f;

        /// <summary>にんじん（仮。野菜はチームで作ったモデルに入れかえる予定）</summary>
        static void BuildCarrot(Transform parent, EventRouter router, PanView pan)
        {
            var carrot = new GameObject("Carrot");
            carrot.transform.SetParent(parent, false);
            carrot.transform.position = KitchenLayout.BoardCenter + Vector3.up * CarrotShape.MaxRadius;
            var view = carrot.AddComponent<CarrotView>();
            SetFields(view,
                ("router", router),
                ("pan", pan),
                ("skinMaterial", KitchenMaterials.CarrotSkin),
                ("cutMaterial", KitchenMaterials.CarrotCut),
                ("leafMaterial", KitchenMaterials.CarrotLeaf));
        }
    }
}
