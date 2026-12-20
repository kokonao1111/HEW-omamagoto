using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.Customer
{
    /// <summary>
    /// くまの声（2026-12-21）。人が録った声の部品をつないで、ふきだしと同じことばを言う。
    ///
    ///   声のファイル：Assets/Resources/BearVoice/&lt;部品の名前&gt;.wav（名前の一覧は docs/くまの声_録音リスト.md と Parts の中）
    ///   つなぎ方    ：「ニンジンとたまねぎのいためものだ！」→ veg_carrot_to ＋ veg_onion ＋ suf_itame
    ///   ない部品    ：1 行の中で 1 つでも声のファイルがなければ、その行は声を出さない（ふきだしだけ）。
    ///                 なので、録音が全部そろう前でも、そろった所から声が出る
    ///
    /// SpeechBubble.Show から呼ばれる（ふきだしを出すと、同じことばを言う）
    /// </summary>
    [RequireComponent(typeof(AudioSource))]
    public class GuestVoice : MonoBehaviour
    {
        /// <summary>声のファイルを置く所（Resources の中）</summary>
        public const string Folder = "BearVoice";

        [Tooltip("部品と部品の間（秒）。0 に近いほど、つながって聞こえる")]
        [SerializeField] float gap = 0.03f;
        [Tooltip("行と行の間（秒。「わあ！」と料理の名前の間など）")]
        [SerializeField] float lineGap = 0.25f;
        [Range(0, 1)] [SerializeField] float volume = 1f;

        AudioSource source;
        Coroutine speaking;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();

        void Awake()
        {
            source = GetComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0; // 画面のくまの声。どこで聞いても同じ大きさ
        }

        /// <summary>ことばを言う。言い終わるまでの秒数を返す（声がなければ 0）</summary>
        public float Say(string text)
        {
            var queue = new List<AudioClip>();
            var pauses = new List<float>();
            foreach (string line in (text ?? "").Split('\n'))
            {
                var parts = Parts(line);
                if (parts == null) continue;
                var lineClips = new List<AudioClip>();
                foreach (string id in parts)
                {
                    var clip = Clip(id);
                    if (clip == null) { lineClips = null; break; }
                    lineClips.Add(clip);
                }
                if (lineClips == null || lineClips.Count == 0) continue;
                for (int i = 0; i < lineClips.Count; i++)
                {
                    queue.Add(lineClips[i]);
                    pauses.Add(i == lineClips.Count - 1 ? lineGap : gap);
                }
            }
            if (speaking != null) StopCoroutine(speaking);
            if (source != null) source.Stop();
            speaking = null;
            if (queue.Count == 0) return 0;

            float seconds = 0;
            for (int i = 0; i < queue.Count; i++) seconds += queue[i].length + (i < queue.Count - 1 ? pauses[i] : 0);
            if (isActiveAndEnabled) speaking = StartCoroutine(Speak(queue, pauses));
            return seconds;
        }

        IEnumerator Speak(List<AudioClip> queue, List<float> pauses)
        {
            for (int i = 0; i < queue.Count; i++)
            {
                source.PlayOneShot(queue[i], volume);
                yield return new WaitForSeconds(queue[i].length + pauses[i]);
            }
            speaking = null;
        }

        AudioClip Clip(string id)
        {
            if (!clips.TryGetValue(id, out var clip))
            {
                clip = Resources.Load<AudioClip>($"{Folder}/{id}");
                clips[id] = clip;
            }
            return clip;
        }

        // ---------------- ことば → 部品 ----------------

        /// <summary>そのまま 1 つで録る文</summary>
        public static readonly Dictionary<string, string> Whole = new Dictionary<string, string>
        {
            // 料理が来る・食べる
            { "わくわく ♪", "wakuwaku" },
            { "わあ！", "wa" },
            { "……", "hesitate" },
            { "もぐもぐ", "chew" },
            { "ぱくぱく！", "chew_fast" },
            { "もぐ…", "chew_slow" },
            { "やさいいためだ！", "dish_mixed" },
            // 待っている間
            { "おなかすいたな〜", "idle_hungry" },
            { "まだかな〜", "idle_wait" },
            { "いいにおいがする…", "idle_smell" },
            { "なにがでてくるかな？", "idle_what" },
            // 焼き加減（ちょうどいい・野菜ごと）
            { "ニンジンがあまい！", "praise_carrot" },
            { "ナスがとろとろ！", "praise_eggplant" },
            { "たまねぎがあまくなってる！", "praise_onion" },
            { "ブロッコリーがほくほく！", "praise_broccoli" },
            { "ピーマンがシャキシャキ！", "praise_pepper" },
            { "レタスがシャキッとしてる！", "praise_lettuce" },
            { "ちょうどいいやきかげん！", "praise_any" },
            // 焼き加減（野菜がわからないとき。最後のひとことにも使う）
            { "まだ生っぽい…", "done_raw" },
            { "まだちょっとかたい…", "done_under" },
            { "ちょっとやけすぎかな…", "done_over" },
            { "こげてる…", "done_burnt" },
            // 味
            { "ちょっとしょっぱい…", "salt_high" },
            { "あじがちょっとうすいかな", "salt_low" },
            { "あじがしないかも", "salt_none" },
            { "こしょうがからい！", "pepper_high" },
            // 最後のひとこと
            { "おいしい！", "v_good" },
            { "さいこう！", "v_perfect" },
            { "しょっぱい…", "v_salty" },
            { "からい…", "v_peppery" },
            { "あじがうすいかな", "v_bland" },
            { "うーん…", "v_bad" },
            { "ふつうかな", "v_ok" },
        };

        /// <summary>野菜の名前のあとにつける部品（「ニンジン」＋「だいすき！」）</summary>
        public static readonly Dictionary<string, string> Suffix = new Dictionary<string, string>
        {
            { "のソテーだ！", "suf_saute" },
            { "がおいしい！", "suf_oishii" },
            { "がまだ生っぽい…", "suf_raw" },
            { "がまだかたい…", "suf_under" },
            { "がやけすぎかな…", "suf_over" },
            { "がこげてる…", "suf_burnt" },
            { "だいすき！", "suf_love" },
            { "はちょっとにがて…", "suf_hate" },
            { "たべたいな〜", "suf_want" },
        };

        /// <summary>野菜（GuestReview.Name と同じ名前）。「veg_carrot」と、「と」までつけた「veg_carrot_to」を録る</summary>
        public static readonly Dictionary<string, string> Vegetables = new Dictionary<string, string>
        {
            { "ニンジン", "carrot" }, { "ナス", "eggplant" }, { "たまねぎ", "onion" }, { "ブロッコリー", "broccoli" },
            { "ピーマン", "pepper" }, { "レタス", "lettuce" }, { "キャベツ", "cabbage" }, { "コーン", "corn" },
        };

        const string ItameSuffix = "のいためものだ！";
        const string ScoreSuffix = " てん";

        /// <summary>
        /// 1 行のことばを、声の部品の名前に分ける。分けられないことば（録るリストにないことば）は null
        /// </summary>
        public static List<string> Parts(string line)
        {
            if (string.IsNullOrEmpty(line)) return null;
            if (Whole.TryGetValue(line, out string whole)) return new List<string> { whole };

            // 点数「95 てん」（5 点きざみで録る。GuestReview が 5 点きざみにそろえる）
            if (line.EndsWith(ScoreSuffix) && int.TryParse(line.Substring(0, line.Length - ScoreSuffix.Length), out int score))
                return score >= 0 && score <= 100 && score % 5 == 0 ? new List<string> { $"score_{score}" } : null;

            // 「AとBのいためものだ！」
            if (line.EndsWith(ItameSuffix))
            {
                string names = line.Substring(0, line.Length - ItameSuffix.Length);
                int and = names.IndexOf('と');
                if (and > 0
                    && Vegetables.TryGetValue(names.Substring(0, and), out string a)
                    && Vegetables.TryGetValue(names.Substring(and + 1), out string b))
                    return new List<string> { $"veg_{a}_to", $"veg_{b}", "suf_itame" };
                return null;
            }

            // 「（野菜）＋（あとの部品）」
            foreach (var veg in Vegetables)
            {
                if (!line.StartsWith(veg.Key)) continue;
                if (Suffix.TryGetValue(line.Substring(veg.Key.Length), out string suffix))
                    return new List<string> { $"veg_{veg.Value}", suffix };
            }
            return null;
        }

        /// <summary>録る部品の名前の全部（録音リストと、テスト用）</summary>
        public static List<string> AllIds()
        {
            var ids = new List<string>(Whole.Values);
            foreach (var v in Vegetables.Values)
            {
                ids.Add($"veg_{v}");
                ids.Add($"veg_{v}_to");
            }
            ids.AddRange(Suffix.Values);
            ids.Add("suf_itame");
            for (int s = 0; s <= 100; s += 5) ids.Add($"score_{s}");
            var unique = new List<string>();
            foreach (var id in ids) if (!unique.Contains(id)) unique.Add(id);
            return unique;
        }
    }
}
