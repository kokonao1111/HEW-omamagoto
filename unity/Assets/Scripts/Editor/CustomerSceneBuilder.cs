using Omamagoto.Customer;
using Omamagoto.Events;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations.Rigging;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using static Omamagoto.Editor.KitchenBuildTools;

namespace Omamagoto.Editor
{
    /// <summary>
    /// お客さんの画面（縦のモニター）を、コードで作る（2026-11-30）。メニュー「Omamagoto/お客さんの画面を作り直す」。
    ///
    /// くまのお店：木の床・クリーム色のかべ。くまが椅子に座り、テーブルの上に皿（蓋つき）がある。
    /// キッチンと同じシーンの、はなれた所（Origin）に作り、2 台目のモニター用のカメラ（targetDisplay = 1）で映す。
    /// 寸法は Unity の m（x 右、y 上、z はくまの前）。くまはテーブルの向こうで、カメラの方（+z）を向いて座る。
    /// 先に「Omamagoto/くまを準備する」をしておく
    /// </summary>
    public static class CustomerSceneBuilder
    {
        const string RootName = "Customer";

        /// <summary>お客さんのお店を置く場所（キッチンのカメラに映らない、うしろの方）</summary>
        public static readonly Vector3 Origin = new Vector3(0, 0, -20);

        // ---- 寸法（m）。くまは座った形で入っていて、おしりの下が根元から 9 cm 上 ----
        const float SeatHeight = 0.38f;      // 椅子の座面の高さ
        const float BearSeatOffset = 0.09f;  // くまの根元 → おしりの下
        const float TableHeight = 0.85f;     // テーブルの上面（大きなくまに合わせて高め）
        const float TableRadius = 0.4f;
        const float TableCenterZ = 1.0f;     // テーブルの真ん中（くまのおなかの前が 0.6 m）
        const float PlateZ = 0.78f;          // 皿の真ん中（くまの手がとどく所）
        const float PlateRadius = 0.13f;

        [MenuItem("Omamagoto/お客さんの画面を作り直す")]
        public static void Build()
        {
            var router = Object.FindFirstObjectByType<EventRouter>();
            if (router == null)
            {
                EditorUtility.DisplayDialog("お客さんの画面を作り直す", "シーンに EventRouter（ServerEvents）がありません。", "OK");
                return;
            }
            var bearModel = AssetDatabase.LoadAssetAtPath<GameObject>(GuestBearSetup.RiggedPath);
            var bearMaterial = AssetDatabase.LoadAssetAtPath<Material>(GuestBearSetup.MaterialPath);
            var controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(GuestBearSetup.ControllerPath);
            if (bearMaterial == null || controller == null)
            {
                EditorUtility.DisplayDialog("お客さんの画面を作り直す", "先に「Omamagoto/くまを準備する」をしてください。", "OK");
                return;
            }

            var old = GameObject.Find(RootName);
            if (old != null) Object.DestroyImmediate(old);

            // 原点で作ってから、Origin へ動かす（作る道具が、世界の位置で置くため）
            var root = new GameObject(RootName).transform;
            BuildRoom(Group(root, "Room"));
            var furniture = Group(root, "Furniture");
            BuildChair(furniture);
            BuildTable(furniture);
            var dish = BuildDish(Group(root, "Dish"));
            var bear = BuildBear(root, bearModel, bearMaterial, controller);
            BuildLights(root);
            root.position = Origin;
            var camera = BuildCamera(root);
            var bubble = BuildBubble(root, camera, bear);
            AddGuestBearView(bear, router, dish, bubble);

            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
            Debug.Log("お客さんの画面を作った");
        }

        /// <summary>Unity の位置（m）→ 作る道具の座標（mm。x 右・y 奥・z 上）</summary>
        static Vector3 P(float x, float y, float z) => new Vector3(x, z, y) * 1000f;
        /// <summary>Unity の大きさ（m。横・高さ・奥行き）→ 作る道具の大きさ（mm）</summary>
        static Vector3 S(float width, float height, float depth) => new Vector3(width, depth, height) * 1000f;

        // ---------------- お店 ----------------

        static void BuildRoom(Transform parent)
        {
            // 床（4 × 4 m）と、くまのうしろ・左右のかべ。かべの下に木の板
            RoundedBox(parent, "CafeFloor", P(0, -0.01f, 0.6f), S(4.2f, 0.02f, 4.2f), 0, KitchenMaterials.CafeFloor);
            RoundedBox(parent, "CafeWallBack", P(0, 1.5f, -1.0f), S(4.2f, 3f, 0.05f), 0, KitchenMaterials.CafeWall);
            RoundedBox(parent, "CafeWallLeft", P(-1.8f, 1.5f, 0.6f), S(0.05f, 3f, 3.2f), 0, KitchenMaterials.CafeWall);
            RoundedBox(parent, "CafeWallRight", P(1.8f, 1.5f, 0.6f), S(0.05f, 3f, 3.2f), 0, KitchenMaterials.CafeWall);
            RoundedBox(parent, "WainscotBack", P(0, 0.45f, -0.96f), S(3.6f, 0.9f, 0.03f), 4, KitchenMaterials.CafeWainscot);
            RoundedBox(parent, "WainscotLeft", P(-1.76f, 0.45f, 0.6f), S(0.03f, 0.9f, 3.2f), 4, KitchenMaterials.CafeWainscot);
            RoundedBox(parent, "WainscotRight", P(1.76f, 0.45f, 0.6f), S(0.03f, 0.9f, 3.2f), 4, KitchenMaterials.CafeWainscot);
        }

        /// <summary>木の椅子（座面・4 本の脚・背もたれ）。くまのおしりの下が座面にのる</summary>
        static void BuildChair(Transform parent)
        {
            var chair = Group(parent, "Chair");
            const float seat = 0.5f, thickness = 0.04f;
            RoundedBox(chair, "ChairSeat", P(0, SeatHeight - thickness / 2, 0.05f), S(seat, thickness, seat), 8, KitchenMaterials.CafeChair);
            foreach (float x in new[] { -0.21f, 0.21f })
            {
                foreach (float z in new[] { -0.16f, 0.26f })
                {
                    RoundedBox(chair, "ChairLeg", P(x, (SeatHeight - thickness) / 2, z), S(0.04f, SeatHeight - thickness, 0.04f), 6, KitchenMaterials.CafeChair);
                }
            }
            // 背もたれ（くまの背中のうしろ）
            RoundedBox(chair, "ChairBackPostL", P(-0.21f, SeatHeight + 0.3f, -0.18f), S(0.04f, 0.6f, 0.04f), 6, KitchenMaterials.CafeChair);
            RoundedBox(chair, "ChairBackPostR", P(0.21f, SeatHeight + 0.3f, -0.18f), S(0.04f, 0.6f, 0.04f), 6, KitchenMaterials.CafeChair);
            RoundedBox(chair, "ChairBackRail", P(0, SeatHeight + 0.5f, -0.18f), S(0.46f, 0.12f, 0.03f), 6, KitchenMaterials.CafeChair);
        }

        /// <summary>丸いテーブル（1 本脚）と、白いランチョンマット</summary>
        static void BuildTable(Transform parent)
        {
            var table = Group(parent, "Table");
            var top = new[]
            {
                Part(Mm(0, 0), Mm(TableRadius * 1000 - 6, 0)),
                Part(Mm(TableRadius * 1000 - 6, 0), Mm(TableRadius * 1000, 6), Mm(TableRadius * 1000, 24), Mm(TableRadius * 1000 - 6, 30)),
                Part(Mm(TableRadius * 1000 - 6, 30), Mm(0, 30)),
            };
            Lathe(table, "TableTop", top, P(0, TableHeight - 0.03f, TableCenterZ), KitchenMaterials.CafeTable);
            var pedestal = new[]
            {
                Part(Mm(0, 0), Mm(220, 0)),
                Part(Mm(220, 0), Mm(220, 20), Mm(60, 45)),
                Part(Mm(60, 45), Mm(35, 80), Mm(35, (TableHeight - 0.03f) * 1000)),
            };
            Lathe(table, "TablePedestal", pedestal, P(0, 0, TableCenterZ), KitchenMaterials.IronBlack);
            RoundedBox(table, "PlaceMat", P(0, TableHeight + 0.001f, PlateZ), S(0.42f, 0.002f, 0.3f), 10, KitchenMaterials.TableCloth);
        }

        // ---------------- 料理 ----------------

        /// <summary>皿・料理（仮。料理の写真ができたら、写真にかえる）・蓋（クロッシュ）</summary>
        static Transform BuildDish(Transform parent)
        {
            float r = PlateRadius * 1000;
            var plate = new[]
            {
                Part(Mm(0, 1), Mm(r * 0.6f, 1)),
                Part(Mm(r * 0.6f, 1), Mm(r * 0.62f, 0), Mm(r * 0.68f, 0), Mm(r * 0.7f, 2)),
                Part(Mm(r * 0.7f, 2), Mm(r * 0.9f, 10), Mm(r, 16)),
                Part(Mm(r, 16), Mm(r + 1, 17), Mm(r - 0.5f, 18.5f), Mm(r - 2, 18)),
                Part(Mm(r - 2, 18), Mm(r * 0.75f, 9), Mm(r * 0.6f, 5.5f)),
                Part(Mm(r * 0.6f, 5.5f), Mm(0, 5.3f)),
            };
            Vector3 plateBottom = P(0, TableHeight + 0.002f, PlateZ);
            Lathe(parent, "CustomerPlate", plate, plateBottom, KitchenMaterials.PlateGlaze);

            // 料理（仮）：皿の上の小さな山。食べるたびに小さくする（GuestBearView）
            var food = new[]
            {
                Part(Mm(0, 0), Mm(70, 0)),
                Part(Mm(70, 0), Mm(66, 14), Mm(50, 30), Mm(25, 40), Mm(0, 43)),
            };
            Lathe(parent, "Food", food, plateBottom + new Vector3(0, 0, 5.5f), KitchenMaterials.CarrotSkin);

            // 蓋（クロッシュ）：ステンレスの丸い蓋と、上のつまみ
            var cloche = Group(parent, "Cloche");
            var dome = new[]
            {
                Part(Mm(r - 4, 0), Mm(r - 4, 6), Mm(r - 12, 45), Mm(r * 0.62f, 90), Mm(r * 0.3f, 112), Mm(0, 117)),
                Part(Mm(0, 114), Mm(r * 0.3f, 109), Mm(r * 0.62f, 87), Mm(r - 15, 43), Mm(r - 7, 6), Mm(r - 7, 0), Mm(r - 4, 0)),
            };
            Lathe(cloche, "ClocheDome", dome, plateBottom + new Vector3(0, 0, 16), KitchenMaterials.Stainless);
            var knob = new[]
            {
                Part(Mm(0, 0), Mm(8, 0), Mm(8, 10), Mm(16, 16), Mm(16, 22), Mm(10, 26), Mm(0, 27)),
            };
            Lathe(cloche, "ClocheKnob", knob, plateBottom + new Vector3(0, 0, 16 + 116), KitchenMaterials.Stainless);
            // 料理は動く（すべってくる・蓋が開く・減る）ので、動かない印（static）を外す
            foreach (var part in parent.GetComponentsInChildren<Transform>()) part.gameObject.isStatic = false;
            return parent;
        }

        // ---------------- くま ----------------

        static Transform BuildBear(Transform parent, GameObject model, Material material, AnimatorController controller)
        {
            var bear = (GameObject)PrefabUtility.InstantiatePrefab(model, parent);
            bear.name = "GuestBear";
            bear.transform.localPosition = new Vector3(0, SeatHeight - BearSeatOffset, 0);
            bear.transform.localRotation = Quaternion.identity;
            foreach (var renderer in bear.GetComponentsInChildren<SkinnedMeshRenderer>())
            {
                renderer.sharedMaterial = material;
                renderer.updateWhenOffscreen = true; // 動きで体が大きく動いても、消えないように
            }

            var animator = bear.GetComponent<Animator>();
            animator.runtimeAnimatorController = controller;
            animator.applyRootMotion = false;
            // 2 台目のモニターのカメラは、エディターでは Display 2 を見ていないと描かれず、「見えていない」と動きが止まる。いつも動かす
            animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            AddEatRig(bear, animator);
            AddFork(animator.GetBoneTransform(HumanBodyBones.RightHand));
            AddHeadPoints(animator.GetBoneTransform(HumanBodyBones.Head));
            return bear.transform;
        }

        /// <summary>
        /// 右手に持たせるフォーク（ステンレス。大きなくまの手から見えるように、長さ 30 cm）。
        /// 手の骨の +Y（手首 → 指の向き）に沿わせ、指の先から先が出るようにする
        /// </summary>
        static void AddFork(Transform hand)
        {
            var fork = new GameObject("Fork").transform; // 原点で作ってから、手へ付ける
            var material = KitchenMaterials.Stainless;
            RoundedBox(fork, "ForkHandle", P(0, 0.0f, 0), S(0.022f, 0.19f, 0.009f), 4, material);
            RoundedBox(fork, "ForkNeck", P(0, 0.11f, 0), S(0.014f, 0.04f, 0.007f), 3, material);
            RoundedBox(fork, "ForkHead", P(0, 0.145f, 0), S(0.042f, 0.035f, 0.006f), 3, material);
            foreach (float x in new[] { -0.016f, -0.0055f, 0.0055f, 0.016f })
            {
                RoundedBox(fork, "ForkTine", P(x, 0.19f, 0), S(0.006f, 0.06f, 0.006f), 2, material);
            }
            var tip = new GameObject("ForkTip").transform; // 歯の先（食べ物・口に合わせる所）
            tip.SetParent(fork, false);
            tip.localPosition = new Vector3(0, 0.215f, 0);
            foreach (var part in fork.GetComponentsInChildren<Transform>()) part.gameObject.isStatic = false;
            fork.SetPositionAndRotation(hand.position + hand.up * 0.06f, hand.rotation);
            fork.SetParent(hand, true); // 持ち方（手の中の位置・向き）は、ここで決まる。あとで GuestBearView に覚えさせて、テーブルへ置く
        }

        /// <summary>
        /// フォークの置き場（皿の右のランチョンマットの上。くまから見て右）を作り、フォークをそこへ置く。
        /// 手の中での持ち方は、view に覚えさせる（食べるときに手に持ち、食べ終わったら置き場にもどす）
        /// </summary>
        static void PlaceForkOnTable(GuestBearView view, Transform fork, Transform dish)
        {
            var rest = new GameObject("ForkRest").transform;
            rest.SetParent(dish, false);
            // 長さ（フォークの +Y）をくまから遠ざかる向き（+Z）に、平らな面（+Z）を上に
            rest.position = dish.parent.position + new Vector3(PlateRadius + 0.06f, TableHeight + 0.006f, PlateZ - 0.04f);
            rest.rotation = Quaternion.LookRotation(Vector3.up, Vector3.forward);
            SetValue(view, "forkGripPosition", fork.localPosition);
            SetValue(view, "forkGripRotation", fork.localRotation);
            fork.SetParent(rest, false);
            fork.localPosition = Vector3.zero;
            fork.localRotation = Quaternion.identity;
            SetFields(view, ("fork", fork), ("forkRest", rest));
        }

        static void SetValue(Object component, string field, object value)
        {
            var serialized = new SerializedObject(component);
            var property = serialized.FindProperty(field);
            if (value is Vector3 v) property.vector3Value = v;
            else if (value is Quaternion q) property.quaternionValue = q;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>
        /// 頭の骨の子に、口（フォークの先を合わせる所）と、エフェクトを出す所（顔の前の少し上）を置く。
        /// くまの口は、頭の骨から 前 27〜28 cm・上 0〜2 cm（11-30 に形から測った）
        /// </summary>
        static void AddHeadPoints(Transform head)
        {
            var mouth = new GameObject("Mouth").transform;
            mouth.position = head.position + new Vector3(0.02f, 0.0f, 0.27f);
            mouth.SetParent(head, true);

            var effects = new GameObject("ReactionEffects").transform;
            effects.position = head.position + new Vector3(0, 0.15f, 0.3f); // 顔の前の少し上（まわりに広がる）
            effects.SetParent(head, true);
            var component = effects.gameObject.AddComponent<ReactionEffects>();
            SetFields(component,
                ("heartMaterial", KitchenMaterials.FxHeart),
                ("dropMaterial", KitchenMaterials.FxDrop),
                ("sparkleMaterial", KitchenMaterials.FxSparkle));
        }

        /// <summary>くまの流れ（GuestBearView）をつなぐ</summary>
        static void AddGuestBearView(Transform bear, EventRouter router, Transform dish, SpeechBubble bubble)
        {
            var animator = bear.GetComponent<Animator>();
            var view = bear.gameObject.AddComponent<GuestBearView>();
            var rig = bear.GetComponentInChildren<Rig>();
            SetFields(view,
                ("router", router),
                ("animator", animator),
                ("rightIK", rig.transform.Find("RightHandIK").GetComponent<TwoBoneIKConstraint>()),
                ("leftIK", rig.transform.Find("LeftHandIK").GetComponent<TwoBoneIKConstraint>()),
                ("handTarget", rig.transform.Find("RightHandTarget")),
                ("leftHandTarget", rig.transform.Find("LeftHandTarget")),
                ("mouth", FindDeep(bear, "Mouth")),
                ("forkTip", FindDeep(bear, "ForkTip")),
                ("dish", dish),
                ("food", dish.Find("Food")),
                ("cloche", dish.Find("Cloche")),
                ("bubble", bubble),
                ("effects", FindDeep(bear, "ReactionEffects").GetComponent<ReactionEffects>()));
            PlaceForkOnTable(view, FindDeep(bear, "Fork"), dish);
        }

        static Transform FindDeep(Transform root, string objectName)
        {
            foreach (var child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == objectName) return child;
            }
            return null;
        }

        /// <summary>
        /// 両手の IK（Animation Rigging の Two Bone IK）。手の位置（と向き）を、目標（RightHandTarget・LeftHandTarget）に合わせる。
        /// 右手：食べるとき（皿 → 口）・フォークを取る・置くとき。両手：拍手のとき（手を胸の前で合わせる）。
        /// Rig の重さは 1 のままで、それぞれの IK の重さ（ふだんは 0 ＝ 動きのまま）を GuestBearView が動かす
        /// </summary>
        static void AddEatRig(GameObject bear, Animator animator)
        {
            var rigBuilder = bear.AddComponent<RigBuilder>();
            var rigObject = new GameObject("HandRig");
            rigObject.transform.SetParent(bear.transform, false);
            var rig = rigObject.AddComponent<Rig>();
            rig.weight = 1;
            rigBuilder.layers.Clear();
            rigBuilder.layers.Add(new RigLayer(rig));

            AddArmIK(rigObject.transform, animator, right: true);
            AddArmIK(rigObject.transform, animator, right: false);
        }

        static void AddArmIK(Transform rig, Animator animator, bool right)
        {
            string side = right ? "Right" : "Left";
            Transform upper = animator.GetBoneTransform(right ? HumanBodyBones.RightUpperArm : HumanBodyBones.LeftUpperArm);
            Transform lower = animator.GetBoneTransform(right ? HumanBodyBones.RightLowerArm : HumanBodyBones.LeftLowerArm);
            Transform hand = animator.GetBoneTransform(right ? HumanBodyBones.RightHand : HumanBodyBones.LeftHand);

            var target = new GameObject(side + "HandTarget").transform;
            target.SetParent(rig, false);
            target.SetPositionAndRotation(hand.position, hand.rotation);
            var hint = new GameObject(side + "ElbowHint").transform;
            hint.SetParent(rig, false);
            hint.position = lower.position + new Vector3(right ? 0.25f : -0.25f, -0.1f, -0.1f); // ひじは外の少し下・うしろ

            var ikObject = new GameObject(side + "HandIK");
            ikObject.transform.SetParent(rig, false);
            var ik = ikObject.AddComponent<TwoBoneIKConstraint>();
            ik.weight = 0;
            ik.data.root = upper;
            ik.data.mid = lower;
            ik.data.tip = hand;
            ik.data.target = target;
            ik.data.hint = hint;
            ik.data.targetPositionWeight = 1;
            ik.data.targetRotationWeight = 0; // 手の向きは、ふだんは動きのまま（拍手のときだけ合わせる）
            ik.data.hintWeight = 1;
        }

        // ---------------- 光・カメラ ----------------

        static void BuildLights(Transform parent)
        {
            // テーブルの上の、あたたかいペンダントライト
            var lamp = new GameObject("PendantLight").AddComponent<Light>();
            lamp.transform.SetParent(parent, false);
            lamp.transform.localPosition = new Vector3(0.2f, 2.3f, 1.1f);
            lamp.type = LightType.Point;
            lamp.color = new Color(1f, 0.85f, 0.66f);
            lamp.intensity = 4f;
            lamp.range = 5f;
            lamp.shadows = LightShadows.Soft;

            // 前からの、やわらかい明かり（くまの顔が暗くならないように）
            var fill = new GameObject("FillLight").AddComponent<Light>();
            fill.transform.SetParent(parent, false);
            fill.transform.localPosition = new Vector3(-0.6f, 1.6f, 2.6f);
            fill.type = LightType.Point;
            fill.color = new Color(1f, 0.95f, 0.88f);
            fill.intensity = 2f;
            fill.range = 5f;
            fill.shadows = LightShadows.None;
        }

        /// <summary>縦のモニター用のカメラ（2 台目のモニター）。くまの正面の少し上から、くまとテーブルを映す</summary>
        static Camera BuildCamera(Transform parent)
        {
            var cameraObject = new GameObject("CustomerCamera");
            cameraObject.transform.SetParent(parent, false);
            var camera = cameraObject.AddComponent<Camera>();
            // 縦長の画面に、くまの頭の上（ふきだしの場所）からテーブルの脚までが入るように（11-30 に縦長の絵で決めた）
            Vector3 eye = Origin + new Vector3(0, 1.5f, 3.7f);
            Vector3 lookAt = Origin + new Vector3(0, 0.95f, 0.35f);
            cameraObject.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(lookAt - eye));
            camera.fieldOfView = 44; // 縦の画角（縦長の画面）
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 20f;
            camera.targetDisplay = 1; // 2 台目のモニター
            camera.allowHDR = true;
            camera.allowMSAA = true;
            var cameraData = camera.GetUniversalAdditionalCameraData();
            cameraData.renderPostProcessing = true;
            cameraData.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
            cameraObject.AddComponent<SecondDisplay>();
            return camera;
        }

        // ---------------- ふきだし ----------------

        const string BubbleTexturePath = "Assets/Art/Textures/generated/speech_bubble.png";

        /// <summary>
        /// くまの頭の横のふきだし。お客さんのカメラに重ねる Canvas（縦長 1080 × 1920 を元に大きさを合わせる）。
        /// 文字のフォントは、再生したときに Windows の日本語のフォントを入れる（SpeechBubble）
        /// </summary>
        static SpeechBubble BuildBubble(Transform parent, Camera camera, Transform bear)
        {
            var importer = (TextureImporter)AssetImporter.GetAtPath(BubbleTexturePath);
            if (importer.textureType != TextureImporterType.Sprite)
            {
                importer.textureType = TextureImporterType.Sprite;
                importer.alphaIsTransparency = true;
                importer.SaveAndReimport();
            }

            var canvasObject = new GameObject("CustomerUI");
            canvasObject.transform.SetParent(parent, false);
            var canvas = canvasObject.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = camera;
            canvas.planeDistance = 0.5f;
            var scaler = canvasObject.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1080, 1920);
            scaler.matchWidthOrHeight = 1;

            var panel = new GameObject("Bubble", typeof(RectTransform)).GetComponent<RectTransform>();
            panel.SetParent(canvasObject.transform, false);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0.5f);
            panel.pivot = new Vector2(0.3f, 0.05f); // しっぽの先のあたり
            panel.sizeDelta = new Vector2(560, 437); // 画像（512 × 400）と同じ形で、少し大きく
            var image = panel.gameObject.AddComponent<Image>();
            image.sprite = AssetDatabase.LoadAssetAtPath<Sprite>(BubbleTexturePath);
            image.raycastTarget = false;

            var labelRect = new GameObject("Text", typeof(RectTransform)).GetComponent<RectTransform>();
            labelRect.SetParent(panel, false);
            labelRect.anchorMin = new Vector2(0, 0.25f);
            labelRect.anchorMax = new Vector2(1, 0.95f);
            labelRect.offsetMin = new Vector2(40, 0);
            labelRect.offsetMax = new Vector2(-40, -10);
            var label = labelRect.gameObject.AddComponent<Text>();
            label.alignment = TextAnchor.MiddleCenter;
            label.fontSize = 64;
            label.lineSpacing = 1.05f;
            label.resizeTextForBestFit = true;
            label.resizeTextMinSize = 30;
            label.resizeTextMaxSize = 72;
            label.color = new Color(0.29f, 0.18f, 0.12f);
            label.raycastTarget = false;

            var bubble = canvasObject.AddComponent<SpeechBubble>();
            var head = bear.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
            SetFields(bubble, ("viewCamera", camera), ("anchor", head), ("panel", panel), ("label", label));
            return bubble;
        }
    }
}
