using System.Collections.Generic;
using UnityEngine;

namespace Omamagoto.Kitchen
{
    /// <summary>
    /// カメラで追う野菜の接触を、フライパンの中心からの相対位置で解く。
    /// パンの移動はそのまま伝え、野菜の動きだけを減衰させる。パン本体には力を加えない。
    /// </summary>
    sealed class PanContacts
    {
        // PanView.BuildPhysicsShape の傾いた壁の内面。底の高さで約 67.6 mm。
        const float FloorRadius = 0.067f;
        const float Gap = 0.0003f;

        sealed class Piece
        {
            public Transform Shape;
            public BoxCollider Box;
            public Vector2 Position, Velocity, Right, Forward, Half;
            public Vector3 CenterOffset;
            public Quaternion LevelRotation;
            public float Height, Bottom, FallSpeed;

            public float Reach(Vector2 axis) =>
                Half.x * Mathf.Abs(Vector2.Dot(Right, axis)) + Half.y * Mathf.Abs(Vector2.Dot(Forward, axis));

            // 中心から最遠の角までが円内に入る、希望位置に最も近い位置。
            public Vector2 Limit(Vector2 position)
            {
                Vector2 local = new Vector2(Vector2.Dot(position, Right), Vector2.Dot(position, Forward));
                Vector2 corner = new Vector2(Mathf.Abs(local.x), Mathf.Abs(local.y)) + Half;
                if (corner.sqrMagnitude <= FloorRadius * FloorRadius) return position;
                if (Half.sqrMagnitude >= FloorRadius * FloorRadius) return Vector2.zero;
                corner = corner.normalized * FloorRadius;
                if (corner.x < Half.x)
                    corner = new Vector2(Half.x, Mathf.Sqrt(FloorRadius * FloorRadius - Half.x * Half.x));
                if (corner.y < Half.y)
                    corner = new Vector2(Mathf.Sqrt(FloorRadius * FloorRadius - Half.y * Half.y), Half.y);
                corner -= Half;
                return Right * (Mathf.Sign(local.x) * corner.x) + Forward * (Mathf.Sign(local.y) * corner.y);
            }
        }

        readonly Dictionary<Transform, Piece> tracked = new Dictionary<Transform, Piece>();
        readonly List<Piece> active = new List<Piece>();

        public void Forget(Transform shape) => tracked.Remove(shape);
        public void Clear()
        {
            foreach (var p in tracked.Values)
                if (p.Shape != null) p.Shape.rotation = p.LevelRotation;
            tracked.Clear();
        }

        // カメラの向きと接触の計算は水平面上で行う。前フレームの傾きを重ねない。
        public void RestoreLevel(Transform shape)
        {
            if (tracked.TryGetValue(shape, out var p)) shape.rotation = p.LevelRotation;
        }
        public void BeginFrame() => active.Clear();

        static Vector2 Horizontal(Vector3 v) => new Vector2(v.x, v.z);

        // パンの外にある野菜は、手前側の端が外周に触れる位置まで離す。
        public static float InwardReach(Transform shape, Vector3 outward)
        {
            var box = shape.GetComponent<BoxCollider>();
            Vector3 half = Vector3.Scale(box.size, shape.lossyScale) * 0.5f;
            return half.x * Mathf.Abs(Vector3.Dot(outward, shape.right))
                + half.y * Mathf.Abs(Vector3.Dot(outward, shape.up))
                + half.z * Mathf.Abs(Vector3.Dot(outward, shape.forward))
                - Vector3.Dot(outward, shape.TransformVector(box.center));
        }

        public void Add(Transform shape, Vector3 offset, float followSeconds)
        {
            bool added = !tracked.TryGetValue(shape, out var p);
            if (added)
            {
                p = new Piece { Shape = shape, Box = shape.GetComponent<BoxCollider>() };
                tracked.Add(shape, p);
            }

            Vector2 target = Horizontal(offset);
            // BoxCollider は寝かせた後のモデル全体を囲む。回転してもワールド軸の Bounds に広げない。
            Vector3 half = Vector3.Scale(p.Box.size, shape.lossyScale) * 0.5f;
            p.Half = new Vector2(half.x, half.z);
            p.Height = half.y * 2;
            p.Right = Horizontal(shape.right).normalized;
            p.Forward = Horizontal(shape.forward).normalized;
            // 長い野菜の先端が壁に当たると、近い方へ回して縁に沿わせる。
            if (Mathf.Max(half.x, half.z) > 1.5f * Mathf.Min(half.x, half.z)
                && (p.Limit(target) - target).sqrMagnitude > 1e-6f)
            {
                Vector2 axis = half.x > half.z ? p.Right : p.Forward;
                Vector2 tangent = Vector2.Perpendicular(target);
                if (Vector2.Dot(tangent, axis) < 0) tangent = -tangent;
                float turn = Vector2.SignedAngle(axis, tangent);
                float step = 360f * Time.deltaTime;
                shape.Rotate(Vector3.up, -Mathf.Clamp(turn, -step, step), Space.World);
                p.Right = Horizontal(shape.right).normalized;
                p.Forward = Horizontal(shape.forward).normalized;
            }

            p.LevelRotation = shape.rotation;
            p.CenterOffset = shape.TransformVector(p.Box.center);
            target += Horizontal(p.CenterOffset);
            p.Position = p.Limit(added ? target :
                Vector2.SmoothDamp(p.Position, target, ref p.Velocity, followSeconds));
            active.Add(p);
        }

        // 上から見た二つの長方形の分離軸を調べる。壁に押し付けたままなら別の軸を試す。
        static bool Separate(Piece a, Piece b, bool move)
        {
            Vector2 delta = b.Position - a.Position;
            float best = float.PositiveInfinity;
            Vector2 nextA = a.Position, nextB = b.Position;
            for (int i = 0; i < 4; ++i)
            {
                Vector2 axis = i == 0 ? a.Right : i == 1 ? a.Forward : i == 2 ? b.Right : b.Forward;
                float distance = Vector2.Dot(delta, axis);
                float overlap = a.Reach(axis) + b.Reach(axis) - Mathf.Abs(distance);
                if (overlap <= 0) return false;
                if (!move) continue;
                axis *= Mathf.Sign(distance);
                Vector2 push = axis * ((overlap + Gap) * 0.5f);
                Vector2 da = a.Limit(a.Position - push) - a.Position;
                Vector2 db = b.Limit(b.Position + push) - b.Position;
                float remaining = overlap + Gap - Vector2.Dot(db - da, axis);
                float cost = overlap + 4 * Mathf.Max(0, remaining);
                if (cost >= best) continue;
                best = cost;
                nextA = a.Position + da;
                nextB = b.Position + db;
            }
            a.Position = nextA;
            b.Position = nextB;
            return true;
        }

        public void Resolve(Vector3 panCenter, Quaternion tilt)
        {
            for (int pass = 0; pass < 10; ++pass)
            {
                bool touched = false;
                for (int i = 1; i < active.Count; ++i)
                    for (int j = 0; j < i; ++j)
                        touched |= Separate(active[j], active[i], true);
                if (!touched) break;
            }

            for (int i = 0; i < active.Count; ++i)
            {
                Piece p = active[i];
                // 底に収まりきらない大きさなら斜面に載せる。混み合うときだけ上に重ねる。
                float floor = PanView.PanFloorHeight + Mathf.Max(0, p.Half.magnitude - FloorRadius) * (32.5f / 20f);
                for (int j = 0; j < i; ++j)
                {
                    Piece below = active[j];
                    if (Separate(below, p, false)) floor = Mathf.Max(floor, below.Bottom + below.Height + Gap);
                }
                p.FallSpeed += 9.8f * Time.deltaTime;
                p.Bottom = Mathf.Max(floor, p.Bottom - p.FallSpeed * Time.deltaTime);
                if (p.Bottom == floor) p.FallSpeed = 0;
                Vector3 local = new Vector3(p.Position.x, p.Bottom + p.Height / 2, p.Position.y) - p.CenterOffset;
                p.Shape.SetPositionAndRotation(panCenter + tilt * local, tilt * p.LevelRotation);
            }
        }
    }
}
