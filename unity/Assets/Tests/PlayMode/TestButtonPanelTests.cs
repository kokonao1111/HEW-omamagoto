using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Omamagoto.Events;
using Omamagoto.Testing;
using UnityEngine;
using UnityEngine.TestTools;

namespace Omamagoto.Tests
{
    /// <summary>テストのボタン（TestButtonPanel）を押すと、キーと同じイベントが出るか</summary>
    public class TestButtonPanelTests
    {
        GameObject gameObject;
        TestButtonPanel panel;
        List<ScreenEvent> received;

        [SetUp]
        public void SetUp()
        {
            gameObject = new GameObject("TestButtonPanelTest");
            var router = gameObject.AddComponent<EventRouter>();
            gameObject.AddComponent<KeyboardEventSender>();
            gameObject.AddComponent<VegetableTestSender>();
            panel = gameObject.AddComponent<TestButtonPanel>();
            received = new List<ScreenEvent>();
            router.OnAnyEvent += received.Add;
        }

        [TearDown]
        public void TearDown()
        {
            Object.Destroy(gameObject);
        }

        /// <summary>ボタンを押して、出たイベントを返す</summary>
        List<ScreenEvent> Press(string label)
        {
            received.Clear();
            Assert.IsTrue(panel.Press(label), $"ボタン「{label}」がない");
            return new List<ScreenEvent>(received);
        }

        [UnityTest]
        public IEnumerator ボタンでキーと同じイベントが出る()
        {
            yield return null;

            Assert.AreEqual(EventNames.Swing, Press("包丁を振るだけ（K）")[0].Type);

            var cut = Press("向きなしで切る（C）")[0];
            Assert.AreEqual(EventNames.Cut, cut.Type);
            Assert.AreEqual(2, cut.Count);

            var add = Press("フライパンへ（A）")[0];
            Assert.AreEqual(EventNames.Add, add.Type);
            Assert.AreEqual("pan", add.Zone);

            var fire = Press("中（2）")[0];
            Assert.AreEqual(EventNames.Fire, fire.Type);
            Assert.AreEqual(2, fire.Level);

            var salt = Press("塩（S）")[0];
            Assert.AreEqual(EventNames.Season, salt.Type);
            Assert.AreEqual("salt", salt.Item);
            Assert.AreEqual(0.5f, Press("塩（S）")[0].TotalGrams.Value - 0.5f, 0.001f, "2 回振ると合計が 1 g にならない");

            var serve = Press("しょっぱい（F7）")[0];
            Assert.AreEqual(EventNames.Serve, serve.Type);
            Assert.AreEqual("too_salty", serve.Comment);

            var door = Press("電子レンジの扉（M）")[0];
            Assert.AreEqual(EventNames.Door, door.Type);
            Assert.AreEqual(true, door.Open);

            var board = Press("野菜を出す（B）")[0];
            Assert.AreEqual(EventNames.Position, board.Type);
            Assert.AreEqual(VegetableTestSender.Kinds[0], board.Item); // はじめはピーマン（12-07：かえる → 出す）

            Assert.AreEqual(EventNames.Reset, Press("リセット（R）")[0].Type);
        }

        [UnityTest]
        public IEnumerator 全部のボタンが押せる()
        {
            yield return null;
            foreach (var button in panel.Buttons)
            {
                Assert.DoesNotThrow(() => button.Action(), $"「{button.Label}」で失敗した");
                yield return null;
            }
        }
    }
}
