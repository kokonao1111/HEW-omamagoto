using System.Collections;
using NUnit.Framework;
using Omamagoto.Events;
using Omamagoto.Kitchen;
using Omamagoto.Testing;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omamagoto.Tests
{
    /// <summary>火の演出：火がつく瞬間のボッ・火の強さの表示・火の音</summary>
    public class FireEffectTests
    {
        GameObject routerObject;
        GasBurnerView burner;
        FireLevelHud hud;
        FireSound sound;
        LocalEventSender sender;

        [SetUp]
        public void SetUp()
        {
            FireLevelHud.ShowOnScreen = true; // ふだんは出さない表示なので、テストのあいだだけ出す
            routerObject = new GameObject("Router");
            var router = routerObject.AddComponent<EventRouter>();
            sender = new LocalEventSender("test", router);

            var burnerObject = new GameObject("Burner");
            burnerObject.SetActive(false); // 欄に値を入れてから動かす
            burnerObject.transform.position = KitchenLayout.BurnerCenter;
            burner = burnerObject.AddComponent<GasBurnerView>();
            TestFields.Set(burner, "router", router);
            hud = burnerObject.AddComponent<FireLevelHud>();
            sound = burnerObject.AddComponent<FireSound>();
            burnerObject.SetActive(true);
        }

        [TearDown]
        public void TearDown()
        {
            FireLevelHud.ShowOnScreen = false;
            Object.Destroy(burner.gameObject);
            Object.Destroy(routerObject);
        }

        [UnityTest]
        public IEnumerator 火がつくと_炎がボッと大きくなってから_元の大きさにもどる()
        {
            yield return null;
            Assert.AreEqual(1, burner.IgnitionScale, 0.01f, "火をつける前から大きくなっている");

            sender.Fire(2);
            yield return null;
            Assert.Greater(burner.IgnitionScale, 1.4f, "火がついた瞬間に大きくならない");
            Assert.AreEqual(2, burner.Flame, 0.3f, "火がついた瞬間に、炎がその強さにならない");

            yield return Wait.Until(() => burner.IgnitionScale < 1.01f, 2, "大きくなった炎が元にもどらない");
        }

        [UnityTest]
        public IEnumerator 強さを変えると_弱火中火強火が出て_消すと少しして消える()
        {
            yield return null;
            Assert.IsFalse(hud.IsVisible, "はじめから出ている");

            sender.Fire(1);
            yield return null;
            Assert.IsTrue(hud.IsVisible, "火をつけても出ない");
            Assert.AreEqual("弱火", hud.Text);

            sender.Fire(3);
            yield return null;
            Assert.AreEqual("強火", hud.Text);

            sender.Fire(0);
            yield return null;
            Assert.AreEqual("火を消した", hud.Text);
            Assert.IsTrue(hud.IsVisible, "消したことが出ない");

            yield return Wait.Until(() => !hud.IsVisible, 4, "消したあと、表示が消えない");
        }

        [UnityTest]
        public IEnumerator 火がつくと点火の音が鳴り_燃えている間はゴーの音がして_消すと止まる()
        {
            yield return null;
            Assert.AreEqual(0, sound.RoarVolume, 0.001f, "火がついていないのに音がする");

            sender.Fire(3);
            yield return null;
            Assert.AreEqual(1, sound.IgnitionCount, "点火の音が鳴らない");
            Assert.AreEqual(0, sound.ClickCount, "火をつけたときに、つまみのカチッも鳴っている（点火の音と重なる）");
            yield return Wait.Until(() => sound.RoarVolume > 0.3f, 2, "ゴーの音が大きくならない");

            sender.Fire(1);
            yield return Wait.Until(() => sound.ClickCount == 1, 1, "強さを変えてもカチッが鳴らない");
            yield return Wait.Until(() => sound.RoarVolume < 0.35f, 2, "弱火にしてもゴーの音が小さくならない");

            sender.Fire(0);
            yield return Wait.Until(() => sound.RoarVolume < 0.001f, 3, "消してもゴーの音が止まらない");
            Assert.AreEqual(1, sound.IgnitionCount, "消したのに点火の音が鳴った");
        }
    }
}
