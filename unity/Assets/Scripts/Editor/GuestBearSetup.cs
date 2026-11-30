using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using Omamagoto.Customer;
using UnityEngine;

namespace Omamagoto.Editor
{
    /// <summary>
    /// くまのお客さん（Art/Characters/GuestBear）を、Unity で使えるようにする（2026-11-30）。
    /// メニュー「Omamagoto/くまを準備する」。何回やっても同じになる。
    ///
    /// 1. 骨入りのくま（Rigged/guest_bear_rigged.fbx）を Humanoid にして、アバターを作る
    /// 2. 動きの FBX（骨だけ）を Humanoid にして、くまと同じアバターを使う。動きに名前を付け、くり返すものはくり返す
    ///    「飲む」（anim_sit_drinking）からは、座って手を口へ運ぶ所（EatUp）だけを切り出す。
    ///    手を下ろす（EatDown）は、EatUp を逆に流す（元の動きの「下ろす所」は、缶を横へ置きに腕を大きく広げ、顔も横を向くので、食べる動きに合わない。11-30）
    /// 3. テクスチャ 3 枚から、URP の Lit のマテリアルを作る（metallic_roughness は glTF の形なので、URP の形に詰め直す）
    /// 4. 動きの切りかえ表（Animator Controller）を作る（切りかえは GuestBearView がする）
    ///
    /// 作った物は Art/Characters/GuestBear/Unity/ に置く
    /// </summary>
    public static class GuestBearSetup
    {
        public const string Folder = "Assets/Art/Characters/GuestBear";
        public const string RiggedPath = Folder + "/Rigged/guest_bear_rigged.fbx";
        public const string OutFolder = Folder + "/Unity";
        public const string MaterialPath = OutFolder + "/GuestBear.mat";
        public const string ControllerPath = OutFolder + "/GuestBear.controller";
        const string PackedTexturePath = OutFolder + "/guest_bear_metallic_smoothness.png";

        /// <summary>FBX のファイル名・動きの名前・くり返すか・使うコマ（-1 なら全部）</summary>
        static readonly (string file, string name, bool loop, int first, int last)[] Clips =
        {
            ("guest_bear_rigged", GuestMotions.SitIdle, true, -1, -1),
            ("anim_sit_waiting", GuestMotions.SitWaiting, true, -1, -1),
            // 飲む動き（456 コマ）：120 コマ目までは歩いてきて座る。216〜240 で右手が口へ上がり、328 まで飲み、336〜368 で下ろす（11-30 に手と頭の距離を測った）
            ("anim_sit_drinking", GuestMotions.EatUp, false, 204, 244),
            ("anim_sit_clap", GuestMotions.Clap, false, -1, -1),
            ("anim_sit_thumbsup", GuestMotions.ThumbsUp, false, -1, -1),
            ("anim_sit_disapproval", GuestMotions.Disapproval, false, -1, -1),
            ("anim_sit_talking", GuestMotions.Talk, true, -1, -1),
        };

        [MenuItem("Omamagoto/くまを準備する")]
        public static void Run()
        {
            if (!AssetDatabase.IsValidFolder(OutFolder)) AssetDatabase.CreateFolder(Folder, "Unity");

            Avatar avatar = SetUpRiggedModel();
            if (avatar == null)
            {
                Debug.LogError("くまのアバターが作れなかった（Humanoid の骨の対応がとれない）");
                return;
            }
            SetUpClips(avatar);
            CreateMaterial();
            CreateController();
            AssetDatabase.SaveAssets();
            Debug.Log("くまを準備した：" + OutFolder);
        }

        // ---------------- 1. 骨入りのくま ----------------

        static Avatar SetUpRiggedModel()
        {
            var importer = (ModelImporter)AssetImporter.GetAtPath(RiggedPath);
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.materialImportMode = ModelImporterMaterialImportMode.None; // 色は、自分で作るマテリアルで付ける
            importer.SaveAndReimport();
            return LoadAvatar(RiggedPath);
        }

        static Avatar LoadAvatar(string path)
        {
            foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path))
            {
                if (asset is Avatar avatar && avatar.isHuman) return avatar;
            }
            return null;
        }

        // ---------------- 2. 動き ----------------

        static void SetUpClips(Avatar avatar)
        {
            var byFile = new Dictionary<string, List<(string name, bool loop, int first, int last)>>();
            foreach (var (file, name, loop, first, last) in Clips)
            {
                if (!byFile.ContainsKey(file)) byFile[file] = new List<(string, bool, int, int)>();
                byFile[file].Add((name, loop, first, last));
            }

            foreach (var pair in byFile)
            {
                string path = $"{Folder}/Rigged/{pair.Key}.fbx";
                var importer = (ModelImporter)AssetImporter.GetAtPath(path);
                if (path != RiggedPath)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    importer.avatarSetup = ModelImporterAvatarSetup.CopyFromOther;
                    importer.sourceAvatar = avatar;
                    importer.materialImportMode = ModelImporterMaterialImportMode.None;
                }

                var source = importer.defaultClipAnimations;
                if (source.Length == 0)
                {
                    Debug.LogWarning($"動きがない：{path}");
                    continue;
                }
                var clips = new List<ModelImporterClipAnimation>();
                foreach (var (name, loop, first, last) in pair.Value)
                {
                    var clip = source[0];
                    var copy = new ModelImporterClipAnimation
                    {
                        name = name,
                        takeName = clip.takeName,
                        firstFrame = first >= 0 ? first : clip.firstFrame,
                        lastFrame = last >= 0 ? last : clip.lastFrame,
                        loopTime = loop,
                        loopPose = loop,
                        // 座ったまま動く動きなので、体の位置・向きは動かさない（動きの中に入れる）。
                        // 向きは体の向きを前にする（飲む動きは、歩いてきてうしろを向いて座るので、元の向きのままだと背中が見える）。
                        // 高さは元のまま（座る高さを、どの動きでもそろえる）。前後左右は体の重心を真ん中に
                        lockRootRotation = true,
                        keepOriginalOrientation = false,
                        lockRootHeightY = true,
                        keepOriginalPositionY = true,
                        lockRootPositionXZ = true,
                        keepOriginalPositionXZ = false,
                    };
                    clips.Add(copy);
                }
                importer.clipAnimations = clips.ToArray();
                importer.SaveAndReimport();
            }
        }

        /// <summary>FBX の中の、名前の合う動き</summary>
        public static AnimationClip LoadClip(string motion)
        {
            foreach (var (file, name, _, _, _) in Clips)
            {
                if (name != motion) continue;
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath($"{Folder}/Rigged/{file}.fbx"))
                {
                    if (asset is AnimationClip clip && clip.name == motion) return clip;
                }
            }
            return null;
        }

        // ---------------- 3. マテリアル ----------------

        static void CreateMaterial()
        {
            string basePath = Folder + "/Textures/guest_bear_basecolor.jpg";
            string normalPath = Folder + "/Textures/guest_bear_normal.jpg";
            string mrPath = Folder + "/Textures/guest_bear_metallic_roughness.jpg";

            var normalImporter = (TextureImporter)AssetImporter.GetAtPath(normalPath);
            if (normalImporter.textureType != TextureImporterType.NormalMap)
            {
                normalImporter.textureType = TextureImporterType.NormalMap;
                normalImporter.SaveAndReimport();
            }

            PackMetallicSmoothness(mrPath, PackedTexturePath);

            var material = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
            if (material == null)
            {
                material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "GuestBear" };
                AssetDatabase.CreateAsset(material, MaterialPath);
            }
            material.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>(basePath));
            material.SetColor("_BaseColor", Color.white);
            material.SetTexture("_BumpMap", AssetDatabase.LoadAssetAtPath<Texture2D>(normalPath));
            material.SetFloat("_BumpScale", 1f);
            material.EnableKeyword("_NORMALMAP");
            material.SetTexture("_MetallicGlossMap", AssetDatabase.LoadAssetAtPath<Texture2D>(PackedTexturePath));
            material.EnableKeyword("_METALLICSPECGLOSSMAP");
            material.SetFloat("_Smoothness", 1f); // 画像の A（なめらかさ）に、この数をかける
            material.SetFloat("_SmoothnessTextureChannel", 0); // なめらかさは、金属の画像の A から
            EditorUtility.SetDirty(material);
        }

        /// <summary>
        /// glTF の metallic_roughness（G = ざらつき、B = 金属）を、URP の Lit の形（R = 金属、A = なめらかさ = 1 − ざらつき）に詰め直して、PNG にする
        /// </summary>
        static void PackMetallicSmoothness(string sourcePath, string outPath)
        {
            var source = new Texture2D(2, 2, TextureFormat.RGBA32, false, true);
            source.LoadImage(File.ReadAllBytes(sourcePath));
            var pixels = source.GetPixels32();
            for (int i = 0; i < pixels.Length; i++)
            {
                byte roughness = pixels[i].g, metal = pixels[i].b;
                pixels[i] = new Color32(metal, 0, 0, (byte)(255 - roughness));
            }
            var packed = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false, true);
            packed.SetPixels32(pixels);
            File.WriteAllBytes(outPath, packed.EncodeToPNG());
            Object.DestroyImmediate(source);
            Object.DestroyImmediate(packed);

            AssetDatabase.ImportAsset(outPath);
            var importer = (TextureImporter)AssetImporter.GetAtPath(outPath);
            importer.sRGBTexture = false; // 色ではなく数なので、そのまま
            importer.alphaSource = TextureImporterAlphaSource.FromInput;
            importer.SaveAndReimport();
        }

        // ---------------- 4. 動きの切りかえ表 ----------------

        static void CreateController()
        {
            AssetDatabase.DeleteAsset(ControllerPath); // 毎回作り直す
            var controller = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            var machine = controller.layers[0].stateMachine;
            foreach (var (_, name, _, _, _) in Clips)
            {
                var state = machine.AddState(name);
                state.motion = LoadClip(name);
                if (name == GuestMotions.SitIdle) machine.defaultState = state;
            }
            // 手を下ろす：口へ運ぶ動きを、逆に流す（同じ道すじで、皿の方へもどる）
            var down = machine.AddState(GuestMotions.EatDown);
            down.motion = LoadClip(GuestMotions.EatUp);
            down.speed = -1;
            // 右手の IK（食べるとき、手を皿 → 口に合わせる）は、Animation Rigging でする。足の IK は使わない
            var layers = controller.layers;
            layers[0].iKPass = false;
            controller.layers = layers;

            AddPostureLayer(controller);
            EditorUtility.SetDirty(controller);
        }

        public const string PostureMaskPath = OutFolder + "/GuestBearPosture.mask";

        /// <summary>
        /// 2 番目の層「Posture」：体（腰・背中）・頭・足だけを、座って待つ姿勢（SitIdle）に引きもどす。
        /// だめ出し・グッドなどの動きは、椅子なしで作られていて、おしりが浮いたり、前へ大きく乗り出したりする（11-30 に絵で見た）。
        /// GuestBearView が、動きに合わせてこの層の重さ（0〜1）を変える。腕は引きもどさない（手ぶりはそのまま）
        /// </summary>
        static void AddPostureLayer(AnimatorController controller)
        {
            AssetDatabase.DeleteAsset(PostureMaskPath);
            var mask = new AvatarMask();
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            {
                var part = (AvatarMaskBodyPart)i;
                bool keep = part == AvatarMaskBodyPart.Body || part == AvatarMaskBodyPart.Head
                    || part == AvatarMaskBodyPart.LeftLeg || part == AvatarMaskBodyPart.RightLeg;
                mask.SetHumanoidBodyPartActive(part, keep);
            }
            AssetDatabase.CreateAsset(mask, PostureMaskPath);

            controller.AddLayer("Posture");
            var layers = controller.layers;
            var posture = layers[layers.Length - 1];
            posture.avatarMask = mask;
            posture.blendingMode = AnimatorLayerBlendingMode.Override;
            posture.defaultWeight = 0;
            posture.iKPass = false;
            controller.layers = layers;

            var state = posture.stateMachine.AddState(GuestMotions.SitIdle);
            state.motion = LoadClip(GuestMotions.SitIdle);
            posture.stateMachine.defaultState = state;
        }
    }
}
