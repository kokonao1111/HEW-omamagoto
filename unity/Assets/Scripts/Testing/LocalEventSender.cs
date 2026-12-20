using System;
using Omamagoto.Events;

namespace Omamagoto.Testing
{
    /// <summary>
    /// サーバーなしで試すために、サーバーと同じ形のイベントを作って EventRouter に渡す。
    /// キー（KeyboardEventSender）とデモ（DemoPlayer）で使う。
    ///
    /// 例：sender.Cut(3);  // 「ピースが 3 個になった」を出す
    /// </summary>
    public class LocalEventSender
    {
        readonly string deviceName;
        readonly EventRouter router;
        long seq;

        /// <param name="deviceName">送ったものの名前。"keyboard" や "demo"</param>
        public LocalEventSender(string deviceName, EventRouter router)
        {
            this.deviceName = deviceName;
            this.router = router;
        }

        public void Swing()
        {
            Send(new ScreenEvent { Type = EventNames.Swing, Item = "knife" });
        }

        /// <param name="pieceCount">切ったあとのピースの数</param>
        public void Cut(int pieceCount)
        {
            Send(new ScreenEvent { Type = EventNames.Cut, Item = "carrot", Count = pieceCount });
        }

        /// <param name="pieceCount">フライパンに入ったピースの数</param>
        public void AddToPan(int pieceCount)
        {
            Send(new ScreenEvent { Type = EventNames.Add, Item = "carrot", Zone = "pan", Count = pieceCount });
        }

        /// <param name="pieceCount">皿に入ったピースの数</param>
        public void AddToPlate(int pieceCount)
        {
            Send(new ScreenEvent { Type = EventNames.Add, Item = "carrot", Zone = "plate", Count = pieceCount });
        }

        /// <param name="item">"salt" か "pepper"</param>
        public void Season(string item, float amountGrams, float totalGrams)
        {
            Send(new ScreenEvent { Type = EventNames.Season, Item = item, AmountGrams = amountGrams, TotalGrams = totalGrams });
        }

        /// <param name="level">0=切、1=弱、2=中、3=強</param>
        public void Fire(int level)
        {
            Send(new ScreenEvent { Type = EventNames.Fire, Level = level });
        }

        /// <summary>つまみの角度（度。「消」から右回り）で火の強さを送る（本物のつまみのように、回した分だけ強くなる）。段階（level）も付ける</summary>
        public void FireAngle(float degrees)
        {
            Send(new ScreenEvent { Type = EventNames.Fire, Level = Kitchen.GasBurnerShape.LevelAtAngle(degrees), Angle = degrees });
        }

        public void Serve(int score, string comment)
        {
            Send(new ScreenEvent { Type = EventNames.Serve, Score = score, Comment = comment });
        }

        /// <summary>料理の中身・焼き加減・味も付けて提供する（サーバーの serve と同じ形。2026-12-21）</summary>
        public void Serve(int score, string comment, string[] dish, string doneness = "good", string salt = "good", string pepper = "good")
        {
            Send(new ScreenEvent
            {
                Type = EventNames.Serve, Score = score, Comment = comment, Dish = dish,
                Doneness = doneness, Salt = salt, Pepper = pepper,
            });
        }

        /// <summary>電子レンジの扉が開いた（true）・閉まった（false）</summary>
        public void Door(bool open)
        {
            Send(new ScreenEvent { Type = EventNames.Door, Open = open });
        }

        /// <summary>電子レンジの扉の角度（度。0 = 閉まっている）</summary>
        public void DoorAngle(float degrees)
        {
            Send(new ScreenEvent { Type = EventNames.Door, Open = degrees > 5, Angle = degrees });
        }

        /// <summary>カメラに今見えている物の一覧（zone は "stove" など）。空の配列なら、何も見えていない</summary>
        public void Items(string zone, params SeenItem[] items)
        {
            Send(new ScreenEvent { Type = EventNames.Items, Zone = zone, Items = items });
        }

        public void Reset()
        {
            Send(new ScreenEvent { Type = EventNames.Reset });
        }

        /// <summary>にんじんの位置（まな板の範囲で 0〜1）と向き（度）</summary>
        public void CarrotPosition(float x, float y, float rotation)
        {
            Send(new ScreenEvent { Type = EventNames.Position, Item = "carrot", X = x, Y = y, Rotation = rotation, Visible = true });
        }

        /// <summary>まな板の上の野菜（item）の位置（まな板の範囲で 0〜1）と向き（度）</summary>
        public void VegetablePosition(string item, float x, float y, float rotation)
        {
            Send(new ScreenEvent { Type = EventNames.Position, Item = item, X = x, Y = y, Rotation = rotation, Visible = true });
        }

        public void CarrotHidden()
        {
            Send(new ScreenEvent { Type = EventNames.Position, Item = "carrot", Visible = false });
        }

        /// <summary>包丁の刃先と柄のはしの位置（まな板の範囲で 0〜1）</summary>
        public void KnifePosition(float tipX, float tipY, float gripX, float gripY)
        {
            Send(new ScreenEvent
            {
                Type = EventNames.Position,
                Item = "knife",
                Tip = new[] { tipX, tipY },
                Grip = new[] { gripX, gripY },
                Visible = true,
            });
        }

        public void KnifeHidden()
        {
            Send(new ScreenEvent { Type = EventNames.Position, Item = "knife", Visible = false });
        }

        void Send(ScreenEvent e)
        {
            // サーバーと同じく、共通ヘッダ（device・ts・seq）を付ける
            e.Device = deviceName;
            e.Timestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            e.Seq = ++seq;
            router.Receive(e);
        }
    }
}
