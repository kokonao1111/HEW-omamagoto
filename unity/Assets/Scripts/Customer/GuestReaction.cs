namespace Omamagoto.Customer
{
    /// <summary>くまの動きの名前（Animator のステートの名前。GuestBearSetup が FBX から切り出して付ける）</summary>
    public static class GuestMotions
    {
        public const string SitIdle = "SitIdle";         // 座って待つ（呼吸）
        public const string SitWaiting = "SitWaiting";   // 座ってそわそわ待つ
        public const string EatUp = "EatUp";             // 手を口へ運ぶ（飲む動きから切り出し）
        public const string EatDown = "EatDown";         // 手を下ろす（EatUp を逆に流す）
        public const string Clap = "Clap";               // 拍手
        public const string ThumbsUp = "ThumbsUp";       // グッド
        public const string Disapproval = "Disapproval"; // 指を振ってだめ出し
        public const string Talk = "Talk";               // 話す
    }

    /// <summary>くまの気持ちの 3 種類（要件定義書：喜ぶ・普通・顔をしかめる）</summary>
    public enum Mood
    {
        Happy,   // 喜ぶ：拍手・グッド、ハートときらきら
        Neutral, // 普通：話す
        Bad,     // 顔をしかめる：だめ出し、汗のしずく
    }

    /// <summary>
    /// serve の comment（と点数）から、くまの気持ち・ひとこと・動きを決める。
    /// comment はサーバーが決める（要件定義書：good・too_salty・undercooked など）。知らない comment は、点数で決める
    /// </summary>
    public static class GuestReaction
    {
        public static Mood MoodOf(string comment, int score)
        {
            switch (comment)
            {
                case "good":
                case "perfect":
                case "delicious":
                    return Mood.Happy;
                case "too_salty":
                case "too_peppery":
                case "burnt":
                case "overcooked":
                case "undercooked":
                case "raw":
                    return Mood.Bad;
                case "bland":
                case "ok":
                    return Mood.Neutral;
            }
            if (score >= 80) return Mood.Happy;
            if (score >= 50) return Mood.Neutral;
            return Mood.Bad;
        }

        /// <summary>ふきだしのひとこと</summary>
        public static string Words(string comment, Mood mood)
        {
            switch (comment)
            {
                case "good":
                case "delicious": return "おいしい！";
                case "perfect": return "さいこう！";
                case "too_salty": return "しょっぱい…";
                case "too_peppery": return "からい…";
                case "burnt":
                case "overcooked": return "こげてる…";
                case "undercooked":
                case "raw": return "まだ生っぽい…";
                case "bland": return "あじがうすいかな";
            }
            switch (mood)
            {
                case Mood.Happy: return "おいしい！";
                case Mood.Bad: return "うーん…";
                default: return "ふつうかな";
            }
        }

        /// <summary>感想の動き。とても良いときは拍手、良いときはグッド</summary>
        public static string Motion(Mood mood, int score)
        {
            switch (mood)
            {
                case Mood.Happy: return score >= 85 ? GuestMotions.Clap : GuestMotions.ThumbsUp;
                case Mood.Bad: return GuestMotions.Disapproval;
                default: return GuestMotions.Talk;
            }
        }
    }
}
