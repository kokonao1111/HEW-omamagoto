using System.Collections.Generic;
using Omamagoto.Kitchen;
using Omamagoto.Kitchen.Shapes;
using UnityEngine;
using static Omamagoto.Editor.KitchenBuildTools;

namespace Omamagoto.Editor
{
    /// <summary>
    /// 電子レンジ（白い本体）。
    /// - 扉：黒いスモークガラス。裏に黒い印刷の枠、窓の所は穴のあいた金属の板（中が少し見える）。曲がった棒の取っ手
    /// - 下の操作パネル：時計の表示（光る）、丸い 3 つのボタン、ギザギザのダイヤル
    /// - 横と上の通気の穴、ゴムの足、本体の継ぎ目
    /// 温めているときに中が光るのは、MicrowaveCavity のマテリアル（いまは光らせていない。電子レンジの演出は目標）
    ///
    /// 寸法は電子レンジの左手前の下（現実の座標 mm）から測る。前の面は y = 0、上は z
    /// </summary>
    public static class KitchenMicrowaveBuilder
    {
        const float FootHeight = 8;
        const float DoorThickness = 7;
        static readonly Vector3 Up = new Vector3(0, 0, 1); // 現実の座標の「上」（z）

        // 扉と窓（電子レンジの左手前の下から、mm）。右がわは、電子レンジの横幅に合わせる（2026-11-24 に 280 → 240 mm にした）
        const float W = KitchenLayout.MicrowaveWidth;
        const float DoorLeft = 6, DoorRight = W - 6, DoorBottom = 52, DoorTop = 224;
        const float WindowLeft = 22, WindowRight = W - 66, WindowBottom = 70, WindowTop = 206;
        const float HandleX = W - 30;  // 取っ手（扉の右はしの近く）
        const float DialX = W - 42;    // ダイヤル（操作パネルの右）

        static Vector3 origin; // 電子レンジの左手前の下（現実の座標 mm）

        /// <summary>電子レンジを作る。返すのは扉の入れ物（蝶番の所。ここを Y のまわりに回すと扉が開く）</summary>
        public static Transform Build(Transform parent)
        {
            origin = new Vector3(KitchenLayout.MicrowaveX, KitchenLayout.MicrowaveY, 0);
            var microwave = Group(parent, "Microwave");

            BuildBody(microwave);
            BuildInterior(microwave);
            var door = DoorHinge(microwave);
            BuildDoor(door);
            BuildHandle(door);
            BuildControlPanel(microwave);
            BuildDial(microwave);
            BuildVents(microwave);

            // 扉は再生中に動くので、動かない物の印（Static）を外す
            foreach (var part in door.GetComponentsInChildren<Transform>(true)) part.gameObject.isStatic = false;
            return door;
        }

        /// <summary>扉の入れ物：扉の左のはし（蝶番）・前の面の高さの真ん中に置く</summary>
        static Transform DoorHinge(Transform microwave)
        {
            var hinge = Group(microwave, "Door");
            Vector3 position = P(DoorLeft, 0, (DoorBottom + DoorTop) / 2);
            hinge.position = KitchenLayout.ToWorld(position.x, position.y, position.z);
            return hinge;
        }

        // 庫内（扉の奥の空洞）の大きさ（mm。電子レンジの左手前の下から）。2026-12-07 ユーザー「電子レンジの中身もちゃんと作って」
        const float CavityLeft = 16, CavityRight = W - 54, CavityBottom = 62, CavityTop = 214, CavityBack = KitchenLayout.MicrowaveDepth - 20;

        /// <summary>
        /// 庫内：明るい灰色の床・かべ・天井・奥、ガラスのターンテーブルと回転リング、右のかべのマイカ板（電波の出口のふた）、庫内灯。
        /// 前は、扉の奥にうす板を 1 枚貼って庫内に見せていただけで、扉を開けても中がなかった。
        /// 庫内灯は、扉を開けると点く（MicrowaveDoorView）。当たり判定は、再生したときに KitchenPhysics が付ける（物を入れられる）
        /// </summary>
        static void BuildInterior(Transform microwave)
        {
            float cx = (CavityLeft + CavityRight) / 2, cz = (CavityBottom + CavityTop) / 2;
            float width = CavityRight - CavityLeft, height = CavityTop - CavityBottom, depth = CavityBack;
            const float liner = 1f; // 庫内の板の厚さ
            var cavity = KitchenMaterials.MicrowaveInterior; // 光が当たる材質（前の MicrowaveCavity は光の計算をしないので、平らな灰色に見えた）
            RoundedBox(microwave, "CavityFloor", P(cx, depth / 2, CavityBottom + liner / 2), new Vector3(width, depth, liner), 0.3f, cavity);
            RoundedBox(microwave, "CavityCeiling", P(cx, depth / 2, CavityTop - liner / 2), new Vector3(width, depth, liner), 0.3f, cavity);
            RoundedBox(microwave, "CavityLeftWall", P(CavityLeft + liner / 2, depth / 2, cz), new Vector3(liner, depth, height), 0.3f, cavity);
            RoundedBox(microwave, "CavityRightWall", P(CavityRight - liner / 2, depth / 2, cz), new Vector3(liner, depth, height), 0.3f, cavity);
            RoundedBox(microwave, "CavityBackWall", P(cx, CavityBack - liner / 2, cz), new Vector3(width, liner, height), 0.3f, cavity);

            // 右のかべのマイカ板（うすい茶色の四角）
            RoundedBox(microwave, "MicaCover", P(CavityRight - liner - 0.4f, 70, CavityTop - 45), new Vector3(0.8f, 46, 40), 2f,
                KitchenMaterials.IgniterCeramic);

            // ターンテーブル：真ん中の回す軸・回転リング（コロ）・ガラスの皿（ふちが少し上がる）
            float tableX = cx, tableY = depth / 2 + 4, floor = CavityBottom + liner;
            Lathe(microwave, "TurntableCoupler", new[] { Part(Mm(7, 0), Mm(7, 6)), Part(Mm(7, 6), Mm(0, 6)) },
                P(tableX, tableY, floor), KitchenMaterials.BlackResin, meshName: "MicrowaveCoupler");
            Lathe(microwave, "TurntableRoller", new[]
            {
                Part(Mm(36, 0), Mm(38, 0), Mm(38, 5)),
                Part(Mm(38, 5), Mm(36, 5), Mm(36, 0)),
            }, P(tableX, tableY, floor), KitchenMaterials.BlackResin, meshName: "MicrowaveRoller");
            float plateRadius = Mathf.Min(width, depth) / 2 - 6;
            Lathe(microwave, "TurntableGlass", new[]
            {
                Part(Mm(0, 0), Mm(plateRadius - 8, 0)),                                             // 裏
                Part(Mm(plateRadius - 8, 0), Mm(plateRadius - 2, 2), Mm(plateRadius, 6)),           // ふちの裏
                Part(Mm(plateRadius, 6), Mm(plateRadius - 2.5f, 6.5f)),                             // ふち
                Part(Mm(plateRadius - 2.5f, 6.5f), Mm(plateRadius - 9, 3), Mm(0, 3)),               // のせる面
            }, P(tableX, tableY, floor + 5), KitchenMaterials.Glass, meshName: "MicrowaveTurntable");

            // 庫内灯（あたたかい色。はじめは消えている。扉を開けると点く）
            var lamp = new GameObject("CavityLight");
            lamp.transform.SetParent(microwave, false);
            lamp.transform.position = KitchenLayout.ToWorld(P(cx, depth * 0.45f, CavityTop - 12).x, P(cx, depth * 0.45f, CavityTop - 12).y, CavityTop - 12);
            var light = lamp.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = new Color(1f, 0.86f, 0.62f);
            light.range = 0.22f;
            light.intensity = 0;
            light.shadows = LightShadows.None;
        }

        /// <summary>電子レンジの中の位置（mm）→ 現実の座標（mm）</summary>
        static Vector3 P(float x, float y, float z) => origin + new Vector3(x, y, z);

        /// <summary>本体・足・継ぎ目</summary>
        static void BuildBody(Transform microwave)
        {
            float w = KitchenLayout.MicrowaveWidth, d = KitchenLayout.MicrowaveDepth, h = KitchenLayout.MicrowaveHeight;

            foreach (float fx in new[] { 24f, w - 24 })
            {
                foreach (float fy in new[] { 24f, d - 24 })
                {
                    Lathe(microwave, "Foot", new[] { Part(Mm(9, 0), Mm(9.5f, 5), Mm(8, FootHeight + 1)), Part(Mm(8, FootHeight + 1), Mm(0, FootHeight + 1)) },
                        P(fx, fy, 0), KitchenMaterials.Rubber, meshName: "MicrowaveFoot");
                }
            }

            // 本体：中に庫内の空洞があるように、部品に分けて作る（12-07。前は中まで詰まった 1 つの箱だった）。
            // 横の面は左右の部品 1 つずつ（外の角は丸く）、上・下・奥は、そのあいだをふさぐ。つなぎ目は、ほとんど見えない細さ
            float bodyHeight = h - FootHeight, bodyZ = FootHeight + bodyHeight / 2;
            RoundedBox(microwave, "MicrowaveBody", P(CavityLeft / 2, d / 2, bodyZ), new Vector3(CavityLeft, d, bodyHeight), 6,
                KitchenMaterials.ApplianceWhite);                                                                           // 左のかべ
            float rightWidth = w - CavityRight;
            RoundedBox(microwave, "MicrowaveBodyRight", P(CavityRight + rightWidth / 2, d / 2, bodyZ), new Vector3(rightWidth, d, bodyHeight), 9,
                KitchenMaterials.ApplianceWhite);                                                                           // 右（操作パネルの奥）
            // 上・下・奥の部品は、左右の部品の丸めた角の所まで重ねる（つなぎ目に、くぼみができないように）
            float innerLeft = CavityLeft - 6, innerRight = CavityRight + 9;
            float innerX = (innerLeft + innerRight) / 2, innerWidth = innerRight - innerLeft;
            RoundedBox(microwave, "MicrowaveBodyTop", P(innerX, d / 2 + 0.05f, (CavityTop + h) / 2 - 0.05f), new Vector3(innerWidth, d - 0.1f, h - CavityTop - 0.1f), 0.3f,
                KitchenMaterials.ApplianceWhite);                                                                           // 天板
            RoundedBox(microwave, "MicrowaveBodyBottom", P(innerX, d / 2 + 0.05f, (FootHeight + CavityBottom) / 2), new Vector3(innerWidth, d - 0.1f, CavityBottom - FootHeight), 0.3f,
                KitchenMaterials.ApplianceWhite);                                                                           // 底（前に操作パネル）
            RoundedBox(microwave, "MicrowaveBodyBack", P(innerX, (CavityBack + d) / 2, (CavityBottom + CavityTop) / 2), new Vector3(innerWidth, d - CavityBack, CavityTop - CavityBottom + 2), 0.3f,
                KitchenMaterials.ApplianceWhite);                                                                           // 奥

            // 前の枠と、上と横をおおうカバーの継ぎ目（細い溝）。前から 14 mm の所を 1 周
            Vector2[] outline = SweepMesh.RoundedRect(w + 0.6f, bodyHeight + 0.6f, 9.2f, 6);
            var seam = new Vector3[outline.Length];
            for (int i = 0; i < outline.Length; i++) seam[i] = P(w / 2 + outline[i].x, 14, FootHeight + bodyHeight / 2 + outline[i].y);
            Sweep(microwave, "MicrowaveSeam", SweepMesh.Circle(0.45f, 6), seam, new Vector3(0, 1, 0), KitchenMaterials.VentHole,
                closedPath: true);
        }

        /// <summary>扉：前のスモークガラス、裏の黒い枠、窓の穴あき板、その奥の庫内（全部、扉の入れ物の子にする）</summary>
        static void BuildDoor(Transform microwave)
        {
            float doorWidth = DoorRight - DoorLeft, doorHeight = DoorTop - DoorBottom;
            float doorCenterX = (DoorLeft + DoorRight) / 2, doorCenterZ = (DoorBottom + DoorTop) / 2;
            float windowWidth = WindowRight - WindowLeft, windowHeight = WindowTop - WindowBottom;
            float windowCenterX = (WindowLeft + WindowRight) / 2, windowCenterZ = (WindowBottom + WindowTop) / 2;

            // 前のガラス（厚さ 3 mm）
            RoundedBox(microwave, "DoorGlass", P(doorCenterX, -DoorThickness + 1.5f, doorCenterZ), new Vector3(doorWidth, 3, doorHeight), 1.5f,
                KitchenMaterials.SmokedGlass);

            // ガラスの裏の黒い枠（窓のまわり）
            const float frameDepth = 4;
            float frameY = -frameDepth / 2;
            void Frame(string name, float left, float right, float bottom, float top)
            {
                RoundedBox(microwave, name, P((left + right) / 2, frameY, (bottom + top) / 2), new Vector3(right - left, frameDepth, top - bottom), 0.5f,
                    KitchenMaterials.DoorPrint);
            }
            Frame("DoorFrameTop", DoorLeft, DoorRight, WindowTop, DoorTop);
            Frame("DoorFrameBottom", DoorLeft, DoorRight, DoorBottom, WindowBottom);
            Frame("DoorFrameLeft", DoorLeft, WindowLeft, WindowBottom, WindowTop);
            Frame("DoorFrameRight", WindowRight, DoorRight, WindowBottom, WindowTop);

            // 窓：穴のあいた金属の板。その奥に、本物の庫内が見える（12-07。前は、扉の裏に庫内に見せる板を貼っていた）
            RoundedBox(microwave, "DoorMesh", P(windowCenterX, -2.2f, windowCenterZ), new Vector3(windowWidth, 0.3f, windowHeight), 0,
                KitchenMaterials.MicrowaveMesh);
        }

        /// <summary>
        /// 取っ手：扉の右に、縦の棒。上と下の 2 か所で扉から出て、なめらかに曲がって縦に走る。
        /// 付け根には、丸い座金
        /// </summary>
        static void BuildHandle(Transform microwave)
        {
            const float x = HandleX, bottom = 92, top = 186, reach = 19;
            float front = -DoorThickness;
            Vector3[] path = SweepMesh.Polyline(new[]
            {
                P(x, front, bottom),
                P(x, front - reach, bottom + 6),
                P(x, front - reach, top - 6),
                P(x, front, top),
            }, 10f, 10);
            Sweep(microwave, "MicrowaveHandle", SweepMesh.RoundedRect(13, 9, 4, 5), path, Up, KitchenMaterials.SilverPlastic);

            foreach (float z in new[] { bottom, top })
            {
                var boss = Lathe(microwave, "HandleBoss", new[] { Part(Mm(9, 0), Mm(9, 1.6f), Mm(7.5f, 3f)), Part(Mm(7.5f, 3f), Mm(0, 3f)) },
                    P(x, front, z), KitchenMaterials.SilverPlastic, meshName: "MicrowaveHandleBoss");
                boss.rotation = Quaternion.Euler(-90, 0, 0); // ろくろの軸（上）を、手前に向ける
            }
        }

        /// <summary>扉の下の操作パネル：時計の表示と、丸い 3 つのボタン</summary>
        static void BuildControlPanel(Transform microwave)
        {
            const float rowZ = 30;

            // 表示：黒いガラスの窓に、光る数字
            RoundedBox(microwave, "DisplayWindow", P(56, -0.8f, rowZ), new Vector3(80, 1.6f, 18), 2, KitchenMaterials.GlassTop);
            Vector2 size = KitchenMaterials.MicrowaveDisplaySize * 1000f;
            RoundedBox(microwave, "Display", P(56, -1.7f, rowZ), new Vector3(size.x, 0.3f, size.y), 0, KitchenMaterials.MicrowaveDisplay);

            // ボタン：はしが丸い横長のボタンを 3 つ（表示とダイヤルの間に入るように、詰めて並べる）
            for (int i = 0; i < 3; i++)
            {
                RoundedBox(microwave, $"Button{i + 1}", P(108 + i * 29, -1.5f, rowZ), new Vector3(24, 5, 11), 5.4f, KitchenMaterials.ButtonLight);
            }
        }

        /// <summary>ダイヤル：銀色の台座と、まわりにギザギザのついたつまみ。上に、向きの印の溝</summary>
        static void BuildDial(Transform microwave)
        {
            // ダイヤルは手前を向く。ろくろの形は上（+Y）に向けて作るので、入れ物ごと -90 度回す
            var dial = new GameObject("Dial").transform;
            dial.SetParent(microwave, false);
            Vector3 center = P(DialX, 0, 30);
            dial.position = KitchenLayout.ToWorld(center.x, center.y, center.z);
            dial.rotation = Quaternion.Euler(-90, 0, 0);

            AddLocal(dial, "DialBezel", LatheMesh.Build(new[]
            {
                new LathePart(0, Mm(17, 0) / 1000, Mm(17, 1) / 1000, Mm(16, 2) / 1000, Mm(14.5f, 2.1f) / 1000),
            }, 64), KitchenMaterials.SilverPlastic);

            AddLocal(dial, "DialKnob", LatheMesh.Build(new[]
            {
                new LathePart(0, Mm(13.4f, 2) / 1000, Mm(13.4f, 12) / 1000),
                new LathePart(0, Mm(13.4f, 12) / 1000, Mm(12.6f, 13.6f) / 1000, Mm(10.5f, 14.4f) / 1000, Mm(0, 14.7f) / 1000),
            }, 64), KitchenMaterials.SilverPlastic);

            // ギザギザ：細い山を 36 本、側面に並べる
            Mesh rib = RoundedBoxMesh.Build(new Vector3(0.0012f, 0.0094f, 0.0017f), 0.0004f, 2);
            var ribs = new List<CombineInstance>();
            for (int i = 0; i < 36; i++)
            {
                float angle = i * 10f;
                Vector3 position = Quaternion.Euler(0, -angle, 0) * new Vector3(0.0134f, 0.0074f, 0);
                ribs.Add(new CombineInstance { mesh = rib, transform = Matrix4x4.TRS(position, Quaternion.Euler(0, -angle, 0), Vector3.one) });
            }
            var ribMesh = new Mesh();
            ribMesh.CombineMeshes(ribs.ToArray(), true, true);
            AddLocal(dial, "DialRibs", ribMesh, KitchenMaterials.SilverPlastic);

            // 向きの印：上の面に、黒い細い溝
            AddLocal(dial, "DialMark", RoundedBoxMesh.Build(new Vector3(0.0018f, 0.0006f, 0.008f), 0.0003f, 2), KitchenMaterials.VentHole,
                new Vector3(0, 0.0146f, 0.0055f));
        }

        /// <summary>横と上の、細長い通気の穴（黒い細長い形で表す）</summary>
        static void BuildVents(Transform microwave)
        {
            float w = KitchenLayout.MicrowaveWidth, d = KitchenLayout.MicrowaveDepth, h = KitchenLayout.MicrowaveHeight;

            // 右の横の面：奥の上のほうに、4 列 × 11 段
            Mesh sideSlot = RoundedBoxMesh.Build(ToWorldSize(new Vector3(0.6f, 16, 3.2f)), 0.0003f, 2);
            var side = new List<(Mesh, Matrix4x4)>();
            for (int column = 0; column < 4; column++)
            {
                for (int row = 0; row < 11; row++)
                {
                    side.Add((sideSlot, At(new Vector3(0.1f, d - 100 + column * 22, 120 + row * 8), Quaternion.identity))); // 奥のほう
                }
            }
            Combined(microwave, "SideVents", P(w, 0, 0), KitchenMaterials.VentHole, side);

            // 上の面：奥に 1 列
            Mesh topSlot = RoundedBoxMesh.Build(ToWorldSize(new Vector3(3.2f, 30, 0.6f)), 0.0003f, 2);
            var top = new List<(Mesh, Matrix4x4)>();
            int topCount = (int)((w - 80) / 10) + 1; // 左右 40 mm ずつ空けて、10 mm おき
            for (int i = 0; i < topCount; i++) top.Add((topSlot, At(new Vector3(40 + i * 10, d - 40, 0.1f), Quaternion.identity)));
            Combined(microwave, "TopVents", P(0, 0, h), KitchenMaterials.VentHole, top);
        }

        /// <summary>入れ物の中の位置（m）に、メッシュを置く（ダイヤルのように、入れ物ごと回すとき）</summary>
        static void AddLocal(Transform parent, string objectName, Mesh mesh, Material material, Vector3 localPosition = default)
        {
            var gameObject = new GameObject(objectName);
            gameObject.transform.SetParent(parent, false);
            gameObject.transform.localPosition = localPosition;
            gameObject.AddComponent<MeshFilter>().sharedMesh = SaveMesh(mesh, "Microwave" + objectName);
            gameObject.AddComponent<MeshRenderer>().sharedMaterial = material;
            gameObject.isStatic = true;
        }
    }
}
