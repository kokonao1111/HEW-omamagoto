using System;
using System.Collections;
using UnityEngine;

namespace Omamagoto.Customer
{
    /// <summary>
    /// 座ったまま食べる一連のしぐさ。フォークの歯先を先に決め、柄を握る手首とひじを逆算する。
    /// 位置と向きはくま基準（右が +X、上が +Y、正面が +Z）。長さはメートル、角度は度。
    /// </summary>
    internal sealed class GuestBearMeal
    {
        readonly Transform root, hips, spine, chest, neck, head, shoulder, upper, elbow, hand;
        readonly Transform fork, tip, rest, mouth, food;
        // 皿の上の料理が、入れた野菜の 3D のとき（2026-12-21）。すくう所・ひとくち・最後の一口は、こちらのピースを使う
        readonly DishFoodView dishFood;
        /// <summary>動きの速さ（1 = ふつう。おいしいと、はやく食べる。2026-12-21）</summary>
        public float Pace = 1f;
        /// <summary>皿に残す割合（0 = 全部食べる。まずいとき。2026-12-21）。残すときは、最後も一部分だけすくう</summary>
        public float Leave = 0f;
        readonly Transform[] bones;
        readonly Quaternion[] animated;
        readonly Vector3 seated, grip, release, restScale, originalMouth;
        readonly bool correctedMouth;
        readonly GuestBearFace face;
        readonly float tineLength, upperLength, lowerLength;
        static readonly Vector3 MorselPoint = new Vector3(0, -0.012f, 0.004f);
        static readonly Quaternion MorselAngle = Quaternion.AngleAxis(90, Vector3.right);
        Transform morsel;
        Vector3 pickupPosition, pickupScale;
        Quaternion pickupRotation;
        float pickup, pickupPortion;
        bool movingWholePortion;
        Vector3 hipsBefore;
        bool posed;
        Pose pose;

        // 口に運ぶときは歯先の座標に「今のコマの口の位置 × follow」を加える。
        // 頭を傾けても、すくい始めに記録した古い口の位置へ向かわない。
        struct Pose
        {
            public Vector3 point, axis;
            public float follow, arm, reach, lean, nod, turn, tilt, carry, portion;
            public float jaw, cheek, smile, blink, down, glance, brow;
        }

        public GuestBearMeal(Animator animator, Transform fork, Transform tip, Transform rest,
            Transform mouth, Transform food, Vector3 gripPosition, Quaternion gripRotation, DishFoodView dishFood = null)
        {
            this.dishFood = dishFood;
            this.fork = fork;
            this.tip = tip;
            this.rest = rest;
            this.mouth = mouth;
            this.food = food;

            if (animator == null || !animator.isActiveAndEnabled || !animator.isInitialized || !animator.isHuman ||
                fork == null || tip == null || rest == null || mouth == null || food == null) return;

            root = animator.transform;
            hips = animator.GetBoneTransform(HumanBodyBones.Hips);
            spine = animator.GetBoneTransform(HumanBodyBones.Spine);
            chest = animator.GetBoneTransform(HumanBodyBones.UpperChest) ?? animator.GetBoneTransform(HumanBodyBones.Chest);
            neck = animator.GetBoneTransform(HumanBodyBones.Neck);
            head = animator.GetBoneTransform(HumanBodyBones.Head);
            shoulder = animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            upper = animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            elbow = animator.GetBoneTransform(HumanBodyBones.RightLowerArm);
            hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            if (hips == null || spine == null || head == null || upper == null || elbow == null || hand == null) return;

            upperLength = Vector3.Distance(upper.position, elbow.position);
            lowerLength = Vector3.Distance(elbow.position, hand.position);
            tineLength = Vector3.Distance(fork.position, tip.position);
            if (upperLength < 0.001f || lowerLength < 0.001f || tineLength < 0.001f) return;

            bones = new[] { hips, spine, chest, neck, head, shoulder, upper, elbow, hand };
            animated = new Quaternion[bones.Length];
            // 既存の曲面座面に腰を預ける分。手を伸ばす間に 12 mm 沈み、手を離しながら元の高さに戻す。
            // 親の軸とスケールに左右されないよう、実際の下方向の長さを親の座標に直す。
            seated = hips.localPosition - hips.parent.InverseTransformVector(root.up * 0.012f);
            restScale = fork.localScale;
            // このくまの頭の座標系で、テクスチャの笑い口の中央を計測。
            // 元の目印はあごにある。調整済みのシーンでは作者が決めた場所をそのまま使う。
            originalMouth = mouth.localPosition;
            correctedMouth = mouth.parent == head &&
                Vector3.Distance(originalMouth, new Vector3(0.0284f, -0.00044f, 0.26925f)) < 0.003f;
            face = GuestBearFace.Find(root, head);
#if UNITY_EDITOR
            if (correctedMouth && face == null)
                Debug.LogWarning("くまの表情が未登録です。停止後に「Omamagoto → くまの表情を更新」を実行してください。");
#endif

            // 手の +Y が指先、+Z が手のひら。天板では指を曲げた部分から柄に触れ、持ち上げながら握る。
            grip = gripPosition + gripRotation * new Vector3(-0.032f, 0, 0.057f);
            release = gripRotation * new Vector3(0, 0, 0.070f);
            MakeMorsel();
        }

        // 皿の模型を小さく使って、何を口に運んでいるかが分かるようにする。元の模型・色は変えない。
        void MakeMorsel()
        {
            if (UsesPieces)
            {
                morsel = dishFood.MakeMorsel(tip, MorselPoint, MorselAngle);
                if (morsel != null) morsel.gameObject.SetActive(false);
                return;
            }
            var mesh = food.GetComponent<MeshFilter>();
            var surface = food.GetComponent<MeshRenderer>();
            if (mesh == null || surface == null || mesh.sharedMesh == null || surface.sharedMaterial == null) return;
            morsel = new GameObject("ひとくち").transform;
            morsel.SetParent(tip, false);
            morsel.SetLocalPositionAndRotation(MorselPoint, MorselAngle);
            morsel.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh.sharedMesh;
            morsel.gameObject.AddComponent<MeshRenderer>().sharedMaterial = surface.sharedMaterial;
            morsel.gameObject.SetActive(false);
        }

        public IEnumerator Play(int bites, Action<float> setPlate, Action takeBite)
        {
            // 体や道具がない簡易シーンでも、料理の減り方と感想への受け渡しは同じ。
            if (bones == null)
            {
                for (int i = 1; i <= bites; i++)
                {
                    yield return new WaitForSeconds(1.1f);
                    setPlate(1f - (float)i / bites);
                    takeBite();
                    yield return new WaitForSeconds(1f);
                }
                yield break;
            }

            var onTable = new Pose
            {
                point = root.InverseTransformPoint(tip.position),
                axis = root.InverseTransformDirection(rest.up),
                arm = 1, reach = 1, lean = 11, nod = 8, turn = 9, tilt = -3,
                down = 1, glance = 0.82f, brow = 0.18f
            };
            pose = new Pose { point = onTable.point, axis = onTable.axis };
            // まず置き場を見る。手は少し遅れて、天板の上から柄へ。
            yield return Move(onTable, 0.72f, Vector3.zero);
            fork.SetParent(hand, true);

            // 皿からフォークへ移せる食べ物がないときは、皿の表示を減らさない。
            bool canPickUp = morsel != null;
            for (int i = 0; i < bites; ++i)
            {
                // 最後だけゆっくり味わう。設定が 3 口以外でも、終わる前に飲み込みの芝居を入れない。
                bool last = i == bites - 1;
                bool small = !last && i % 2 == 1;
                var bounds = FoodBounds();
                Vector3 top = root.InverseTransformPoint(bounds.center + root.up * bounds.extents.y);

                // 一口目は右手を大きく回す。二口目は反対側を小さく、最後は真ん中の残りを寄せる。
                var ready = new Pose
                {
                    point = top + (small ? new Vector3(0.016f, 0.059f, 0.028f) :
                        last ? new Vector3(0.057f, 0.078f, -0.008f) : new Vector3(0.045f, 0.085f, 0.022f)),
                    axis = new Vector3(-0.5f, -0.26f, 0.82f).normalized,
                    arm = 1, reach = 0.87f, lean = 9, nod = small ? 8 : 10, turn = small ? 0 : 3,
                    tilt = small ? -5 : last ? 6 : 2, down = 0.94f, glance = small ? -0.13f : 0.33f,
                    brow = last ? 0.46f : 0.25f, smile = 0.10f
                };
                yield return Move(ready, small ? 0.45f : last ? 0.60f : 0.50f,
                    small ? new Vector3(0.022f, 0.040f, 0) : new Vector3(0.035f, 0.059f, 0));

                // 皿の高さを毎回取り直す。山が小さくなっても食器の底を突かない。
                var scoop = ready;
                scoop.point = top + new Vector3(small ? -0.012f : 0.008f,
                    -Mathf.Min(0.009f, bounds.extents.y * 0.45f), last ? -0.006f : 0);
                scoop.axis = new Vector3(-0.51f, -0.52f, 0.69f).normalized;
                scoop.lean = 11;
                scoop.nod = last ? 14 : 12;
                scoop.reach = 1;
                scoop.down = 1;
                scoop.glance = small ? -0.12f : 0.08f;
                scoop.brow = 0.03f;
                yield return Move(scoop, small ? 0.31f : last ? 0.46f : 0.37f,
                    new Vector3(-0.01f, -0.008f, -0.015f));

                var gathered = scoop;
                gathered.point += new Vector3(small ? 0.009f : -0.006f, 0.012f, 0.016f);
                gathered.axis = new Vector3(-0.61f, -0.26f, 0.75f).normalized;
                gathered.portion = canPickUp ? (small ? 0.72f : last ? 0.90f : 1) : 0;
                gathered.brow = 0.36f;
                gathered.smile = 0.18f;
                float eatShare = 1f - Mathf.Clamp01(Leave);
                float before = 1f - eatShare * i / bites;
                float after = 1f - eatShare * (i + 1f) / bites;
                Action<float> transfer = null;
                if (canPickUp)
                {
                    if (last && Leave <= 0f)
                    {
                        // 最後は全部をすくう。皿の上の山と同じ位置・向き・大きさで一口を表示し、
                        // 歯先が持ち上がるのに合わせてその一つをフォーク上へ運ぶ。途中で二つに分けない。
                        if (!UsesPieces || !dishFood.TryLastPiece(out pickupPosition, out pickupRotation, out pickupScale))
                        {
                            pickupPosition = food.position;
                            pickupRotation = food.rotation;
                            pickupScale = food.lossyScale;
                        }
                        pickup = 0;
                        pickupPortion = gathered.portion;
                        movingWholePortion = true;
                        setPlate(0);
                        transfer = p => pickup = p;
                    }
                    else
                    {
                        // 一部分だけをすくうときは、フォークに載るのと同じ割合で皿が減る。
                        transfer = p => setPlate(Mathf.Lerp(before, after, p));
                    }
                }
                yield return Move(gathered, last ? 0.31f : 0.17f, Vector3.zero, transfer);
                movingWholePortion = false;

                if (last)
                {
                    // 最後のひとさじに目を落とす。食べる前に一瞬手を緩め、首を反対へ傾ける。
                    var peek = gathered;
                    peek.point += new Vector3(0.066f, 0.157f, -0.040f);
                    peek.axis = new Vector3(-0.78f, -0.02f, 0.62f).normalized;
                    peek.carry = 0.32f;
                    peek.reach = 0.85f;
                    peek.lean = 7;
                    peek.nod = 12;
                    peek.turn = 6;
                    peek.tilt = -5;
                    peek.glance = 0.54f;
                    peek.brow = 0.72f;
                    peek.smile = 0.38f;
                    yield return Move(peek, 0.46f, new Vector3(0.006f, 0.016f, 0.012f));
                }

                // 顔もフォークを迎えに行く。口に着いたらフォークの分だけ食べる。
                var bite = new Pose
                {
                    follow = 1, arm = 1, reach = 0.63f, lean = small ? 4 : last ? 5 : 7,
                    nod = small ? 4 : last ? 6 : 7, turn = small ? 3 : last ? 5 : 7,
                    tilt = small ? 6 : last ? -2 : -5, carry = 1, portion = gathered.portion,
                    jaw = small ? 0.66f : last ? 0.90f : 1, down = 0.62f,
                    brow = small ? 0.48f : 0.80f, smile = 0.20f, blink = 0.06f,
                    axis = new Vector3(-0.885f, 0.455f, -0.085f).normalized
                };
                Vector3 lift = small ? new Vector3(0.023f, 0.012f, 0.029f) :
                    last ? new Vector3(0.034f, 0.026f, 0.038f) : new Vector3(0.065f, 0.028f, 0.055f);
                yield return Move(bite, small ? 0.74f : last ? 0.82f : 0.83f, lift);
                bite.portion = 0;
                bite.nod += small ? 1 : 2;
                bite.jaw = 0;
                bite.down = small ? 0.50f : 0.10f;
                bite.brow = 0.30f;
                bite.smile = 0.48f;
                bite.blink = small ? 0.24f : 1;
                bite.cheek = small ? 0.47f : 0.72f;
                yield return Move(bite, small ? 0.13f : last ? 0.21f : 0.16f, Vector3.zero);
                takeBite();

                // 二口目は手を皿の近くまで下ろす。最後は目を閉じたまま、手の力を抜く。
                var chew = new Pose
                {
                    point = onTable.point + (small ? new Vector3(-0.065f, 0.184f, -0.238f) :
                        last ? new Vector3(-0.021f, 0.233f, -0.277f) : new Vector3(-0.055f, 0.26f, -0.305f)),
                    axis = new Vector3(-0.82f, 0.13f, 0.56f).normalized,
                    arm = 1, reach = small ? 0.50f : 0.38f, lean = small ? 4 : 1,
                    nod = small ? 2 : last ? -6 : -3, turn = small ? -2 : 2, tilt = small ? -3 : last ? 7 : 3,
                    carry = 0.74f, smile = small ? 0.44f : last ? 0.76f : 0.59f,
                    blink = last ? 1 : 0.10f, down = small ? 0.46f : 0.11f,
                    brow = 0.35f, cheek = small ? 0.22f : 0.36f
                };
                yield return Move(chew, small ? 0.51f : last ? 0.67f : 0.57f,
                    new Vector3(0.057f, 0.026f, 0.056f));
                yield return Chew(chew, small, last);
            }

            // 皿をまたがず、置き場の真上からそっと下ろす。
            var hover = onTable;
            hover.point += Vector3.up * 0.075f;
            yield return Move(hover, 0.59f, new Vector3(0.065f, 0.025f, -0.012f));
            yield return Move(onTable, 0.25f, Vector3.zero);
            fork.SetParent(rest, false);
            fork.SetLocalPositionAndRotation(Vector3.zero, Quaternion.identity);
            fork.localScale = restScale;
            yield return Move(new Pose { point = onTable.point, axis = onTable.axis }, 0.56f, Vector3.zero);
        }

        static float Ease(float t) => Mathf.SmoothStep(0, 1, t);

        bool UsesPieces => dishFood != null && dishFood.HasPieces;

        /// <summary>皿の上の料理の範囲（ピースがあればピース、なければ仮の山）</summary>
        Bounds FoodBounds()
        {
            if (UsesPieces && dishFood.TryVisibleBounds(out Bounds pieces)) return pieces;
            var surface = food.GetComponentInChildren<Renderer>();
            return surface != null ? surface.bounds : new Bounds(food.position, Vector3.zero);
        }

        IEnumerator Move(Pose to, float seconds, Vector3 arc, Action<float> transfer = null)
        {
            seconds /= Mathf.Max(0.2f, Pace);
            Pose from = pose;
            for (float time = 0; time < seconds; time += Time.deltaTime)
            {
                float t = time / seconds;
                float p = Ease(t);
                float gaze = Ease(t * 1.25f);
                float arm = from.arm < to.arm ? Ease((t - 0.13f) / 0.87f) : p;
                pose.point = Vector3.Lerp(from.point, to.point, p) + arc * (4 * p * (1 - p));
                pose.follow = Mathf.Lerp(from.follow, to.follow, p);
                pose.axis = Vector3.Slerp(from.axis, to.axis, p);
                pose.arm = Mathf.Lerp(from.arm, to.arm, arm);
                pose.reach = Mathf.Lerp(from.reach, to.reach, p);
                pose.lean = Mathf.Lerp(from.lean, to.lean, p);
                pose.nod = Mathf.Lerp(from.nod, to.nod, gaze);
                pose.turn = Mathf.Lerp(from.turn, to.turn, gaze);
                pose.tilt = Mathf.Lerp(from.tilt, to.tilt, gaze);
                pose.carry = Mathf.Lerp(from.carry, to.carry, p);
                pose.portion = Mathf.Lerp(from.portion, to.portion, p);
                // 口はフォークが近づいてから開ける。ひと口を味わう間だけ、まぶたを少し遅れて開く。
                float open = to.follow > from.follow ? Ease((t - 0.43f) / 0.36f) : p;
                float lid = from.follow > to.follow ? Ease((t - 0.22f) / 0.40f) : p;
                pose.jaw = Mathf.Lerp(from.jaw, to.jaw, open);
                pose.cheek = Mathf.Lerp(from.cheek, to.cheek, p);
                pose.smile = Mathf.Lerp(from.smile, to.smile, p);
                pose.blink = from.arm < to.arm ? Bump(t, 0.37f, 0.145f) : Mathf.Lerp(from.blink, to.blink, lid);
                pose.down = Mathf.Lerp(from.down, to.down, p);
                pose.glance = Mathf.Lerp(from.glance, to.glance, p);
                pose.brow = Mathf.Lerp(from.brow, to.brow, p);
                transfer?.Invoke(p);
                yield return null;
            }
            pose = to;
            transfer?.Invoke(1);
            yield return null; // 最後の姿勢を LateUpdate で一度解いてから、持ち替えや料理の更新へ。
        }

        IEnumerator Chew(Pose restPose, bool small, bool last)
        {
            float seconds = (small ? 0.69f : last ? 1.48f : 0.90f) / Mathf.Max(0.2f, Pace);
            for (float time = 0; time < seconds; time += Time.deltaTime)
            {
                float t = time / seconds;
                pose = restPose;
                float chew;
                if (small)
                {
                    // 小さく二度。噛んでいるうちに目だけ先に次の一口を探す。
                    chew = 0.70f * Bump(t, 0.23f, 0.20f) + 0.51f * Bump(t, 0.62f, 0.21f);
                    pose.jaw = 0.21f * Bump(t, 0.12f, 0.12f) + 0.14f * Bump(t, 0.49f, 0.14f);
                    pose.tilt -= 2.5f * chew;
                    pose.glance = -0.53f * Bump(t, 0.38f, 0.34f);
                    pose.down += 0.50f * Ease((t - 0.55f) / 0.35f);
                    pose.nod += 3.5f * Ease((t - 0.64f) / 0.36f);
                }
                else if (last)
                {
                    // 目を閉じて味わい、あごが上がってから、ゆっくりこくん。飲み込んでから目を開く。
                    chew = Bump(t, 0.16f, 0.15f) + 0.78f * Bump(t, 0.47f, 0.17f);
                    pose.jaw = 0.28f * Bump(t, 0.08f, 0.08f) + 0.19f * Bump(t, 0.36f, 0.12f);
                    float savor = Bump(t, 0.65f, 0.25f);
                    float swallow = Bump(t, 0.84f, 0.15f);
                    pose.nod += -4.6f * savor + 6.8f * swallow;
                    pose.tilt += 2 * savor - 4 * Ease((t - 0.63f) / 0.37f);
                    pose.blink = 1 - 0.85f * Ease((t - 0.83f) / 0.17f);
                    pose.smile += 0.20f * savor;
                    pose.brow += 0.19f * swallow;
                    pose.cheek *= 1 - 0.74f * Ease((t - 0.75f) / 0.20f);
                }
                else
                {
                    // 最初は大きくぱくっと。目を開けて、頬を弾ませながら三度噛む。
                    chew = Bump(t, 0.19f, 0.18f) + 0.74f * Bump(t, 0.48f, 0.15f)
                        + 0.46f * Bump(t, 0.77f, 0.14f);
                    pose.jaw = 0.29f * Bump(t, 0.10f, 0.10f) + 0.21f * Bump(t, 0.38f, 0.11f)
                        + 0.14f * Bump(t, 0.67f, 0.10f);
                    pose.tilt += 3.0f * chew;
                    pose.blink += 0.23f * chew;
                    pose.glance = 0.35f * Bump(t, 0.43f, 0.33f);
                    pose.turn += 2.8f * Bump(t, 0.54f, 0.40f);
                }
                // あごのあとから頬・頭が追いつく。次の動きには最後の表情と視線を引き継ぐ。
                pose.nod += (last ? 3.8f : 5.2f) * chew;
                pose.lean += 1.4f * chew;
                pose.point -= Vector3.up * (0.009f * chew);
                pose.cheek += 0.53f * chew;
                pose.smile = Mathf.Min(1, pose.smile + 0.23f * chew);
                pose.brow += 0.13f * chew;
                yield return null;
            }
        }

        static float Bump(float t, float peak, float width) => Ease(1 - Mathf.Abs(t - peak) / width);

        public void Apply()
        {
            if (bones == null || hand == null) return;
            hipsBefore = hips.localPosition;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null) animated[i] = bones[i].localRotation;
            posed = true;

            Vector3 right = root.right, up = root.up, front = root.forward;
            // 座面を動かさず、腰より上だけで近づく。首と頭に動きを分ける。
            hips.localPosition = Vector3.Lerp(hipsBefore, seated, pose.arm);
            Turn(spine, right, pose.lean * (chest != null ? 0.67f : 1));
            Turn(chest, right, pose.lean * 0.33f);
            Turn(neck, right, pose.nod * 0.45f);
            Turn(head, right, pose.nod * (neck != null ? 0.55f : 1));
            Turn(head, up, pose.turn);
            Turn(head, front, pose.tilt);
            Turn(shoulder, up, -21 * pose.reach);

            face?.Apply(pose.jaw, pose.cheek, pose.smile, pose.blink, pose.down, pose.glance, pose.brow);
            if (correctedMouth)
            {
                float jaw = face != null ? pose.jaw : 0;
                mouth.localPosition = new Vector3(0.010f, 0.048f - 0.010f * jaw, 0.305f - 0.004f * jaw);
            }
            Vector3 target = root.TransformPoint(pose.point + pose.follow * root.InverseTransformPoint(mouth.position));
            Vector3 axis = root.TransformDirection(pose.axis).normalized;
            Vector3 handle = target - axis * tineLength;
            float height = Vector3.Dot(handle - rest.position, up);
            Vector3 contact = grip + release * (1 - Ease((height - 0.005f) / 0.108f));
            SolveArm(handle, axis, right, up, front, contact);

            if (fork.parent == hand)
            {
                // 柄の中心は手のひらに固定したまま、すくうときと運ぶときで傾きを変える。
                fork.localPosition = contact;
                fork.rotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(up, axis), axis);
            }
            if (morsel != null)
            {
                bool visible = movingWholePortion || pose.portion > 0.001f;
                if (morsel.gameObject.activeSelf != visible) morsel.gameObject.SetActive(visible);
                if (movingWholePortion)
                {
                    Vector3 size = tip.lossyScale;
                    var plateSize = new Vector3(pickupScale.x / size.x, pickupScale.y / size.y, pickupScale.z / size.z);
                    // 集め終わるコマは、以降の通常の持ち方と同じ位置に着地させる。
                    morsel.SetPositionAndRotation(Vector3.Lerp(pickupPosition, tip.TransformPoint(MorselPoint), pickup),
                        Quaternion.Slerp(pickupRotation, tip.rotation * MorselAngle, pickup));
                    morsel.localScale = Vector3.Lerp(plateSize,
                        new Vector3(0.31f, 0.51f, 0.31f) * pickupPortion, pickup);
                }
                else if (visible)
                {
                    morsel.SetLocalPositionAndRotation(MorselPoint, MorselAngle);
                    morsel.localScale = new Vector3(0.31f, 0.51f, 0.31f) * pose.portion;
                }
            }
        }

        static void Turn(Transform joint, Vector3 axis, float degrees)
        {
            if (joint != null) joint.rotation = Quaternion.AngleAxis(degrees, axis) * joint.rotation;
        }

        void SolveArm(Vector3 handle, Vector3 axis, Vector3 right, Vector3 up, Vector3 front, Vector3 contact)
        {
            if (pose.arm <= 0) return;
            // 手首が決まるとひじが決まり、ひじの向きで握り位置が少し動く。数回寄せて同じコマで合わせる。
            Vector3 palm = Vector3.Slerp(-up, -right, pose.carry * 0.86f);
            Vector3 pole = (right * 1.45f - up * 0.86f - front * 0.18f).normalized;
            Vector3 offset = Vector3.Scale(contact, hand.lossyScale);
            Vector3 wrist = handle - palm * offset.z - front * offset.y;
            Quaternion hold = hand.rotation;
            for (int i = 0; i < 4; i++)
            {
                Vector3 fore = (wrist - ElbowAt(wrist, pole)).normalized;
                Vector3 fingers = Vector3.RotateTowards(fore, axis, 26f * Mathf.Deg2Rad, 0);
                hold = Quaternion.LookRotation(Vector3.ProjectOnPlane(palm, fingers), fingers);
                wrist = handle - hold * offset;
            }

            // 取る・離すときは、ひじを張ったまま手を少し上へ逃がす。
            float w = pose.arm;
            Vector3 goal = Vector3.Lerp(hand.position, wrist, w)
                + (up * 0.075f + right * 0.041f) * (4 * w * (1 - w));
            // 上腕を伸ばし切る手前で鎖骨から補う。腕の長さを変えて帳尻を合わせない。
            if (shoulder != null)
            {
                Vector3 collar = upper.position - shoulder.position;
                Vector3 aim = goal - shoulder.position;
                float reach = upperLength + lowerLength - 0.016f;
                float cos = (collar.sqrMagnitude + aim.sqrMagnitude - reach * reach) /
                    Mathf.Max(0.0001f, 2 * collar.magnitude * aim.magnitude);
                float extra = Vector3.Angle(collar, aim) - Mathf.Acos(Mathf.Clamp(cos, -1, 1)) * Mathf.Rad2Deg;
                if (extra > 0) Turn(shoulder, Vector3.Cross(collar, aim).normalized, Mathf.Min(20, extra) * w);
            }

            Vector3 oldBend = Vector3.ProjectOnPlane(elbow.position - upper.position, hand.position - upper.position);
            Vector3 hint = Vector3.Slerp(oldBend.normalized, pole, w);
            Vector3 bend = ElbowAt(goal, hint);
            upper.rotation = Quaternion.FromToRotation(elbow.position - upper.position, bend - upper.position) * upper.rotation;
            Vector3 forearm = goal - elbow.position;
            elbow.rotation = Quaternion.FromToRotation(hand.position - elbow.position, forearm) * elbow.rotation;
            // ひねりを手首だけに集めず、前腕にも分ける。
            Vector3 a = Vector3.ProjectOnPlane(hand.forward, forearm);
            Vector3 b = Vector3.ProjectOnPlane(hold * Vector3.forward, forearm);
            float twist = Vector3.SignedAngle(a, b, forearm);
            Turn(elbow, forearm.normalized, Mathf.Clamp(0.67f * twist, -65, 65) * w);
            hand.rotation = Quaternion.Slerp(hand.rotation, hold, w);
        }

        // 上腕・前腕・肩から手首を結ぶ線で作る三角形。ひじの曲がる面はおなかの外へ。
        Vector3 ElbowAt(Vector3 wrist, Vector3 hint)
        {
            Vector3 span = wrist - upper.position;
            float distance = Mathf.Clamp(span.magnitude, Mathf.Abs(upperLength - lowerLength) + 0.004f,
                upperLength + lowerLength - 0.002f);
            Vector3 line = span.normalized;
            float along = (upperLength * upperLength - lowerLength * lowerLength + distance * distance) / (2 * distance);
            float radius = Mathf.Sqrt(Mathf.Max(0, upperLength * upperLength - along * along));
            return upper.position + line * along + Vector3.ProjectOnPlane(hint, line).normalized * radius;
        }

        // 途中で料理を下げても次の注文や拍手に補正を残さない。
        public void Restore()
        {
            if (!posed) return;
            if (hips != null) hips.localPosition = hipsBefore;
            for (int i = 0; i < bones.Length; i++)
                if (bones[i] != null) bones[i].localRotation = animated[i];
            posed = false;
        }

        public void Finish()
        {
            Restore();
            face?.Finish();
            if (correctedMouth && mouth != null) mouth.localPosition = originalMouth;
            if (fork != null && bones != null) fork.localScale = restScale;
            if (morsel == null) return;
            morsel.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(morsel.gameObject);
        }
    }
}
