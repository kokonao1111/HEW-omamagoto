using System.Collections;
using NUnit.Framework;
using Omamagoto.Events;
using Omamagoto.Kitchen;
using Omamagoto.Testing;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omamagoto.Tests
{
    /// <summary>
    /// まな板の上の野菜（本番のモデル）を、切ると二つに割れて、フライパンへ入れられる。
    /// モデルの代わりに、箱で作った「丸ごと」と「二つに切った版」（半分 2 つが左右に立ち、切り口が +Z）を使う
    /// </summary>
    public class BoardVegetableTests
    {
        GameObject routerObject;
        GameObject panObject;
        GameObject panFloor;
        GameObject[] templates;
        BoardVegetableView view;
        LocalEventSender sender;

        static float BoardTop => KitchenLayout.BoardCenter.y;

        [SetUp]
        public void SetUp()
        {
            routerObject = new GameObject("Router");
            var router = routerObject.AddComponent<EventRouter>();
            sender = new LocalEventSender("test", router);

            // フライパンの代わり：当たり判定のある、平らな板
            panFloor = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panFloor.transform.localScale = new Vector3(0.3f, 0.02f, 0.3f);
            panFloor.transform.position = KitchenLayout.PanBottomCenter + Vector3.up * (0.003f - 0.01f);
            panObject = new GameObject("Pan");
            panObject.SetActive(false);
            panObject.transform.position = KitchenLayout.PanBottomCenter;
            var pan = panObject.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            panObject.SetActive(true);

            var models = new[]
            {
                new BoardVegetableView.VegetableModels { item = "pepper", whole = Whole(0.08f, 0.1f), halves = Halves(0.08f, 0.1f), lieDown = false },
                new BoardVegetableView.VegetableModels { item = "carrot", whole = Whole(0.04f, 0.18f), halves = Halves(0.04f, 0.18f), lieDown = true },
            };
            templates = new[] { models[0].whole, models[0].halves, models[1].whole, models[1].halves };

            var viewObject = new GameObject("BoardVegetable");
            viewObject.SetActive(false);
            view = viewObject.AddComponent<BoardVegetableView>();
            TestFields.Set(view, "router", router);
            TestFields.Set(view, "pan", pan);
            TestFields.Set(view, "models", models);
            TestFields.Set(view, "modelScale", 1f);
            viewObject.SetActive(true);
        }

        [UnityTest]
        public IEnumerator SharedFrameReplacesTheInitialBoardVegetable()
        {
            yield return null;
            Assert.AreEqual(1, view.Root.childCount);
            var camera = new LocalEventSender("server", routerObject.GetComponent<EventRouter>());
            camera.Items("table", new SeenItem { Item = "pepper", TrackId = 3, X = 440, Y = 120 });
            yield return null;
            Assert.IsNull(view.Item);
            Assert.AreEqual(0, view.Root.childCount);
            sender.Reset();
            yield return null;
            Assert.AreEqual(0, view.Root.childCount);
        }

        [TearDown]
        public void TearDown()
        {
            sender.Reset();
            Object.Destroy(view.gameObject);
            Object.Destroy(panObject);
            Object.Destroy(panFloor);
            foreach (var template in templates) Object.Destroy(template);
            Object.Destroy(routerObject);
        }

        /// <summary>丸ごと：横 width・高さ height の、立った箱（底の真ん中が原点）</summary>
        static GameObject Whole(float width, float height)
        {
            var root = new GameObject("WholeTemplate");
            var box = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(box.GetComponent<Collider>());
            box.transform.SetParent(root.transform, false);
            box.transform.localScale = new Vector3(width, height, width);
            box.transform.localPosition = new Vector3(0, height / 2, 0);
            root.SetActive(false);
            return root;
        }

        /// <summary>二つに切った版：厚さ width/2 の半分が 2 つ、左右に立って並ぶ（1 つしか子のない入れ物の下）</summary>
        static GameObject Halves(float width, float height)
        {
            var root = new GameObject("HalvesTemplate");
            var holder = new GameObject("Cut").transform;
            holder.SetParent(root.transform, false);
            foreach (float side in new[] { 1f, -1f })
            {
                var half = GameObject.CreatePrimitive(PrimitiveType.Cube);
                Object.Destroy(half.GetComponent<Collider>());
                half.name = side > 0 ? "LeftHalf" : "RightHalf";
                half.transform.SetParent(holder, false);
                half.transform.localScale = new Vector3(width, height, width / 2);
                half.transform.localPosition = new Vector3(side * width * 0.6f, height / 2, 0);
            }
            root.SetActive(false);
            return root;
        }

        static Bounds BoundsOf(Transform shape)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        [UnityTest]
        public IEnumerator はじめは_丸ごとがまな板の真ん中にのっている()
        {
            yield return null;
            Assert.AreEqual("pepper", view.Item);
            Assert.IsFalse(view.IsCut);
            Bounds bounds = BoundsOf(view.Root);
            Assert.AreEqual(BoardTop, bounds.min.y, 0.001f, "まな板の上にのっていない");
            Assert.Less(Vector2.Distance(new Vector2(bounds.center.x, bounds.center.z),
                new Vector2(KitchenLayout.BoardCenter.x, KitchenLayout.BoardCenter.z)), 0.002f, "まな板の真ん中にない");
        }

        [UnityTest]
        public IEnumerator cutで二つに割れて_切り口を上にして手前と奥に開く()
        {
            yield return null;
            sender.Cut(2);
            yield return null;
            Assert.IsTrue(view.IsCut);
            Assert.AreEqual(2, view.Halves.Count);

            // 開き終わるまで待つ（秒数で待つと、全部のテストを流したときの最初の重いフレームで、開き終わる前に測ってしまった）
            yield return Wait.Until(() => !view.IsOpening, 5, "開き終わらない");
            Bounds front = BoundsOf(view.Halves[0]), back = BoundsOf(view.Halves[1]);
            foreach (var half in new[] { front, back })
            {
                Assert.AreEqual(BoardTop, half.min.y, 0.001f, "半分がまな板の上に寝ていない");
                Assert.AreEqual(0.04f, half.size.y, 0.001f, "切り口が上を向いていない（寝た半分の高さは、厚さ 4 cm のはず）");
                Assert.AreEqual(0.1f, half.size.x, 0.001f, "長さが左右（X）にそろっていない");
            }
            Assert.Greater(Mathf.Abs(front.center.z - back.center.z), 0.08f, "手前と奥に開いていない");
            Assert.LessOrEqual(Mathf.Max(front.max.z, back.max.z) - Mathf.Min(front.min.z, back.min.z), 0.08f * 2 + 0.03f, "開きすぎ");
        }

        [UnityTest]
        public IEnumerator addで半分がフライパンへ飛んで_底にのる()
        {
            // このテストだけ、ピーマンを 0.6 倍（横 48 mm。本番のピーマンは横 43 mm くらい）にして、reset で出し直す。
            // 横 80 mm のままだと、半分 2 つを並べると 168 mm になり、フライパンの平らな底（直径 130 mm）に入らない。
            // 12-07 にフライパンのかべの当たり判定（真ん中から 70 mm より外）を付けてから、半分がかべに乗り上げてかたむき、
            // もう片方がその上にのって、底にのらなかった（本物でも、大きすぎる物はかべに寄りかかるので、物理の動きは正しい）
            yield return null;
            TestFields.Set(view, "modelScale", 0.6f);
            sender.Reset();
            yield return null;
            sender.Cut(2);
            yield return Wait.RealSeconds(0.5f);
            var halves = new[] { view.Halves[0], view.Halves[1] };
            sender.AddToPan(2);
            yield return null;
            Assert.AreEqual(0, view.Halves.Count, "まな板に半分が残っている");

            float panFloorTop = KitchenLayout.PanBottomCenter.y + 0.003f;
            yield return Wait.RealSeconds(2.5f); // 飛んで、落ちて、止まるまで
            foreach (var half in halves)
            {
                Vector3 p = half.position;
                float horizontal = new Vector2(p.x - KitchenLayout.PanBottomCenter.x, p.z - KitchenLayout.PanBottomCenter.z).magnitude;
                float bottom = BoundsOf(half).min.y;
                string where = $"{half.name}：真ん中から {horizontal * 1000:F0} mm、底の高さ {bottom * 1000:F1} mm（フライパンの底は {panFloorTop * 1000:F1} mm）";
                Assert.Less(horizontal, 0.1f, $"フライパンの上にない：{where}");
                Assert.AreEqual(panFloorTop, bottom, 0.003f, $"フライパンの底にのっていない：{where}");
            }
        }

        [UnityTest]
        public IEnumerator 見えなくなると少しして丸ごとが消え_一瞬なら残り_また見えると出る()
        {
            // 12-15：まな板からコンロのほうへ動かしても残っていて、コンロのカメラの物と 2 つになった
            sender.CarrotPosition(0.5f, 0.5f, 0);
            yield return null;
            Assert.AreEqual("carrot", view.Item);
            Assert.Greater(view.Root.childCount, 0, "にんじんが出ていない");

            // 一瞬かくれる（手でかくれた）だけなら、消えない
            sender.CarrotHidden();
            yield return Wait.RealSeconds(0.1f);
            sender.CarrotPosition(0.5f, 0.5f, 0);
            yield return Wait.RealSeconds(0.5f);
            Assert.Greater(view.Root.childCount, 0, "一瞬かくれただけで消えた");

            // 見えなくなったまま → 消える
            sender.CarrotHidden();
            yield return Wait.Until(() => view.Root.childCount == 0, 2, "見えなくなっても、まな板に残っている");

            // また見える → 出る
            sender.CarrotPosition(0.3f, 0.5f, 0);
            yield return null;
            Assert.Greater(view.Root.childCount, 0, "また見えたのに出ない");
        }

        [UnityTest]
        public IEnumerator コンロのカメラが動いていれば_addでは飛ばさず_まな板の物を消すだけ()
        {
            // 12-15：コンロの上の物はコンロのカメラ（StoveItemsView）が出すので、飛ばすと同じ野菜が 2 つになった
            var router = routerObject.GetComponent<EventRouter>();
            var stoveObject = new GameObject("StoveItems");
            stoveObject.SetActive(false);
            var stove = stoveObject.AddComponent<StoveItemsView>();
            TestFields.Set(stove, "router", router);
            stoveObject.SetActive(true);
            var camera = new LocalEventSender("server", router); // 本物のカメラの items は、サーバーを通る
            try
            {
                yield return null;
                camera.Items("stove", new SeenItem { Item = "pepper", X = 0.5f, Y = 0.5f });
                yield return null;
                Assert.IsTrue(stove.CameraWatchingStove, "コンロのカメラが動いていることになっていない");

                sender.AddToPan(1);
                yield return null;
                Assert.AreEqual(0, view.Root.childCount, "まな板の丸ごとが残っている");
                Assert.IsNull(GameObject.Find("pepper whole"), "フライパンへ飛ばした");
            }
            finally
            {
                Object.Destroy(stoveObject);
            }
        }

        [UnityTest]
        public IEnumerator positionでほかの野菜がのると入れかわり_フライパンの中は残る_resetで全部もどる()
        {
            yield return null;
            sender.AddToPan(1); // 丸ごとのピーマンをフライパンへ
            yield return Wait.RealSeconds(1.5f);

            sender.VegetablePosition("carrot", 0.5f, 0.5f, 0);
            yield return null;
            Assert.AreEqual("carrot", view.Item);
            Bounds carrot = BoundsOf(view.Root);
            Assert.AreEqual(0.18f, carrot.size.x, 0.002f, "長い野菜が横に寝ていない");
            Assert.AreEqual(BoardTop, carrot.min.y, 0.001f);
            Assert.AreEqual(2, view.transform.childCount, "フライパンへ行ったピーマンが消えた（まな板の入れ物 ＋ ピーマン の 2 つのはず）");

            sender.Reset();
            yield return null;
            yield return null; // Destroy はフレームの終わり
            Assert.AreEqual(1, view.transform.childCount, "リセットで、フライパンへ行った物が消えない");
            Assert.IsFalse(view.IsCut);
            Assert.AreEqual(1, view.Root.childCount, "リセットで丸ごとに戻らない");
        }

        // ---------------- 包丁を当てた向きで切る（2026-12-01） ----------------

        /// <summary>包丁を、まな板の真ん中の野菜に当てる。vertical なら縦（刃が奥行きの向き）、でなければ横</summary>
        void PutKnife(bool vertical, float u = 0.5f)
        {
            if (vertical) sender.KnifePosition(u, 0.9f, u, 0.1f);
            else sender.KnifePosition(0.1f, 0.5f, 0.9f, 0.5f);
        }

        /// <summary>別スレッドで切り終わるまで待つ</summary>
        IEnumerator WaitSliced()
        {
            yield return Wait.Until(() => view.IsCut && !view.IsSlicing && view.Halves.Count == 2, 5, "切り終わらない");
            yield return Wait.Until(() => !view.IsOpening, 5, "離れ終わらない");
        }

        [UnityTest]
        public IEnumerator 包丁を縦に当てて振り下ろすと_縦に切れて左右に離れる()
        {
            yield return null;
            PutKnife(vertical: true);
            sender.Swing();
            yield return WaitSliced();

            Assert.IsTrue(view.LastCutWasFree, "その場でメッシュを切っていない（ピーマンは切れるはず）");
            Bounds a = BoundsOf(view.Halves[0]), b = BoundsOf(view.Halves[1]);
            Assert.Greater(Mathf.Abs(a.center.x - b.center.x), 0.03f, "左右に分かれていない（縦に切ったら、左と右になるはず）");
            Assert.Less(Mathf.Abs(a.center.z - b.center.z), 0.005f, "手前と奥にずれている");
            Assert.AreEqual(BoardTop, Mathf.Min(a.min.y, b.min.y), 0.002f, "まな板の上にない");
        }

        [UnityTest]
        public IEnumerator 包丁を横に当てて振り下ろすと_横に切れて手前と奥に離れる()
        {
            yield return null;
            PutKnife(vertical: false);
            sender.Swing();
            yield return WaitSliced();

            Assert.IsTrue(view.LastCutWasFree);
            Bounds a = BoundsOf(view.Halves[0]), b = BoundsOf(view.Halves[1]);
            Assert.Greater(Mathf.Abs(a.center.z - b.center.z), 0.03f, "手前と奥に分かれていない");
            Assert.Less(Mathf.Abs(a.center.x - b.center.x), 0.005f, "左右にずれている");
        }

        [UnityTest]
        public IEnumerator 縦に切ったあと_横に切ると_かけらが4つになる()
        {
            yield return null;
            PutKnife(vertical: true);
            sender.Swing();
            yield return WaitSliced();

            PutKnife(vertical: false);
            sender.Swing();
            yield return Wait.Until(() => !view.IsSlicing && view.Halves.Count == 4, 5, "2 回目に切れない（かけらが 4 つにならない）");
            yield return Wait.RealSeconds(0.6f);
            foreach (var piece in view.Halves)
            {
                Assert.AreEqual(BoardTop, BoundsOf(piece).min.y, 0.003f, $"{piece.name} がまな板の上にない");
            }

            // フライパンへ入れると、4 つとも飛んでいく
            sender.AddToPan(4);
            yield return null;
            Assert.AreEqual(0, view.Halves.Count, "まな板にかけらが残っている");
        }

        [UnityTest]
        public IEnumerator 縦に切ったあと_真ん中をななめに切っても_両方のかけらが切れる()
        {
            yield return null;
            PutKnife(vertical: true);
            sender.Swing();
            yield return WaitSliced();

            // 最初の野菜の真ん中を通るななめの線（離れた半分の真ん中は通らないが、当たっていれば切れる）
            sender.KnifePosition(0.3f, 0.8f, 0.7f, 0.2f);
            sender.Swing();
            yield return Wait.Until(() => !view.IsSlicing && view.Halves.Count == 4, 5, "ななめに切れない（かけらが 4 つにならない）");
        }

        [UnityTest]
        public IEnumerator 振り下ろしで切ったあとにおもちゃが割れたcutが来ても_もう一度は切らない()
        {
            yield return null;
            PutKnife(vertical: true);
            sender.Swing();
            yield return WaitSliced();
            sender.Cut(2); // おもちゃが本当に割れた（カメラがかけらを 2 つ見た）。同じ 1 回なので切らない
            yield return Wait.RealSeconds(0.5f);
            Assert.IsFalse(view.IsSlicing, "同じ 1 回なのに、また切りはじめた");
            Assert.AreEqual(2, view.Halves.Count, "同じ 1 回なのに、かけらがふえた");
        }

        [UnityTest]
        public IEnumerator 包丁が野菜に当たっていなければ_振り下ろしても切れない()
        {
            yield return null;
            PutKnife(vertical: true, u: 0.02f); // まな板の左のはし（野菜は真ん中で、横 8 cm）
            sender.Swing();
            yield return Wait.RealSeconds(0.3f);
            Assert.IsFalse(view.IsCut, "当たっていないのに切れた");
        }

        [UnityTest]
        public IEnumerator 包丁を当ててからcutが来ても_当てた向きで切れる()
        {
            yield return null;
            PutKnife(vertical: true);
            sender.Cut(2); // カメラの「ピースが増えた」
            yield return WaitSliced();
            Assert.IsNotNull(view.LastCutDirection);
            Assert.Greater(Mathf.Abs(view.LastCutDirection.Value.z), 0.9f, "刃の向き（奥行き）で切っていない");
        }

        [UnityTest]
        public IEnumerator その場で切らない野菜は_二つに切った版を刃の向きに回して割る()
        {
            TestFields.Set(view, "freeCutItems", new string[0]);
            yield return null;
            PutKnife(vertical: true);
            sender.Swing();
            yield return null;
            Assert.IsTrue(view.IsCut);
            Assert.IsFalse(view.LastCutWasFree);
            yield return Wait.RealSeconds(0.6f);
            // 二つに切った版は、入れ物の X が割れ目の向き。縦に当てたので、割れ目が奥行き（Z）の向きになり、半分は左右に開く
            Bounds a = BoundsOf(view.Halves[0]), b = BoundsOf(view.Halves[1]);
            Assert.Greater(Mathf.Abs(a.center.x - b.center.x), 0.08f, "刃の向きに回して割っていない（左右に開くはず）");
        }
    }
}
