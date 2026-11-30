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

            yield return Wait.RealSeconds(0.6f); // 開き終わるまで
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
    }
}
