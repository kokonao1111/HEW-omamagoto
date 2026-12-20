using Omamagoto.Kitchen;
using UnityEngine;
using static Omamagoto.Editor.KitchenBuildTools;

namespace Omamagoto.Editor
{
    /// <summary>
    /// 天板・引き出し・壁（明るい家のキッチン）。
    /// 本物の台所のように、天板と壁は遊ぶ範囲（KitchenLayout の幅）より左右に長くのばす。
    /// </summary>
    public static class KitchenRoomBuilder
    {
        public const float CounterThickness = 30;  // 天板（人工大理石）の厚さ mm
        const float SideExtension = 700;    // 天板と引き出しを、左右にこれだけのばす mm
        const float WallHeight = 1500;      // 壁は天井の近くまでのばす（カメラから壁の上の端が見えないように）
        const float WallExtension = 2000;   // 壁を、左右にこれだけのばす mm

        public static void Build(Transform parent)
        {
            float w = KitchenLayout.Width, d = KitchenLayout.Depth;
            float left = -SideExtension, right = w + SideExtension;
            float counterWidth = right - left;

            // 天板：白い人工大理石。ふちは 3 mm 丸める
            RoundedBox(parent, "Countertop", new Vector3((left + right) / 2, d / 2, -CounterThickness / 2), new Vector3(counterWidth, d, CounterThickness), 3,
                KitchenMaterials.CounterQuartz, collider: true);

            BuildDrawers(parent, left, counterWidth, d);
            BuildWall(parent, w, d);
        }

        /// <summary>天板の下：白い引き出しを並べる（12-21：取っ手はなくした。ユーザー「とってみたいなのいらない」）</summary>
        static void BuildDrawers(Transform parent, float left, float counterWidth, float d)
        {
            float bottom = -KitchenLayout.BaseHeight - 300; // 画面の下にはみ出すので、下に長めにしておく
            float top = -CounterThickness;
            float height = top - bottom;
            RoundedBox(parent, "Cabinet", new Vector3(left + counterWidth / 2, d / 2 + 10, bottom + height / 2), new Vector3(counterWidth - 4, d - 20, height), 0,
                KitchenMaterials.CabinetWhite, collider: true); // 台の前から落ちた物が当たる（12-07）

            // 引き出しは、コンロの左に 2 つ・右に 1 つ。コンロの真下は、引き出しと同じ大きさのコンロの前の板（つまみ。KitchenStoveBuilder）。
            // 12-21：ビルトインのコンロにしたとき、引き出しの前に板を貼ると不自然だったので、本物のように区切りをコンロにそろえた
            float stoveLeft = KitchenLayout.StoveX, stoveRight = KitchenLayout.StoveX + KitchenLayout.StoveWidth;
            int number = 0;
            void Row(float from, float to, int count)
            {
                float drawerWidth = (to - from - DrawerGap * (count + 1)) / count;
                for (int i = 0; i < count; i++)
                {
                    number++;
                    float centerX = from + DrawerGap + drawerWidth / 2 + i * (drawerWidth + DrawerGap);
                    RoundedBox(parent, $"Drawer{number}", new Vector3(centerX, DrawerCenterY, DrawerCenterZ), new Vector3(drawerWidth, DrawerThickness, DrawerHeight), 2,
                        KitchenMaterials.CabinetWhite);
                }
            }
            Row(left, stoveLeft, 2);                     // コンロの前の板（stoveLeft〜stoveRight）とのあいだも DrawerGap あく
            Row(stoveRight, left + counterWidth, 1);
        }

        // 引き出しの大きさ（mm）。コンロの前の板（KitchenStoveBuilder）も同じ大きさ・同じ面にそろえる
        public const float DrawerGap = 4, DrawerHeight = 150, DrawerThickness = 18, DrawerCenterY = 10;
        public const float DrawerCenterZ = -CounterThickness - DrawerGap - DrawerHeight / 2;
        public const float DrawerFrontY = DrawerCenterY - DrawerThickness / 2; // 引き出しの前の面

        /// <summary>奥の壁：天板から 620 mm まで白いタイル、その上はペンキの壁</summary>
        static void BuildWall(Transform parent, float w, float d)
        {
            float tileHeight = KitchenLayout.BackHeight;
            float wallWidth = w + WallExtension * 2;
            // 当たり判定あり（2026-12-07 ユーザー「壁にも当たり判定ほしい」。こぼれた野菜・はなしたフライパンが、壁をすりぬけない）
            RoundedBox(parent, "WallTiles", new Vector3(w / 2, d + 8, tileHeight / 2), new Vector3(wallWidth, 16, tileHeight), 0,
                KitchenMaterials.WallTiles, collider: true);
            RoundedBox(parent, "WallPaint", new Vector3(w / 2, d + 10, tileHeight + (WallHeight - tileHeight) / 2),
                new Vector3(wallWidth, 20, WallHeight - tileHeight), 0, KitchenMaterials.WallPaint, collider: true);
        }
    }
}
