using NUnit.Framework;
using Omamagoto.Customer;

namespace Omamagoto.Tests
{
    /// <summary>料理の中身・焼き加減・味・好みから、くまの感想を作る（2026-12-21）</summary>
    public class GuestReviewTests
    {
        static ServedDish Dish(int score, string comment, string[] dish, string doneness = "good", string salt = "good", string pepper = "good")
            => new ServedDish { Score = score, Comment = comment, Dish = dish, Doneness = doneness, Salt = salt, Pepper = pepper };

        [Test]
        public void 料理の名前()
        {
            Assert.AreEqual("ナスのソテー", GuestReview.Make(Dish(90, "good", new[] { "eggplant" }), new GuestTaste()).DishName);
            Assert.AreEqual("ナスとたまねぎのいためもの", GuestReview.Make(Dish(90, "good", new[] { "eggplant", "onion" }), new GuestTaste()).DishName);
            Assert.AreEqual("やさいいため", GuestReview.Make(Dish(90, "good", new[] { "eggplant", "onion", "carrot" }), new GuestTaste()).DishName);
            Assert.IsNull(GuestReview.Make(Dish(90, "good", null), new GuestTaste()).DishName, "野菜がわからなければ名前を言わない");
        }

        [Test]
        public void 焼き加減と味を_野菜のことばで言う()
        {
            var review = GuestReview.Make(Dish(60, "undercooked", new[] { "eggplant" }, "undercooked", "high"), new GuestTaste());
            CollectionAssert.AreEqual(new[] { "ナスがまだかたい…", "ちょっとしょっぱい…" }, review.Lines);
            Assert.AreEqual(Mood.Bad, review.Mood);

            var good = GuestReview.Make(Dish(100, "perfect", new[] { "eggplant" }), new GuestTaste());
            CollectionAssert.AreEqual(new[] { "ナスがとろとろ！" }, good.Lines);
            Assert.AreEqual(Mood.Happy, good.Mood);
        }

        [Test]
        public void 好きな野菜で点が上がり_きらいな野菜で下がる()
        {
            var taste = new GuestTaste { favorites = new[] { "carrot" }, dislikes = new[] { "pepper" }, favoriteBonus = 10, dislikePenalty = 15 };
            var loved = GuestReview.Make(Dish(85, "good", new[] { "carrot" }), taste);
            Assert.AreEqual(95, loved.Score);
            Assert.Contains("ニンジンだいすき！", loved.Lines);
            Assert.IsTrue(loved.LovesSomething);

            var hated = GuestReview.Make(Dish(100, "perfect", new[] { "pepper" }), taste);
            Assert.AreEqual(85, hated.Score);
            Assert.Contains("ピーマンはちょっとにがて…", hated.Lines);
            Assert.AreEqual(Mood.Neutral, hated.Mood, "きらいな物が入っていると、大よろこびはしない");

            Assert.AreEqual(100, GuestReview.Make(Dish(98, "good", new[] { "carrot" }), taste).Score, "100 点より上にしない");
        }

        [Test]
        public void ふきだしの長い行を折る()
        {
            string text = "わあ！\nニンジンとたまねぎのいためものだ！";
            string wrapped = SpeechBubble.Wrap(text);
            Assert.AreEqual(text.Replace("\n", ""), wrapped.Replace("\n", ""), "文字が変わった");
            foreach (string line in wrapped.Split('\n'))
                Assert.LessOrEqual(line.Length, SpeechBubble.MaxPerLine + 2, line);
            Assert.AreEqual("おいしい！", SpeechBubble.Wrap("おいしい！"), "短い行は折らない");
        }

        [Test]
        public void 前の形のserveでも動く()
        {
            var review = GuestReview.Make(new ServedDish { Score = 35, Comment = "too_salty" }, null);
            Assert.IsEmpty(review.Lines);
            Assert.AreEqual(Mood.Bad, review.Mood);
            Assert.AreEqual("しょっぱい…", review.Verdict);
        }

        [Test]
        public void 点数は5点きざみ()
        {
            Assert.AreEqual(95, GuestReview.Make(Dish(93, "good", new[] { "eggplant" }), new GuestTaste()).Score);
            Assert.AreEqual(90, GuestReview.Make(Dish(92, "good", new[] { "eggplant" }), new GuestTaste()).Score);
        }

        [Test]
        public void くまが言うことばは全部_録音リストの部品で言える()
        {
            var ids = GuestVoice.AllIds();
            void Check(string text)
            {
                foreach (string line in text.Split('\n'))
                {
                    var parts = GuestVoice.Parts(line);
                    Assert.IsNotNull(parts, $"録音リストにないことば：{line}");
                    foreach (string id in parts) Assert.Contains(id, ids, line);
                }
            }

            string[] items = { "carrot", "eggplant", "onion", "broccoli", "pepper", "lettuce" };
            string[] comments = { "good", "perfect", "too_salty", "too_peppery", "burnt", "overcooked", "undercooked", "raw", "bland", "ok", null };
            string[] doneness = { "good", "raw", "undercooked", "overcooked", "burnt", null };
            string[] salts = { "good", "high", "low", "none", null };
            var dishes = new System.Collections.Generic.List<string[]> { null, new[] { "carrot", "onion", "pepper" } };
            foreach (var a in items)
            {
                dishes.Add(new[] { a });
                foreach (var b in items) if (a != b) dishes.Add(new[] { a, b });
            }
            foreach (var dish in dishes)
            foreach (var comment in comments)
            foreach (var done in doneness)
            foreach (var salt in salts)
            foreach (var score in new[] { 13, 47, 95 })
            {
                var review = GuestReview.Make(Dish(score, comment, dish, done, salt, salt == "high" ? "high" : "good"), new GuestTaste());
                if (review.DishName != null) Check($"わあ！\n{review.DishName}だ！");
                foreach (string line in review.Lines) Check(line);
                Check($"{review.Verdict}\n{review.Score} てん");
            }
            foreach (var line in new[] { "わくわく ♪", "わあ！", "……", "もぐもぐ", "ぱくぱく！", "もぐ…",
                         "おなかすいたな〜", "まだかな〜", "いいにおいがする…", "なにがでてくるかな？", "ニンジンたべたいな〜", "たまねぎたべたいな〜" })
                Check(line);
        }

        [Test]
        public void 声の部品に分ける()
        {
            CollectionAssert.AreEqual(new[] { "veg_eggplant_to", "veg_onion", "suf_itame" }, GuestVoice.Parts("ナスとたまねぎのいためものだ！"));
            CollectionAssert.AreEqual(new[] { "veg_carrot", "suf_love" }, GuestVoice.Parts("ニンジンだいすき！"));
            CollectionAssert.AreEqual(new[] { "score_95" }, GuestVoice.Parts("95 てん"));
            Assert.IsNull(GuestVoice.Parts("93 てん"), "5 点きざみでない点数は録っていない");
            Assert.IsNull(GuestVoice.Parts("リストにないことば"));
        }
    }
}
