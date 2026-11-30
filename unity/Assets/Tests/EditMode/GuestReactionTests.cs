using NUnit.Framework;
using Omamagoto.Customer;

namespace Omamagoto.Tests
{
    /// <summary>serve の comment と点数から、くまの気持ち・ひとこと・動きを決める</summary>
    public class GuestReactionTests
    {
        [Test]
        public void commentで気持ちが決まる()
        {
            Assert.AreEqual(Mood.Happy, GuestReaction.MoodOf("good", 30), "good なら点数が低くても喜ぶ");
            Assert.AreEqual(Mood.Bad, GuestReaction.MoodOf("too_salty", 90));
            Assert.AreEqual(Mood.Bad, GuestReaction.MoodOf("undercooked", 70));
            Assert.AreEqual(Mood.Neutral, GuestReaction.MoodOf("bland", 70));
        }

        [Test]
        public void 知らないcommentは点数で決まる()
        {
            Assert.AreEqual(Mood.Happy, GuestReaction.MoodOf("something_new", 85));
            Assert.AreEqual(Mood.Neutral, GuestReaction.MoodOf(null, 60));
            Assert.AreEqual(Mood.Bad, GuestReaction.MoodOf("", 20));
        }

        [Test]
        public void ひとことと動き()
        {
            Assert.AreEqual("しょっぱい…", GuestReaction.Words("too_salty", Mood.Bad));
            Assert.AreEqual("おいしい！", GuestReaction.Words("unknown", Mood.Happy));
            Assert.AreEqual(GuestMotions.Clap, GuestReaction.Motion(Mood.Happy, 90), "とても良いときは拍手");
            Assert.AreEqual(GuestMotions.ThumbsUp, GuestReaction.Motion(Mood.Happy, 80), "良いときはグッド");
            Assert.AreEqual(GuestMotions.Disapproval, GuestReaction.Motion(Mood.Bad, 30));
            Assert.AreEqual(GuestMotions.Talk, GuestReaction.Motion(Mood.Neutral, 60));
        }
    }
}
