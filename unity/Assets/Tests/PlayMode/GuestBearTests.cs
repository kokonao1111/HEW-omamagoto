using System.Collections;
using NUnit.Framework;
using Omamagoto.Customer;
using Omamagoto.Events;
using Omamagoto.Testing;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omamagoto.Tests
{
    /// <summary>
    /// くまのお客さんの流れ：serve → 料理が届く → 蓋が開く → 食べて料理が減る → 感想 → 待つ。reset で料理を下げる。
    /// くまの体（動き・IK）はなしで、流れだけを見る（GuestBearView は、ない物は飛ばす）
    /// </summary>
    public class GuestBearTests
    {
        GameObject routerObject;
        GameObject bearObject;
        GameObject dishObject;
        GuestBearView view;
        LocalEventSender sender;
        Transform food, cloche, fork, forkRest;

        [SetUp]
        public void SetUp()
        {
            routerObject = new GameObject("Router");
            var router = routerObject.AddComponent<EventRouter>();
            sender = new LocalEventSender("test", router);

            dishObject = new GameObject("Dish");
            food = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform;
            food.name = "Food";
            food.SetParent(dishObject.transform, false);
            cloche = new GameObject("Cloche").transform;
            cloche.SetParent(dishObject.transform, false);
            forkRest = new GameObject("ForkRest").transform;
            forkRest.SetParent(dishObject.transform, false);
            fork = new GameObject("Fork").transform;

            bearObject = new GameObject("GuestBear");
            bearObject.SetActive(false);
            view = bearObject.AddComponent<GuestBearView>();
            TestFields.Set(view, "router", router);
            TestFields.Set(view, "dish", dishObject.transform);
            TestFields.Set(view, "food", food);
            TestFields.Set(view, "cloche", cloche);
            TestFields.Set(view, "fork", fork);
            TestFields.Set(view, "forkRest", forkRest);
            TestFields.Set(view, "revealSeconds", 0.2f);
            TestFields.Set(view, "bites", 2);
            bearObject.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(bearObject);
            Object.Destroy(fork.gameObject);
            Object.Destroy(dishObject);
            Object.Destroy(routerObject);
        }

        [UnityTest]
        public IEnumerator はじめは料理がなく_待っている()
        {
            yield return null;
            Assert.AreEqual("idle", view.Phase);
            Assert.IsFalse(dishObject.activeSelf, "serve の前に料理が出ている");
        }

        [UnityTest]
        public IEnumerator serveで料理が届き_蓋が開いて_食べると減り_感想を言う()
        {
            yield return null;
            sender.Serve(35, "too_salty");
            yield return null;
            Assert.AreEqual("arrive", view.Phase);
            Assert.IsTrue(dishObject.activeSelf, "料理が届かない");
            Assert.IsTrue(cloche.gameObject.activeSelf, "はじめから蓋が開いている");

            yield return Wait.Until(() => view.Phase == "eat", 5, "食べはじめない");
            Assert.IsFalse(cloche.gameObject.activeSelf, "食べる前に蓋が開いていない");

            float before = view.FoodLeft;
            yield return Wait.Until(() => view.FoodLeft < before, 6, "食べても料理が減らない");
            Assert.Less(food.localScale.y, 1f, "料理の山が小さくならない");

            yield return Wait.Until(() => view.Phase == "react", 10, "感想を言わない");
            // too_salty（まずい）は、ゆっくり少しだけ食べて残す（2026-12-21）
            Assert.AreEqual(0.4f, view.FoodLeft, 0.001f, "まずいのに、残さない");
            Assert.IsTrue(food.gameObject.activeSelf, "残したのに料理が消えた");
            Assert.AreEqual(Mood.Bad, view.LastMood, "too_salty なのに、しかめない");
            Assert.AreEqual(forkRest, fork.parent, "食べ終わったのに、フォークが置き場にもどっていない");
        }

        [UnityTest]
        public IEnumerator resetで料理を下げて_待つにもどる()
        {
            yield return null;
            sender.Serve(90, "good");
            yield return Wait.Until(() => view.Phase == "eat", 5, "食べはじめない");

            sender.Reset();
            yield return null;
            Assert.AreEqual("idle", view.Phase);
            Assert.IsFalse(dishObject.activeSelf, "リセットで料理が下がらない");
            Assert.AreEqual(1, view.FoodLeft, 0.001f, "料理の量がもどらない");
            Assert.IsTrue(cloche.gameObject.activeSelf, "蓋がもどらない");
            Assert.AreEqual(forkRest, fork.parent, "リセットで、フォークが置き場にもどらない");
        }
    }
}
