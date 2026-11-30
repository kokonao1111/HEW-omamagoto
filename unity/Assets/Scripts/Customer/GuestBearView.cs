using System.Collections;
using Omamagoto.Events;
using UnityEngine;
using UnityEngine.Animations.Rigging;

namespace Omamagoto.Customer
{
    /// <summary>
    /// くまのお客さん（縦のモニター）の流れ（2026-11-30）。
    ///
    ///   待っている間        ：座って待つ。ときどき、そわそわ待つ。フォークはテーブル（皿の右）に置いてある
    ///   serve が届く        ：蓋をした料理がテーブルにすべってくる → そわそわ待つ（料理の写真ができるまで。今は revealSeconds 秒の仮）
    ///   蓋が開く            ：きらきら
    ///   食べる（bites 回）  ：フォークを取る → 手を皿へのばし、口へ運ぶ（飲む動きの「手を口へ運ぶ」所 ＋ IK で皿 → 口）→ 料理が減る・もぐもぐ
    ///                         → 同じ道すじで手を下ろす。食べ終わったら、フォークを置き場にもどす
    ///   感想                ：comment に合わせて 拍手（両手を IK で胸の前で合わせる）・グッド（ハート）／だめ出し（汗）／話す。ふきだしにひとことと点数
    ///   reset               ：はじめに戻る（料理を下げる）
    ///
    /// 表情は Mixamo にないので、ふきだし（SpeechBubble）とエフェクト（ReactionEffects）で出す（ユーザーと決めた）。
    /// 手の IK は Animation Rigging の Two Bone IK（CustomerSceneBuilder が作る）。ここでは、それぞれの重さと目標を動かす。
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
        [SerializeField] Transform cloche;
        [Header("気持ち")]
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
        float nextFidget;
        bool busy;
        float posture, postureTarget;

        /// <summary>今の段階（テスト用）</summary>
        public string Phase { get; private set; } = "idle";
        /// <summary>料理の残り（1 → 0）</summary>
        public float FoodLeft { get; private set; } = 1;
        /// <summary>最後の感想の気持ち（テスト用）</summary>
        public Mood LastMood { get; private set; }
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
        }

        void HandleServe(ScreenEvent e)
        {
            StopRunning();
            running = StartCoroutine(Serve(e.Score ?? 0, e.Comment));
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
        }

        /// <summary>料理を下げて、フォークを置き場にもどし、座って待つ</summary>
        void ResetScene()
        {
            busy = false;
            Phase = "idle";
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
            // 姿勢の層：重さを、なめらかに目標へ
            posture = Mathf.MoveTowards(posture, postureTarget, Time.deltaTime * 2.5f);
            if (animator != null && animator.layerCount > PostureLayer) animator.SetLayerWeight(PostureLayer, posture);

            // 待っている間：ときどき、そわそわする（1 回分の長さだけ）
            if (busy || Time.time < nextFidget) return;
            StartCoroutine(FidgetOnce());
            nextFidget = Time.time + Random.Range(fidgetEvery.x, fidgetEvery.y) + 7f;
        }

        IEnumerator FidgetOnce()
        {
            Play(GuestMotions.SitWaiting);
            yield return new WaitForSeconds(7f); // そわそわ待つ動きの 1 回分
            if (!busy) Play(GuestMotions.SitIdle);
        }

        // ---------------- 料理が届いてから ----------------

        IEnumerator Serve(int score, string comment)
        {
            busy = true;
            SetFood(1);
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
            if (bubble != null) bubble.Show("わあ！", 1.2f);
            if (effects != null) effects.Sparkles();
            Play(GuestMotions.SitIdle, 0.5f);
            yield return LiftCloche(0.7f);
            yield return new WaitForSeconds(0.3f);

            // 4. 食べる：フォークを取って、bites 回口へ運び、フォークを置く
            Phase = "eat";
            yield return PickUpFork();
            for (int i = 0; i < bites; i++)
            {
                yield return Bite(1f - (i + 1f) / bites);
            }
            yield return PutDownFork();
            yield return new WaitForSeconds(0.3f);

            // 5. 感想
            Phase = "react";
            Mood mood = GuestReaction.MoodOf(comment, score);
            LastMood = mood;
            string motion = GuestReaction.Motion(mood, score);
            Play(motion, 0.35f);
            if (bubble != null) bubble.Show($"{GuestReaction.Words(comment, mood)}\n{score} てん");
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

        // ---------------- フォーク ----------------

        /// <summary>右手を置き場のフォークへのばして、手に持つ（持ち方へ 0.25 秒で寄せる）</summary>
        IEnumerator PickUpFork()
        {
            if (fork == null || forkRest == null || handTarget == null)
            {
                yield break;
            }
            Vector3 grab = forkRest.position + Vector3.up * 0.04f;
            yield return MoveHand(grab, grab, 0, 1, 0.55f);
            Transform hand = animator != null ? animator.GetBoneTransform(HumanBodyBones.RightHand) : null;
            if (hand != null)
            {
                fork.SetParent(hand, true);
                yield return BlendLocalPose(fork, forkGripPosition, forkGripRotation, 0.25f);
            }
        }

        /// <summary>右手を置き場へのばして、フォークを置き、手を下ろす（IK をはずす）</summary>
        IEnumerator PutDownFork()
        {
            if (fork == null || forkRest == null || handTarget == null || !HoldsFork)
            {
                Vector3 here = handTarget != null ? handTarget.position : transform.position;
                yield return MoveHand(here, here, CurrentIK(), 0, 0.4f); // IK をはずすだけ
                yield break;
            }
            Vector3 place = forkRest.position + Vector3.up * 0.04f;
            Play(GuestMotions.SitIdle, 0.4f);
            yield return MoveHand(handTarget.position, place, CurrentIK(), 1, 0.6f);
            fork.SetParent(forkRest, true);
            yield return BlendLocalPose(fork, Vector3.zero, Quaternion.identity, 0.2f);
            yield return MoveHand(place, place, 1, 0, 0.45f);
        }

        void PutForkOnRest()
        {
            if (fork == null || forkRest == null) return;
            fork.SetParent(forkRest, false);
            fork.localPosition = Vector3.zero;
            fork.localRotation = Quaternion.identity;
        }

        static IEnumerator BlendLocalPose(Transform target, Vector3 position, Quaternion rotation, float seconds)
        {
            Vector3 fromPosition = target.localPosition;
            Quaternion fromRotation = target.localRotation;
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float p = Mathf.SmoothStep(0, 1, t / seconds);
                target.localPosition = Vector3.Lerp(fromPosition, position, p);
                target.localRotation = Quaternion.Slerp(fromRotation, rotation, p);
                yield return null;
            }
            target.localPosition = position;
            target.localRotation = rotation;
        }

        // ---------------- 食べる ----------------

        /// <summary>
        /// ひと口：手を皿の料理へのばし、手を口へ運ぶ動き（EatUp）に合わせて目標を皿 → 口へ動かす。
        /// 口に着いたら料理を減らして、もぐもぐ。手を下ろす動き（EatDown ＝ EatUp を逆に流す）で、目標を口 → 皿へもどす
        /// </summary>
        IEnumerator Bite(float leftAfter)
        {
            Vector3 foodTop = FoodTop();
            Vector3 mouthPoint = mouth != null ? mouth.position : foodTop;
            // 皿へ手をのばす（フォークの先を、料理の上へ）
            yield return MoveHand(handTarget != null ? handTarget.position : foodTop, HandGoal(foodTop), CurrentIK(), 1, 0.45f);
            yield return Follow(foodTop, foodTop, 0.15f); // すくう

            // 口へ運ぶ（フォークの先を、料理 → 口へ）
            Play(GuestMotions.EatUp, 0.15f);
            float upSeconds = Length(GuestMotions.EatUp, 1.33f);
            yield return Follow(foodTop, mouthPoint, upSeconds, () => mouth != null ? mouth.position : foodTop);

            SetFood(leftAfter);
            if (bubble != null) bubble.Show("もぐもぐ", 1.0f);
            yield return Follow(mouthPoint, mouthPoint, 0.8f, () => mouth != null ? mouth.position : foodTop); // かむ間は、口に

            // 手を下ろす（口へ運ぶ動きを逆に流す。終わりから始める）。フォークの先を、口 → 料理へもどす
            Play(GuestMotions.EatDown, 0.15f, startAt: 1f);
            yield return Follow(mouth != null ? mouth.position : foodTop, foodTop, Length(GuestMotions.EatUp, 1.33f));
        }

        /// <summary>
        /// seconds 秒かけて、フォークの先を from → to へ動かす（毎フレーム、手の目標を合わせ直す）。
        /// liveTo を渡すと、行き先をそのつど読み直す（口は頭と一緒に動くため）
        /// </summary>
        IEnumerator Follow(Vector3 from, Vector3 to, float seconds, System.Func<Vector3> liveTo = null)
        {
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float p = Mathf.SmoothStep(0, 1, t / seconds);
                Vector3 goal = Vector3.Lerp(from, liveTo != null ? liveTo() : to, p);
                if (handTarget != null) handTarget.position = HandGoal(goal);
                yield return null;
            }
        }

        /// <summary>
        /// フォークの先を tipGoal に合わせるための、手（手首）の位置。
        /// 今の手から歯の先までのずれを引く（手の向きは動きのままなので、毎フレーム計算し直す）。フォークを持っていなければ、そのまま
        /// </summary>
        Vector3 HandGoal(Vector3 tipGoal)
        {
            if (!HoldsFork || forkTip == null || animator == null) return tipGoal;
            Transform hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            return hand != null ? tipGoal - (forkTip.position - hand.position) : tipGoal;
        }

        /// <summary>右手の目標を from → to に、IK の重さを weightFrom → weightTo に、seconds 秒で動かす</summary>
        IEnumerator MoveHand(Vector3 from, Vector3 to, float weightFrom, float weightTo, float seconds)
        {
            for (float t = 0; t < seconds; t += Time.deltaTime)
            {
                float p = Mathf.SmoothStep(0, 1, t / seconds);
                if (handTarget != null) handTarget.position = Vector3.Lerp(from, to, p);
                SetIK(rightIK, Mathf.Lerp(weightFrom, weightTo, p));
                yield return null;
            }
            if (handTarget != null) handTarget.position = to;
            SetIK(rightIK, weightTo);
        }

        float CurrentIK() => rightIK != null ? rightIK.weight : 0;

        static void SetIK(TwoBoneIKConstraint ik, float weight)
        {
            if (ik != null) ik.weight = weight;
        }

        void SetRotationWeight(float weight)
        {
            if (rightIK != null) rightIK.data.targetRotationWeight = weight;
            if (leftIK != null) leftIK.data.targetRotationWeight = weight;
        }

        Vector3 FoodTop()
        {
            if (food == null) return transform.position;
            var renderer = food.GetComponentInChildren<Renderer>();
            if (renderer == null || !food.gameObject.activeInHierarchy) return food.position;
            Bounds b = renderer.bounds;
            return new Vector3(b.center.x, b.max.y + 0.01f, b.center.z);
        }

        void SetFood(float left)
        {
            FoodLeft = Mathf.Clamp01(left);
            if (food == null) return;
            food.gameObject.SetActive(FoodLeft > 0.001f);
            // 山の高さと広さを減らす（広さは、なくなる前に少しだけ残す）
            food.localScale = new Vector3(foodScale.x * Mathf.Lerp(0.35f, 1, FoodLeft), foodScale.y * FoodLeft, foodScale.z * Mathf.Lerp(0.35f, 1, FoodLeft));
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

        /// <summary>動きを、fade 秒かけて切りかえる。startAt は始める所（0〜1。逆に流す動きは 1 から）</summary>
        void Play(string state, float fade = 0.3f, float startAt = 0f)
        {
            postureTarget = PostureFor(state);
            if (animator == null || !animator.isActiveAndEnabled) return;
            // 手を下ろす動きは、口へ運ぶ動きを逆に流したもの（長さは同じ）
            string clip = state == GuestMotions.EatDown ? GuestMotions.EatUp : state;
            animator.CrossFadeInFixedTime(state, fade, 0, startAt * Length(clip, 0f));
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
