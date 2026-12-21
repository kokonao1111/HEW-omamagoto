using System.Collections;
using NUnit.Framework;
using Newtonsoft.Json;
using Omamagoto.Events;
using Omamagoto.Kitchen;
using Omamagoto.Testing;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omamagoto.Tests
{
    /// <summary>カメラで見た物（items）をコンロの上に出す</summary>
    public class StoveItemsTests
    {
        GameObject routerObject;
        StoveItemsView view;
        LocalEventSender sender;

        [SetUp]
        public void SetUp()
        {
            routerObject = new GameObject("Router");
            var router = routerObject.AddComponent<EventRouter>();
            sender = new LocalEventSender("test", router);

            var viewObject = new GameObject("StoveItems");
            viewObject.SetActive(false); // 欄に値を入れてから動かす
            view = viewObject.AddComponent<StoveItemsView>();
            TestFields.Set(view, "router", router);
            viewObject.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(view.gameObject);
            Object.Destroy(routerObject);
        }

        [UnityTest]
        public IEnumerator PanTiltFollowsSensorWithAndWithoutCamera()
        {
            var router = routerObject.GetComponent<EventRouter>();
            var camera = new LocalEventSender("server", router);
            var obj = new GameObject("Pan");
            obj.SetActive(false);
            obj.transform.position = KitchenLayout.PanRestBottomCenter;
            var pan = obj.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            obj.SetActive(true);
            void Tilt(int tilt, int pitch, int roll)
            {
                string json = $"{{\"event\":\"tilt\",\"tilt\":{tilt},\"pitch\":{pitch},\"roll\":{roll}}}";
                router.Receive(JsonConvert.DeserializeObject<ScreenEvent>(json));
            }
            try
            {
                // カメラがなくても、前に傾けると奥のふちが下がる。
                for (int i = 0; i < 20; i++)
                {
                    Tilt(30, 30, 0);
                    yield return new WaitForFixedUpdate();
                }
                yield return null;
                Assert.AreEqual(30, Vector3.Angle(Vector3.up, obj.transform.up), 1);
                Assert.Greater(obj.transform.up.z, 0.48f);
                Assert.Greater(obj.transform.position.y, pan.RestPosition.y + 0.03f);

                // カメラが位置を更新し続けても、左右の傾きと中の野菜はパンに追従する。
                var center = new SeenItem { Item = "pan", X = 0.75f, Y = 0.52f };
                var pepper = new SeenItem { Item = "pepper", X = 0.75f, Y = 0.52f, TrackId = 1, InPan = true };
                for (int i = 0; i < 28; i++)
                {
                    camera.Items("stove", center, pepper);
                    Tilt(35, 0, -35);
                    yield return new WaitForFixedUpdate();
                    yield return null;
                }
                Assert.Greater(obj.transform.position.x, pan.RestPosition.x + 0.02f);
                Assert.AreEqual(-Mathf.Sin(35 * Mathf.Deg2Rad), obj.transform.up.x, 0.02f);
                var vegetable = view.Visible("pepper")[0];
                Assert.Less(Vector3.Angle(vegetable.up, obj.transform.up), 1);
                AssertInsidePan(vegetable, obj.transform);

                // 同じ位置のままゼロ合わせ、続いて斜めに傾ける。
                for (int i = 0; i < 20; i++)
                {
                    camera.Items("stove", center, pepper);
                    Tilt(0, 0, 0);
                    yield return new WaitForFixedUpdate();
                }
                yield return null;
                Assert.Less(Quaternion.Angle(obj.transform.rotation, pan.RestRotation), 1);
                Assert.Greater(obj.transform.position.x, pan.RestPosition.x + 0.02f);
                for (int i = 0; i < 22; i++)
                {
                    Tilt(45, -30, 30);
                    yield return new WaitForFixedUpdate();
                }
                yield return null;
                Assert.AreEqual(0.5f, obj.transform.up.x, 0.02f);
                Assert.AreEqual(-0.5f, obj.transform.up.z, 0.02f);
                yield return new WaitForSeconds(1.1f);
                Assert.Less(Quaternion.Angle(obj.transform.rotation, pan.RestRotation), 1);
            }
            finally { Object.Destroy(obj); }
        }

        [UnityTest]
        public IEnumerator PanTiltRespectsMouseLimitAndReset()
        {
            var router = routerObject.GetComponent<EventRouter>();
            var obj = new GameObject("Pan");
            obj.SetActive(false);
            obj.transform.position = KitchenLayout.PanRestBottomCenter;
            var pan = obj.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            obj.SetActive(true);
            var tilt = new ScreenEvent { Type = EventNames.Tilt, Tilt = 90, Pitch = 0, Roll = 90 };
            try
            {
                for (int i = 0; i < 22; i++)
                {
                    router.Receive(tilt);
                    yield return new WaitForFixedUpdate();
                }
                yield return null;
                Assert.AreEqual(75, Vector3.Angle(obj.transform.up, Vector3.up), 1);
                sender.Reset();
                yield return new WaitForFixedUpdate();
                yield return null;
                Assert.Less(Quaternion.Angle(obj.transform.rotation, pan.RestRotation), 1);
                for (int i = 0; i < 20; i++)
                {
                    pan.Hold(pan.RestPosition + Vector3.up * 0.1f, pan.RestRotation);
                    router.Receive(tilt);
                    yield return new WaitForFixedUpdate();
                }
                Assert.IsTrue(pan.IsHeld);
                Assert.Less(Quaternion.Angle(obj.transform.rotation, pan.RestRotation), 1);
            }
            finally { Object.Destroy(obj); }
        }

        [UnityTest]
        public IEnumerator SharedIdMovesFromBoardToPanWithoutDuplicating()
        {
            var camera = new LocalEventSender("server", routerObject.GetComponent<EventRouter>());
            var a = new SeenItem { Item = "eggplant", TrackId = 7, X = 440, Y = 120 };
            var b = new SeenItem { Item = "eggplant", TrackId = 9, X = 550, Y = 120 };
            camera.Items("table", a, b);
            yield return null;
            Assert.AreEqual(2, view.VisibleCount);
            var first = view.Visible("eggplant")[0];
            Assert.AreEqual(0.44f, first.position.x, 0.002f);
            a.X = 775;
            a.InPan = true;
            camera.Items("table", b, a, new SeenItem { Item = "pan", X = 775, Y = 128 });
            yield return null;
            Assert.AreEqual(2, view.VisibleCount);
            camera.Items("table", a);
            yield return null;
            Assert.AreEqual(1, view.VisibleCount);
            Assert.AreSame(first, view.Visible("eggplant")[0]);
            Assert.AreEqual(0.775f, first.position.x, 0.002f);
            camera.Items("table");
            yield return null;
            Assert.AreEqual(0, view.VisibleCount);
        }

        [UnityTest]
        public IEnumerator TrackedVegetablesFollowMovingPanAndKeepIdentity()
        {
            // 中心間隔 46 mm に収まる大きさにして、接触補正を受けないときの追従を測る。
            TestFields.Set(view, "itemScale", 0.6f);
            var router = routerObject.GetComponent<EventRouter>();
            var camera = new LocalEventSender("server", router);
            var obj = new GameObject("Pan");
            obj.SetActive(false);
            obj.transform.position = KitchenLayout.PanRestBottomCenter;
            var pan = obj.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            obj.SetActive(true);
            try
            {
                var center = new SeenItem { Item = "pan", X = 0.5f, Y = 0.52f };
                var a = new SeenItem { Item = "pepper", X = 0.4f, Y = 0.52f, TrackId = 1, InPan = true };
                var b = new SeenItem { Item = "pepper", X = 0.6f, Y = 0.52f, TrackId = 2, InPan = true };
                camera.Items("stove", center, a, b);
                yield return null;
                Assert.AreEqual(2, view.VisibleCount);
                var left = view.Visible("pepper")[0];
                var right = view.Visible("pepper")[1];
                float x0 = pan.transform.position.x;
                for (int i = 0; i < 15; i++)
                {
                    center.X = 0.8f;
                    a.X = 0.7f;
                    b.X = 0.9f;
                    camera.Items("stove", b, center, a);
                    yield return new WaitForFixedUpdate();
                    yield return null;
                    Assert.AreEqual(-0.023f, left.position.x - pan.transform.position.x, 0.002f);
                    Assert.AreEqual(0.023f, right.position.x - pan.transform.position.x, 0.002f);
                }
                Assert.Greater(pan.transform.position.x, x0 + 0.005f);
                camera.Items("stove", center, b);
                yield return null;
                Assert.AreEqual(1, view.VisibleCount);
                Assert.AreSame(right, view.Visible("pepper")[0]);
                camera.Items("stove");
                yield return null;
                Assert.AreEqual(0, view.VisibleCount);
            }
            finally { Object.Destroy(obj); }
        }

        static void AssertInsidePan(Transform shape, Transform pan)
        {
            var box = shape.GetComponent<BoxCollider>();
            foreach (int x in new[] { -1, 1 })
            foreach (int z in new[] { -1, 1 })
            {
                Vector3 corner = box.center + Vector3.Scale(box.size, new Vector3(x, -1, z)) * 0.5f;
                Vector3 offset = pan.InverseTransformPoint(shape.TransformPoint(corner));
                Assert.GreaterOrEqual(offset.y, 0.00349f, "底を抜けている");
                Assert.LessOrEqual(new Vector2(offset.x, offset.z).magnitude, 0.0671f, "角が壁を抜けている");
            }
        }

        [UnityTest]
        public IEnumerator TrackedEggplantTurnsAtRimAndSeparatesFromOnion()
        {
            var router = routerObject.GetComponent<EventRouter>();
            var camera = new LocalEventSender("server", router);
            var obj = new GameObject("Pan");
            obj.SetActive(false);
            obj.transform.position = KitchenLayout.PanRestBottomCenter;
            var pan = obj.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            obj.SetActive(true);
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.SetActive(false);
            var round = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            round.SetActive(false);
            round.transform.localScale = new Vector3(0.1f, 0.11f, 0.1f);
            model.transform.localScale = new Vector3(0.064f, 0.2f, 0.064f);
            TestFields.Set(view, "models", new[] {
                new StoveItemsView.ItemModel { item = "onion", model = round },
                new StoveItemsView.ItemModel { item = "eggplant", model = model, lieDown = true }
            });

            try
            {
                var center = new SeenItem { Item = "pan", X = 0.5f, Y = 0.52f };
                var egg = new SeenItem { Item = "eggplant", X = 0.2f, Y = 0.52f, TrackId = 1, InPan = true };
                var onion = new SeenItem { Item = "onion", X = 0.5f, Y = 0.52f, TrackId = 2, InPan = true };
                float until = Time.time + 0.45f;
                do
                {
                    camera.Items("stove", center, egg);
                    yield return null;
                    AssertInsidePan(view.Visible("eggplant")[0], obj.transform);
                } while (Time.time < until);
                Transform a = view.Visible("eggplant")[0];
                Assert.Greater(Mathf.Abs(a.right.z), 0.95f, "縁に沿って回っていない");
                Assert.Less(a.position.x - obj.transform.position.x, -0.02f, "中央に戻しすぎ");

                // 同じ場所を検出しても両方を底に並べ、検出順が入れ替わっても重ねない。
                egg.X = center.X;
                for (int i = 0; i < 20; ++i)
                {
                    if (i % 2 == 0) camera.Items("stove", center, egg, onion);
                    else camera.Items("stove", center, onion, egg);
                    yield return null;
                    Transform b = view.Visible("onion")[0];
                    AssertInsidePan(a, obj.transform);
                    AssertInsidePan(b, obj.transform);
                    Assert.AreEqual(obj.transform.position.y + 0.0035f, a.position.y, 0.0001f);
                    Assert.AreEqual(a.position.y, b.position.y, 0.0001f);
                    Assert.IsFalse(Physics.ComputePenetration(a.GetComponent<BoxCollider>(), a.position, a.rotation,
                        b.GetComponent<BoxCollider>(), b.position, b.rotation, out _, out _));
                }
                egg.InPan = false;
                egg.X = 0.05f;
                camera.Items("stove", center, egg);
                yield return null;
                Assert.Greater(Vector3.Distance(a.position, obj.transform.position), 0.09f);
                egg.InPan = true;
                egg.X = center.X;
                camera.Items("stove", center, egg);
                yield return null;
                Assert.AreEqual(obj.transform.position.x, a.position.x, 0.0001f);
            }
            finally
            {
                Object.Destroy(model);
                Object.Destroy(round);
                Object.Destroy(obj);
            }
        }

        [UnityTest]
        public IEnumerator itemsで_ピーマンとブロッコリーがコンロの上の位置に出る()
        {
            sender.Items("stove",
                new SeenItem { Item = "pepper", X = 0.1f, Y = 0.1f },
                new SeenItem { Item = "broccoli", X = 0.9f, Y = 0.1f },
                new SeenItem { Item = "broccoli", X = 0.6f, Y = 0.95f });
            yield return null;

            Assert.AreEqual(3, view.VisibleCount);
            Vector3 expected = KitchenLayout.StoveAreaToWorld(0.1f, 0.1f);
            Assert.Less(Vector3.Distance(view.Visible("pepper")[0].position, expected), 0.002f, "ピーマンがコンロの上の位置にない");
            Assert.AreEqual(2, view.Visible("broccoli").Count);
        }

        [UnityTest]
        public IEnumerator itemsの向きrotで_上から見た向きが回る_向きが来なければそのまま()
        {
            // 12-15：カメラの角度は左回り（台の x 右 → y 奥）、Unity の Y 回転は右回り。rot 90 → Y −90
            // 回転は秒単位で補間する。高速なバッチ実行では 30 フレームでも 0.02 秒に満たない。
            for (float elapsed = 0; elapsed < 0.6f; elapsed += Time.deltaTime)
            {
                sender.Items("microwave_front", new SeenItem { Item = "carrot", X = 0.5f, Y = 0.5f, Rotation = 90 });
                yield return null;
            }
            Transform carrot = view.Visible("carrot")[0];
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(carrot.eulerAngles.y, -90)), 3f, $"向きが合っていない（{carrot.eulerAngles.y}）");

            // 向きが届かない（丸い物・葉っぱが見えない）ときは、今の向きのまま
            for (int i = 0; i < 10; i++)
            {
                sender.Items("microwave_front", new SeenItem { Item = "carrot", X = 0.5f, Y = 0.5f });
                yield return null;
            }
            Assert.Less(Mathf.Abs(Mathf.DeltaAngle(carrot.eulerAngles.y, -90)), 3f, "向きが届かないのに回った");
        }

        [UnityTest]
        public IEnumerator コンロのカメラがフライパンを見ていなければ_フライパンなしで五徳の上にのる_カメラが止まるとある()
        {
            // 12-15 ユーザー「フライパンを置いていないのにフライパンがある」。本物のカメラの items（サーバーを通る）だけで決める
            var camera = new LocalEventSender("server", routerObject.GetComponent<EventRouter>());
            float panU = KitchenLayout.BurnerX / KitchenLayout.StoveWidth;
            float centerV = (KitchenLayout.StoveY + KitchenLayout.StoveDepth / 2) / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
            var pepper = new SeenItem { Item = "pepper", X = panU, Y = centerV };

            camera.Items("stove", new SeenItem { Item = StoveItemsView.PanItem, X = panU, Y = centerV }, pepper);
            yield return null;
            Assert.IsTrue(KitchenLayout.PanPresent, "フライパンが見えているのに、ないことになった");
            Assert.AreEqual(1, view.VisibleCount, "フライパンを野菜として出した");

            // フライパンが見えなくなって、しばらくたつ → ない。フライパンの所の物は五徳の上にのる
            float trivetTop = KitchenLayout.ToWorld(0, 0, KitchenLayout.TrivetTopZ).y;
            Transform shape = view.Visible("pepper")[0];
            bool onTrivet = false;
            for (float waited = 0; waited < 6f && !onTrivet; waited += Time.deltaTime) // フライパンは 3 秒見えないと消える
            {
                camera.Items("stove", pepper);
                yield return null;
                onTrivet = !KitchenLayout.PanPresent && Mathf.Abs(shape.position.y - trivetTop) < 0.001f;
            }
            Assert.IsTrue(onTrivet, $"フライパンなしで五徳の上にのらない（ある：{KitchenLayout.PanPresent}、高さ {shape.position.y}、五徳 {trivetTop}）");

            // マウスのテストの items では変わらない
            sender.Items("stove", pepper);
            yield return null;
            Assert.IsFalse(KitchenLayout.PanPresent, "マウスの items でフライパンが出た");

            // カメラが止まる → ある（カメラなし・マウスのテストのとき）
            yield return Wait.Until(() => KitchenLayout.PanPresent, 3, "カメラが止まっても、フライパンがないまま");
        }

        [UnityTest]
        public IEnumerator カメラの物は_一瞬一覧から消えても残り_しばらく消えたままならかくれる()
        {
            // 12-15：にんじんが 0.1〜1 秒消えるたびに、出し直してカクカクした
            var camera = new LocalEventSender("server", routerObject.GetComponent<EventRouter>());
            var pepper = new SeenItem { Item = "pepper", X = 0.2f, Y = 0.1f };
            camera.Items("stove", pepper);
            yield return null;
            Transform shape = view.Visible("pepper")[0];

            camera.Items("stove"); // 一瞬見えない
            yield return null;
            Assert.IsTrue(shape.gameObject.activeSelf, "一瞬見えないだけで消えた");
            camera.Items("stove", pepper);
            yield return null;
            Assert.AreEqual(1, view.VisibleCount, "出し直して 2 つになった");
            Assert.AreSame(shape, view.Visible("pepper")[0], "同じ物でなく、出し直した");

            // 見えないまま 0.5 秒より長く → かくれる
            bool hidden = false;
            for (float waited = 0; waited < 2f && !hidden; waited += Time.deltaTime)
            {
                camera.Items("stove");
                yield return null;
                hidden = view.VisibleCount == 0;
            }
            Assert.IsTrue(hidden, "見えなくなっても消えない");
        }

        [UnityTest]
        public IEnumerator カメラの物は_フライパンの中でも物理にならず_カメラの位置にいて焼ける()
        {
            // 12-15：物理になると、カメラの位置を 15 mm 動くまで追わず、フライパンの当たり判定に押されてはじかれた
            var router = routerObject.GetComponent<EventRouter>();
            var panObject = new GameObject("Pan");
            panObject.SetActive(false);
            panObject.transform.position = KitchenLayout.PanBottomCenter;
            var pan = panObject.AddComponent<PanView>();
            TestFields.Set(pan, "router", router);
            panObject.SetActive(true);
            var camera = new LocalEventSender("server", router);
            try
            {
                float panU = KitchenLayout.BurnerX / KitchenLayout.StoveWidth;
                float centerV = (KitchenLayout.StoveY + KitchenLayout.StoveDepth / 2) / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
                float offV = centerV + 0.03f / ((KitchenLayout.StoveY + KitchenLayout.StoveDepth) / 1000f); // まん中から奥へ 30 mm
                var seenPan = new SeenItem { Item = StoveItemsView.PanItem, X = panU, Y = centerV };
                var pepper = new SeenItem { Item = "pepper", X = panU, Y = offV };
                for (float waited = 0; waited < 2f; waited += Time.deltaTime)
                {
                    camera.Items("stove", seenPan, pepper);
                    yield return null;
                }
                Transform shape = view.Visible("pepper")[0];
                Assert.IsTrue(shape.GetComponent<Rigidbody>().isKinematic, "カメラの物が物理になった");
                Assert.IsTrue(pan.Present, "フライパンが出ていない");
                Assert.IsTrue(shape.TryGetComponent(out CookablePiece cookable) && Contains(pan.InPan, cookable), "フライパンの中で焼ける物になっていない");

                // 15 mm より小さく動かしても、ついてくる
                float movedV = offV - 0.01f / ((KitchenLayout.StoveY + KitchenLayout.StoveDepth) / 1000f); // 手前へ 10 mm
                Vector3 goal = KitchenLayout.StoveAreaToWorld(panU, movedV);
                bool followed = false;
                for (float waited = 0; waited < 2f && !followed; waited += Time.deltaTime)
                {
                    camera.Items("stove", seenPan, new SeenItem { Item = "pepper", X = panU, Y = movedV });
                    yield return null;
                    followed = Mathf.Abs(shape.position.z - goal.z) < 0.002f;
                }
                Assert.IsTrue(followed, $"10 mm 動かしたのについてこない（{shape.position.z} → {goal.z}）");
            }
            finally
            {
                Object.Destroy(panObject);
            }
        }

        static bool Contains(System.Collections.Generic.IReadOnlyList<CookablePiece> list, CookablePiece piece)
        {
            for (int i = 0; i < list.Count; i++) if (list[i] == piece) return true;
            return false;
        }

        [UnityTest]
        public IEnumerator 電子レンジの前の所のitemsは_そこに出て_コンロの物と両方出る_空の一覧でそこだけ消える()
        {
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.1f, Y = 0.1f });
            sender.Items("microwave_front", new SeenItem { Item = "carrot", X = 0.5f, Y = 0.5f });
            yield return null;

            Assert.AreEqual(2, view.VisibleCount, "コンロと電子レンジの前の両方が出ていない");
            Vector3 expected = KitchenLayout.MicrowaveFrontToWorld(0.5f, 0.5f);
            Assert.Less(Vector3.Distance(view.Visible("carrot")[0].position, expected), 0.002f, "にんじんが電子レンジの前にない");
            Assert.Less(expected.x * 1000, KitchenLayout.MicrowaveX + KitchenLayout.MicrowaveWidth, "電子レンジの左右の中にない");
            Assert.Less(expected.z * 1000, KitchenLayout.MicrowaveY, "電子レンジの手前にない");

            // 電子レンジの前に何もなくなった（空の一覧）→ にんじんだけ消え、コンロのピーマンは残る
            sender.Items("microwave_front");
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.1f, Y = 0.1f });
            yield return null;
            Assert.AreEqual(0, view.Visible("carrot").Count, "にんじんが消えていない");
            Assert.AreEqual(1, view.Visible("pepper").Count, "コンロのピーマンまで消えた");
        }

        [UnityTest]
        public IEnumerator モデルがあれば_それを出し_底がのる面にくる_寝かせる物は横に長い_大きさの倍率がかかる()
        {
            // 立った向きの細長い箱（横 4・高さ 20・奥行き 5 cm）を、にんじんのモデルの代わりにする
            var model = GameObject.CreatePrimitive(PrimitiveType.Cube);
            model.transform.localScale = new Vector3(0.04f, 0.2f, 0.05f);
            model.SetActive(false);
            view.gameObject.SetActive(false);
            TestFields.Set(view, "models", new[] { new StoveItemsView.ItemModel { item = "carrot", model = model, lieDown = true } });
            TestFields.Set(view, "modelScale", 0.5f);
            view.gameObject.SetActive(true);

            sender.Items("stove", new SeenItem { Item = "carrot", X = 0.05f, Y = 0.02f }); // フライパンにかからない所（コンロの左手前の台の上。12-15 にコンロが手前に来たので、まん中の前はフライパンに近すぎる）
            yield return null;

            Transform carrot = view.Visible("carrot")[0];
            var renderers = carrot.GetComponentsInChildren<Renderer>(true);
            Assert.AreEqual(1, renderers.Length, "仮の形ではなく、モデルが出ていない");
            Bounds bounds = renderers[0].bounds;
            Vector3 surface = KitchenLayout.StoveAreaToWorld(0.05f, 0.02f);
            Assert.AreEqual(surface.y, bounds.min.y, 0.001f, "底がのる面にない");
            Assert.AreEqual(0.1f, bounds.size.x, 0.001f, "横に寝ていない（または大きさ 0.5 倍になっていない）");
            Assert.Less(Vector2.Distance(new Vector2(bounds.center.x, bounds.center.z), new Vector2(surface.x, surface.z)), 0.001f, "真ん中が届いた位置にない");
            Object.Destroy(model);
        }

        [UnityTest]
        public IEnumerator フライパンのふちの近くに置くと_中に寄るか外に出て_めりこまない()
        {
            Vector2 pan = KitchenLayout.PanCenterMm;
            float panOuter = KitchenLayout.PanRadius / 1000f;

            // ふちの少し内側（真ん中から 85 mm）→ ふちの内側に収まるまで寄って、底にのる
            sender.Items("stove", AtPanDistance("pepper", 85, pan));
            yield return null;
            Transform pepper = view.Visible("pepper")[0];
            float panFloor = KitchenLayout.ToWorld(0, 0, KitchenLayout.PanFloorZ).y;
            for (float waited = 0; waited < 2f; waited += Time.deltaTime)
            {
                sender.Items("stove", AtPanDistance("pepper", 85, pan));
                yield return null;
            }
            Bounds inside = BoundsOf(pepper);
            Assert.AreEqual(panFloor, inside.min.y, 0.002f, "フライパンの底にのっていない（めりこんでいる・浮いている）");
            Assert.Less(HorizontalFromPan(inside.center) + Mathf.Max(inside.extents.x, inside.extents.z), 0.077f, "ふちの内側に収まっていない");

            // ふちのすぐ外（真ん中から 95 mm）→ フライパンにくっつく所まで外へ出て、天板にのる
            for (float waited = 0; waited < 2f; waited += Time.deltaTime)
            {
                sender.Items("stove", AtPanDistance("pepper", 95, pan));
                yield return null;
            }
            Bounds outside = BoundsOf(pepper);
            Assert.AreEqual(KitchenLayout.ToWorld(0, 0, KitchenLayout.StoveTopZ).y, outside.min.y, 0.002f, "コンロの天板にのっていない");
            Assert.Greater(HorizontalFromPan(pepper.position), panOuter, "フライパンの外に出ていない");
        }

        /// <summary>フライパンの真ん中から、手前へ distanceMm の所（items の位置にする。左右はコンロのはしまで 25 mm しかないので、手前で見る）</summary>
        static SeenItem AtPanDistance(string item, float distanceMm, Vector2 panCenterMm)
        {
            float x = panCenterMm.x, y = panCenterMm.y - distanceMm;
            return new SeenItem
            {
                Item = item,
                X = (x - KitchenLayout.StoveX) / KitchenLayout.StoveWidth,
                Y = y / (KitchenLayout.StoveY + KitchenLayout.StoveDepth),
            };
        }

        static float HorizontalFromPan(Vector3 world)
        {
            Vector3 center = KitchenLayout.PanBottomCenter;
            return new Vector2(world.x - center.x, world.z - center.z).magnitude;
        }

        static Bounds BoundsOf(Transform shape)
        {
            var renderers = shape.GetComponentsInChildren<Renderer>();
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers) bounds.Encapsulate(r.bounds);
            return bounds;
        }

        [UnityTest]
        public IEnumerator コンロより手前なら_台の上に置かれる()
        {
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.5f, Y = 0f });
            yield return null;

            Vector3 position = view.Visible("pepper")[0].position;
            Assert.AreEqual(KitchenLayout.ToWorld(0, 0, 0).y, position.y, 0.001f, "台の上（低い所）にない");
            Assert.Less(position.z, KitchenLayout.ToWorld(0, KitchenLayout.StoveY, 0).z, "コンロより手前にない");
        }

        [UnityTest]
        public IEnumerator フライパンの中に入ると_底まで落ちる()
        {
            // コンロの天板のはし → フライパンの真ん中（バーナーの上）へ。フライパンのふちを越えてから、底まで落ちる
            float panU = KitchenLayout.BurnerX / KitchenLayout.StoveWidth;
            float centerV = (KitchenLayout.StoveY + KitchenLayout.StoveDepth / 2) / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
            float edgeV = (KitchenLayout.StoveY + 10) / (KitchenLayout.StoveY + KitchenLayout.StoveDepth);
            sender.Items("stove", new SeenItem { Item = "pepper", X = panU, Y = edgeV });
            yield return null;
            Transform pepper = view.Visible("pepper")[0];
            Assert.AreEqual(KitchenLayout.ToWorld(0, 0, KitchenLayout.StoveTopZ).y, pepper.position.y, 0.001f, "コンロの天板の上にない");

            sender.Items("stove", new SeenItem { Item = "pepper", X = panU, Y = centerV });
            // フレームの数ではなく時間で待つ（フレームが速く回ると、30 フレームでも 0.04 秒しかたたず、上がりきらない）
            bool wentOverRim = false;
            float rim = KitchenLayout.ToWorld(0, 0, KitchenLayout.PanRimZ).y;
            float waited = 0;
            while (waited < 1f && !wentOverRim)
            {
                wentOverRim = pepper.position.y > rim - 0.003f;
                waited += Time.deltaTime;
                yield return null;
            }
            Assert.IsTrue(wentOverRim, "フライパンのふちを越えていない（ふちをすりぬけている）");
            float panFloor = KitchenLayout.ToWorld(0, 0, KitchenLayout.PanFloorZ).y;
            yield return Wait.Until(() => Mathf.Abs(pepper.position.y - panFloor) < 0.001f
                && Vector3.Distance(pepper.position, KitchenLayout.PanBottomCenter) < 0.01f, 2, "フライパンの底まで落ちない");
        }

        [UnityTest]
        public IEnumerator 動いた位置についていき_一覧から消えたらかくれる()
        {
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.2f, Y = 0.1f });
            yield return null;
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.8f, Y = 0.1f });
            Vector3 target = KitchenLayout.StoveAreaToWorld(0.8f, 0.1f);
            Transform pepper = view.Visible("pepper")[0];
            yield return Wait.Until(() => Vector3.Distance(pepper.position, target) < 0.002f, 2, "ピーマンが新しい位置へ動かない");

            sender.Items("stove");
            yield return null;
            Assert.AreEqual(0, view.VisibleCount, "一覧にないのに出ている");
        }

        [UnityTest]
        public IEnumerator itemsが届かなくなったら_しばらくしてかくれる()
        {
            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.5f, Y = 0.5f });
            yield return null;
            Assert.AreEqual(1, view.VisibleCount);
            yield return Wait.Until(() => view.VisibleCount == 0, 3, "カメラが止まっても消えない");
        }

        [UnityTest]
        public IEnumerator ほかの場所のitemsとresetでは_出ない_かくれる()
        {
            sender.Items("board", new SeenItem { Item = "pepper", X = 0.5f, Y = 0.5f });
            yield return null;
            Assert.AreEqual(0, view.VisibleCount, "コンロ以外の一覧で出てしまう");

            sender.Items("stove", new SeenItem { Item = "pepper", X = 0.5f, Y = 0.5f });
            yield return null;
            sender.Reset();
            yield return null;
            Assert.AreEqual(0, view.VisibleCount, "リセットで消えない");
        }
    }
}
