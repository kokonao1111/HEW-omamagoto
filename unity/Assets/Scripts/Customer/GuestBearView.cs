using System.Collections;
using Omamagoto.Events;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Omamagoto.Customer
{
    /// <summary>
    /// くまのお客さん（縦のモニター）の流れ。
    ///
    ///   待っている間        ：座って待つ。ときどき、そわそわ待つ。フォークはテーブル（皿の右）に置いてある
    ///   serve が届く        ：蓋をした料理がテーブルにすべってくる → そわそわ待つ（料理の写真ができるまで。今は revealSeconds 秒の仮）
    ///   蓋が開く            ：きらきら
    ///   食べる（bites 回）  ：皿を見る → フォークを取る → ひと口すくう → 口へ運ぶ → フォークを引いてかむ → 置く
    ///   感想                ：comment に合わせて 拍手（両手を IK で胸の前で合わせる）・グッド（ハート）／だめ出し（汗）／話す。ふきだしにひとことと点数
    ///   reset               ：はじめに戻る（料理を下げる）
    ///
    /// 食事中の目・口・頬は GuestBearFace で動かし、感想のふきだしとエフェクトはこれまでどおり。
    /// 食べるときは GuestBearMeal で着席したまま上半身を動かし、拍手だけは両手の Two Bone IK を使う。
    /// Mixamo の動きは椅子なしで作られていて、だめ出しなどでおしりが浮いたり、前へ乗り出したりするので、
    /// Animator の 2 番目の層（Posture。体・頭・足を座った姿勢へ引きもどす）の重さを、動きごとに変える
    /// </summary>
    public class GuestBearView : MonoBehaviour
    {
        const int PostureLayer = 1;

        [SerializeField] EventRouter router;
        [SerializeField] Animator animator;
        [Header("手（IK）")]
        [SerializeField] TwoBoneIKConstraint rightIK;
        [SerializeField] TwoBoneIKConstraint leftIK;
        [SerializeField] Transform handTarget;
        [SerializeField] Transform leftHandTarget;
        [Tooltip("口（フォークの先を合わせる所。頭の骨の子）")]
        [SerializeField] Transform mouth;
        [Header("フォーク")]
        [SerializeField] Transform fork;
        [Tooltip("フォークの歯の先（ここを食べ物・口に合わせる）")]
        [SerializeField] Transform forkTip;
        [Tooltip("フォークの置き場（皿の右）")]
        [SerializeField] Transform forkRest;
        [SerializeField] Vector3 forkGripPosition;
        [SerializeField] Quaternion forkGripRotation = Quaternion.identity;
        [Header("料理")]
        [Tooltip("皿・料理・蓋・フォークの置き場をまとめた物。serve で、手前からテーブルにすべってくる")]
        [SerializeField] Transform dish;
        [Tooltip("料理（仮。料理の写真ができたら、写真にかえる）。食べるたびに小さくなる")]
        [SerializeField] Transform food;
        [Tooltip("皿の上の料理（入れた野菜の 3D。2026-12-21）。なければ food の仮の山")]
        [SerializeField] DishFoodView dishFood;
        [SerializeField] Transform cloche;
        [Header("気持ち")]
        [Tooltip("好きな野菜・きらいな野菜（2026-12-21）")]
        [SerializeField] GuestTaste taste = new GuestTaste();
        [Tooltip("感想のひとことを、1 つ出しておく秒数")]
        [SerializeField] float secondsPerLine = 2.2f;
        [Tooltip("待っている間に、ときどき言うひとこと（2026-12-21）。{fav} は好きな野菜の名前になる")]
        [SerializeField] string[] idleLines = { "おなかすいたな〜", "まだかな〜", "いいにおいがする…", "{fav}たべたいな〜", "なにがでてくるかな？" };
        [Tooltip("そわそわするときに、ひとことを言う割合（0〜1）")]
        [Range(0, 1)] [SerializeField] float idleTalkChance = 0.6f;
        [SerializeField] SpeechBubble bubble;
        [SerializeField] ReactionEffects effects;
        [Header("時間")]
        [Tooltip("料理が届いてから、蓋が開くまでの秒数（料理の写真ができるまでの仮）")]
        [SerializeField] float revealSeconds = 3f;
        [Tooltip("口に運ぶ回数")]
        [SerializeField] int bites = 3;
        [Tooltip("待っている間に、そわそわする間かく（秒。この範囲でばらばら）")]
        [SerializeField] Vector2 fidgetEvery = new Vector2(8, 14);

        Vector3 dishHome, foodScale, clocheHome;
        Coroutine running, clapping;
        GuestBearMeal meal;
        float nextFidget;
        bool busy;
        float posture, postureTarget;

        /// <summary>今の段階（テスト用）</summary>
        public string Phase { get; private set; } = "idle";
        /// <summary>料理の残り（1 → 0）</summary>
        public float FoodLeft { get; private set; } = 1;
        /// <summary>最後の感想の気持ち（テスト用）</summary>
        public Mood LastMood { get; private set; }
        /// <summary>最後の感想（テスト用）</summary>
        public GuestReview LastReview { get; private set; }
        /// <summary>フォークを手に持っているか（テスト用）</summary>
        public bool HoldsFork => fork != null && forkRest != null && fork.parent != forkRest;

        void Awake()
        {
            if (dish != null) dishHome = dish.localPosition;
            if (food != null) foodScale = food.localScale;
            if (cloche != null) clocheHome = cloche.localPosition;
            ResetScene();
        }

        void OnEnable()
        {
            router.OnServe += HandleServe;
            router.OnReset += HandleReset;
        }

        void OnDisable()
        {
            router.OnServe -= HandleServe;
            router.OnReset -= HandleReset;
            if (meal != null)
            {
                StopRunning();
                ResetScene();
            }
        }

        void HandleServe(ScreenEvent e)
        {
            StopRunning();
            var served = new ServedDish
            {
                Score = e.Score ?? 0, Comment = e.Comment, Dish = e.Dish,
                Doneness = e.Doneness, Salt = e.Salt, Pepper = e.Pepper,
            };
            running = StartCoroutine(Serve(served));
        }

        void HandleReset(ScreenEvent e)
        {
            StopRunning();
            ResetScene();
        }

        void StopRunning()
        {
            if (running != null) StopCoroutine(running);
            if (clapping != null) StopCoroutine(clapping);
            running = clapping = null;
            FinishMeal();
        }

        /// <summary>料理を下げて、フォークを置き場にもどし、座って待つ</summary>
        void ResetScene()
        {
            busy = false;
            Phase = "idle";
            if (dishFood != null) dishFood.Clear();
            SetFood(1);
            if (dish != null) dish.gameObject.SetActive(false);
            if (cloche != null)
            {
                cloche.localPosition = clocheHome;
                cloche.gameObject.SetActive(true);
            }
            PutForkOnRest();
            SetIK(rightIK, 0);
            SetIK(leftIK, 0);
            SetRotationWeight(0);
            if (bubble != null) bubble.Hide();
            if (effects != null) effects.Clear();
            Play(GuestMotions.SitIdle);
            nextFidget = Time.time + Random.Range(fidgetEvery.x, fidgetEvery.y);
        }

        void Update()
        {
            // 前のコマの補正を残さず、そのあとで Animator に今の座り姿を作ってもらう。
            meal?.Restore();

            // 姿勢の層：重さを、なめらかに目標へ
            posture = Mathf.MoveTowards(posture, postureTarget, Time.deltaTime * 2.5f);
            if (animator != null && animator.layerCount > PostureLayer) animator.SetLayerWeight(PostureLayer, posture);

            // 待っている間：ときどき、そわそわする（1 回分の長さだけ）
            if (busy || Time.time < nextFidget) return;
            StartCoroutine(FidgetOnce());
            nextFidget = Time.time + Random.Range(fidgetEvery.x, fidgetEvery.y) + 7f;
        }

        void LateUpdate()
        {
            // 頭・口と腕を同じコマで動かす。Animator の評価より後に行う。
            meal?.Apply();
        }

        IEnumerator FidgetOnce()
        {
            Play(GuestMotions.SitWaiting);
            // 料理を待っている間（まだ何も届いていない）は、ときどきひとことを言う
            if (Phase == "idle" && bubble != null && idleLines != null && idleLines.Length > 0 && Random.value < idleTalkChance)
            {
                string line = IdleLine(Random.Range(0, idleLines.Length));
                if (!string.IsNullOrEmpty(line)) bubble.Show(line, 3f);
            }
            yield return new WaitForSeconds(7f); // そわそわ待つ動きの 1 回分
            if (!busy) Play(GuestMotions.SitIdle);
        }

        /// <summary>待っている間のひとこと。{fav} は好きな野菜（なければ、その文は使わない）</summary>
        public string IdleLine(int index)
        {
            string line = idleLines[Mathf.Clamp(index, 0, idleLines.Length - 1)];
            if (!line.Contains("{fav}")) return line;
            var favorites = taste != null ? taste.favorites : null;
            if (favorites == null || favorites.Length == 0) return null;
            string name = GuestReview.Name(favorites[Random.Range(0, favorites.Length)]);
            return name != null ? line.Replace("{fav}", name) : null;
        }

        /// <summary>食べ方（2026-12-21）：おいしいと、がつがつ（はやく・多く）。まずいと、ゆっくり少しだけ食べて残す</summary>
        public struct EatStyle
        {
            public int Bites;
            public float Pace;      // 1 = ふつう。大きいほどはやい
            public float Leave;     // 残す割合（0 = 全部食べる）
            public string Chew;     // かんでいるときのひとこと
        }

        public static EatStyle StyleOf(Mood mood, int bites)
        {
            switch (mood)
            {
                case Mood.Happy: return new EatStyle { Bites = bites + 1, Pace = 1.4f, Leave = 0, Chew = "ぱくぱく！" };
                case Mood.Bad: return new EatStyle { Bites = Mathf.Max(1, bites - 1), Pace = 0.7f, Leave = 0.4f, Chew = "もぐ…" };
                default: return new EatStyle { Bites = bites, Pace = 1f, Leave = 0, Chew = "もぐもぐ" };
            }
        }

        // ---------------- 料理が届いてから ----------------

        IEnumerator Serve(ServedDish served)
        {
            var review = GuestReview.Make(served, taste);
            LastReview = review;
            busy = true;
            SetFood(1);
            if (dishFood != null) dishFood.Show(served.Dish, served.Doneness);
            PutForkOnRest();
            if (bubble != null) bubble.Hide();
            SetIK(rightIK, 0);
            SetIK(leftIK, 0);
            SetRotationWeight(0);

            // 1. 蓋をした料理が、手前からすべってくる。くまはそわそわ待つ
            Phase = "arrive";
            Play(GuestMotions.SitWaiting);
            if (cloche != null)
            {
                cloche.localPosition = clocheHome;
                cloche.gameObject.SetActive(true);
            }
            yield return SlideDishIn(0.8f);
            if (bubble != null) bubble.Show("わくわく ♪");

            // 2. 料理の写真ができるまで待つ（今は決まった秒数）
            Phase = "waiting";
            yield return new WaitForSeconds(revealSeconds);

            // 3. 蓋が開く
            Phase = "reveal";
            if (bubble != null) bubble.Show(review.DishName != null ? $"わあ！\n{review.DishName}だ！" : "わあ！", review.DishName != null ? 2f : 1.2f);
            if (effects != null) effects.Sparkles();
            Play(GuestMotions.SitIdle, 0.5f);
            yield return LiftCloche(0.7f);
            yield return new WaitForSeconds(0.3f);

            // 4. 食べる：フォークを取って、bites 回口へ運び、フォークを置く
            Phase = "eat";
            var style = StyleOf(review.Mood, bites);
            chewWords = style.Chew;
            if (review.Mood == Mood.Bad && bubble != null) bubble.Show("……", 1.2f); // まずそうなときは、少しためらう
            if (bites > 0)
            {
                meal = new GuestBearMeal(animator, fork, forkTip, forkRest, mouth, food, forkGripPosition, forkGripRotation, dishFood)
                {
                    Pace = style.Pace,
                    Leave = style.Leave,
                };
                yield return meal.Play(style.Bites, SetFood, TakeBite);
                FinishMeal();
            }
            yield return new WaitForSeconds(0.3f);

            // 5. 感想
            Phase = "react";
            Mood mood = review.Mood;
            LastMood = mood;
            // 料理のこと（焼き加減・味・好み）を、1 つずつ話す。そのあと、最後のひとことと点数
            if (review.Lines.Count > 0)
            {
                Play(GuestMotions.Talk, 0.35f);
                foreach (string line in review.Lines)
                {
                    if (bubble != null) bubble.Show(line);
                    if (effects != null && review.LovesSomething && line.EndsWith("だいすき！")) effects.Hearts();
                    yield return new WaitForSeconds(Mathf.Max(secondsPerLine, (bubble != null ? bubble.SpokenSeconds : 0) + 0.3f));
                }
            }
            string motion = review.Motion;
            Play(motion, 0.35f);
            if (bubble != null) bubble.Show($"{review.Verdict}\n{review.Score} てん");
            if (effects != null)
            {
                if (mood == Mood.Happy)
                {
                    effects.Hearts();
                    effects.Sparkles();
                }
                else if (mood == Mood.Bad) effects.Drops();
            }
            float reactSeconds = mood == Mood.Neutral ? 4f : Length(motion, 4f);
            if (bubble != null) reactSeconds = Mathf.Max(reactSeconds, bubble.SpokenSeconds + 0.5f);
            if (motion == GuestMotions.Clap) clapping = StartCoroutine(ClapHands(reactSeconds));
            yield return new WaitForSeconds(reactSeconds);

            // 6. 座って待つ（料理は、次の serve か reset まで、食べ終わった皿のまま）
            Phase = "done";
            Play(GuestMotions.SitIdle, 0.6f);
            yield return new WaitForSeconds(2f);
            if (bubble != null) bubble.Hide();
            busy = false;
            nextFidget = Time.time + Random.Range(fidgetEvery.x, fidgetEvery.y);
            running = null;
        }

        // ---------------- 食べる ----------------

        string chewWords = "もぐもぐ";

        void TakeBite()
        {
            if (bubble != null) bubble.Show(chewWords, 1f);
        }

        void FinishMeal()
        {
            if (meal == null) return;
            meal.Finish();
            meal = null;
            PutForkOnRest();
        }

        void PutForkOnRest()
        {
            if (fork == null || forkRest == null) return;
            fork.SetParent(forkRest, false);
            fork.localPosition = Vector3.zero;
            fork.localRotation = Quaternion.identity;
        }

        static void SetIK(TwoBoneIKConstraint ik, float weight)
        {
            if (ik != null) ik.weight = weight;
        }

        void SetRotationWeight(float weight)
        {
            if (rightIK != null) rightIK.data.targetRotationWeight = weight;
            if (leftIK != null) leftIK.data.targetRotationWeight = weight;
        }

        void SetFood(float left)
        {
            FoodLeft = Mathf.Clamp01(left);
            if (dishFood != null && dishFood.HasPieces)
            {
                dishFood.SetLeft(FoodLeft);
                if (food != null) food.gameObject.SetActive(false);
                return;
            }
            if (food == null) return;
            food.gameObject.SetActive(FoodLeft > 0.001f);
            // 最後の分をすくうときも、高さだけでなく広さがゼロへつながる。
            float breadth = 0.35f * Mathf.Sqrt(FoodLeft) + 0.65f * FoodLeft;
            food.localScale = new Vector3(foodScale.x * breadth, foodScale.y * FoodLeft, foodScale.z * breadth);
        }

        // ---------------- 拍手 ----------------

        /// <summary>
        /// 拍手：両手を IK で胸の前へ寄せ、手のひらを向かい合わせて、1 秒に 2.5 回合わせる。
        /// 拍手の動き（Clap）は、腕と体の間を広げて取り直したので、そのままだと手が合わない（11-30 に絵で見た）
        /// </summary>
        IEnumerator ClapHands(float seconds)
        {
            Transform chest = animator != null ? (animator.GetBoneTransform(HumanBodyBones.UpperChest) ?? animator.GetBoneTransform(HumanBodyBones.Chest)) : null;
            if (chest == null || handTarget == null || leftHandTarget == null) yield break;
            SetRotationWeight(1);
            const float fade = 0.35f, beatsPerSecond = 2.5f;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float weight = Mathf.Min(1, t / fade, (seconds - t) / fade);
                Vector3 right = transform.right, up = transform.up, forward = transform.forward;
                Vector3 center = chest.position + forward * 0.38f + up * 0.12f;
                // 手首の間（手のひらが合うと 7 cm）。開いて閉じるをくり返す
                float open = 0.5f + 0.5f * Mathf.Cos(t * beatsPerSecond * 2 * Mathf.PI);
                float half = (0.07f + 0.16f * open) / 2;
                Vector3 fingers = (up * 0.8f + forward * 0.6f).normalized;
                handTarget.SetPositionAndRotation(center + right * half, Quaternion.LookRotation(-right, fingers));          // 右手のひらは左へ
                leftHandTarget.SetPositionAndRotation(center - right * half, Quaternion.LookRotation(right, fingers));       // 左手のひらは右へ
                SetIK(rightIK, weight);
                SetIK(leftIK, weight);
                yield return null;
            }
            SetIK(rightIK, 0);
            SetIK(leftIK, 0);
            SetRotationWeight(0);
            clapping = null;
        }

        // ---------------- 料理が来る・蓋 ----------------

        IEnumerator SlideDishIn(float seconds)
        {
            if (dish == null) yield break;
            dish.gameObject.SetActive(true);
            Vector3 start = dishHome + new Vector3(0, 0, 0.45f); // 手前（カメラの側）から
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                dish.localPosition = Vector3.Lerp(start, dishHome, Mathf.SmoothStep(0, 1, t / seconds));
                yield return null;
            }
            dish.localPosition = dishHome;
        }

        IEnumerator LiftCloche(float seconds)
        {
            if (cloche == null) yield break;
            Vector3 up = clocheHome + new Vector3(0.25f, 0.35f, -0.05f); // 上へ持ち上げて、横へよける
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                cloche.localPosition = Vector3.Lerp(clocheHome, up, Mathf.SmoothStep(0, 1, t / seconds));
                yield return null;
            }
            cloche.gameObject.SetActive(false);
        }

        // ---------------- 動き ----------------

        /// <summary>
        /// 動きごとの、姿勢の層の重さ（体・頭・足を、座った姿勢へどれだけ引きもどすか）。
        /// だめ出しは前へ大きく乗り出しておしりが浮く、グッドはおしりが 9 cm 浮く、拍手は少し浮く
        /// </summary>
        static float PostureFor(string state)
        {
            switch (state)
            {
                case GuestMotions.Disapproval: return 0.9f;
                case GuestMotions.ThumbsUp: return 0.65f;
                case GuestMotions.Clap: return 0.6f;
                case GuestMotions.Talk: return 0.25f;
                default: return 0f;
            }
        }

        /// <summary>動きを、fade 秒かけて切りかえる</summary>
        void Play(string state, float fade = 0.3f)
        {
            postureTarget = PostureFor(state);
            if (animator == null || !animator.isActiveAndEnabled) return;
            animator.CrossFadeInFixedTime(state, fade, 0, 0f);
        }

        /// <summary>動きの長さ（秒）。見つからなければ fallback</summary>
        float Length(string state, float fallback)
        {
            if (animator == null || animator.runtimeAnimatorController == null) return fallback;
            foreach (var clip in animator.runtimeAnimatorController.animationClips)
            {
                if (clip.name == state) return clip.length;
            }
            return fallback;
        }
    }
}
