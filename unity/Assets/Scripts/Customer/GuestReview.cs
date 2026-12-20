using System;
using System.Collections.Generic;
using System.Linq;

namespace Omamagoto.Customer
{
    /// <summary>
    /// お客さんの好み（2026-12-21）。好きな野菜が入っていると点が上がって喜び、きらいな野菜が入っていると点が下がる。
    /// 野菜の名前はカメラ・サーバーと同じ英語（carrot・eggplant・onion・broccoli・pepper・lettuce）
    /// </summary>
    [Serializable]
    public class GuestTaste
    {
        public string[] favorites = { "carrot", "onion" }; // くまは、あまい野菜が好き
        public string[] dislikes = { "pepper" };           // ピーマンはにがいので、にがて
        public int favoriteBonus = 10;
        public int dislikePenalty = 15;
    }

    /// <summary>serve で届いた料理のこと（サーバーの serve の中身）</summary>
    public struct ServedDish
    {
        public int Score;
        public string Comment;
        public string[] Dish;     // フライパンに入った野菜（多い順）
        public string Doneness;   // raw・undercooked・good・overcooked・burnt
        public string Salt;       // none・low・good・high
        public string Pepper;     // none・good・high
    }

    /// <summary>くまの感想：順番に言うひとこと（Lines）と、最後のひとこと・点数・気持ち・動き</summary>
    public class GuestReview
    {
        public string DishName;               // 蓋を開けたときに言う料理の名前（野菜がわからなければ null）
        public List<string> Lines = new List<string>(); // 食べたあと、順番に言う
        public string Verdict;                // 最後のひとこと（点数といっしょに出す）
        public int Score;                     // 好みを入れた点数
        public Mood Mood;
        public string Motion;
        public bool LovesSomething;           // 好きな野菜が入っていた（ハートを多めに）

        /// <summary>野菜の日本語の名前</summary>
        public static string Name(string item)
        {
            switch (item)
            {
                case "carrot": return "ニンジン";
                case "eggplant": return "ナス";
                case "onion": return "たまねぎ";
                case "broccoli": return "ブロッコリー";
                case "pepper": return "ピーマン";
                case "lettuce": return "レタス";
                case "cabbage": return "キャベツ";
                case "corn": return "コーン";
                default: return null;
            }
        }

        /// <summary>料理の名前。1 種類なら「○○のソテー」、2 種類なら「○○と△△のいためもの」、3 種類より多ければ「やさいいため」</summary>
        public static string DishNameOf(IList<string> names)
        {
            if (names.Count == 0) return null;
            if (names.Count == 1) return $"{names[0]}のソテー";
            if (names.Count == 2) return $"{names[0]}と{names[1]}のいためもの";
            return "やさいいため";
        }

        /// <summary>ちょうどよく焼けたときの、野菜ごとのほめことば</summary>
        static string Praise(string item)
        {
            switch (item)
            {
                case "carrot": return "ニンジンがあまい！";
                case "eggplant": return "ナスがとろとろ！";
                case "onion": return "たまねぎがあまくなってる！";
                case "broccoli": return "ブロッコリーがほくほく！";
                case "pepper": return "ピーマンがシャキシャキ！";
                case "lettuce": return "レタスがシャキッとしてる！";
                default: return Name(item) is string n ? $"{n}がおいしい！" : "ちょうどいいやきかげん！";
            }
        }

        /// <summary>焼き加減のひとこと。野菜がわかれば、いちばん多い野菜のことを言う</summary>
        static string DonenessLine(string doneness, string main)
        {
            string n = Name(main);
            switch (doneness)
            {
                case "raw": return n != null ? $"{n}がまだ生っぽい…" : "まだ生っぽい…";
                case "undercooked": return n != null ? $"{n}がまだかたい…" : "まだちょっとかたい…";
                case "overcooked": return n != null ? $"{n}がやけすぎかな…" : "ちょっとやけすぎかな…";
                case "burnt": return n != null ? $"{n}がこげてる…" : "こげてる…";
                case "good": return Praise(main);
                default: return null;
            }
        }

        static string SaltLine(string salt)
        {
            switch (salt)
            {
                case "high": return "ちょっとしょっぱい…";
                case "low": return "あじがちょっとうすいかな";
                case "none": return "あじがしないかも";
                default: return null;
            }
        }

        static string PepperLine(string pepper) => pepper == "high" ? "こしょうがからい！" : null;

        /// <summary>serve の中身とお客さんの好みから、感想を作る</summary>
        public static GuestReview Make(ServedDish served, GuestTaste taste)
        {
            taste ??= new GuestTaste();
            var dish = (served.Dish ?? Array.Empty<string>()).Where(i => !string.IsNullOrEmpty(i)).ToList();
            var known = dish.Where(i => Name(i) != null).ToList();
            var review = new GuestReview { DishName = DishNameOf(known.Select(Name).ToList()) };

            string main = known.FirstOrDefault();
            string loved = known.FirstOrDefault(i => taste.favorites.Contains(i));
            string hated = known.FirstOrDefault(i => taste.dislikes.Contains(i));

            // 1. 焼き加減（野菜ごと）
            AddLine(review.Lines, DonenessLine(served.Doneness, main));
            // 2. 味
            AddLine(review.Lines, SaltLine(served.Salt));
            AddLine(review.Lines, PepperLine(served.Pepper));
            // 3. 好み
            if (loved != null) AddLine(review.Lines, $"{Name(loved)}だいすき！");
            if (hated != null) AddLine(review.Lines, $"{Name(hated)}はちょっとにがて…");

            int score = served.Score + (loved != null ? taste.favoriteBonus : 0) - (hated != null ? taste.dislikePenalty : 0);
            // 5 点きざみにそろえる（点数の声を 5 点きざみで録るので。2026-12-21）
            review.Score = Math.Max(0, Math.Min(100, (int)Math.Round(score / 5.0, MidpointRounding.AwayFromZero) * 5));
            Mood mood = GuestReaction.MoodOf(served.Comment, review.Score);
            if (hated != null && mood == Mood.Happy) mood = Mood.Neutral; // きらいな物が入っていると、大よろこびはしない
            review.Mood = mood;
            review.Motion = GuestReaction.Motion(mood, review.Score);
            review.LovesSomething = loved != null && mood != Mood.Bad;
            review.Verdict = GuestReaction.Words(served.Comment, mood);
            return review;
        }

        static void AddLine(List<string> lines, string line)
        {
            if (!string.IsNullOrEmpty(line) && !lines.Contains(line)) lines.Add(line);
        }
    }
}
