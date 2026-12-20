package main

import (
	"math"
	"testing"
)

const (
	salt   = "AA:BB:CC:DD:EE:01"
	pepper = "AA:BB:CC:DD:EE:02"
	knob   = "AA:BB:CC:DD:EE:03"
)

func kitchen(t *testing.T) *Kitchen {
	t.Helper()
	return NewKitchen(mustConfig(t, `[roles]
"`+salt+`" = "salt"
"`+pepper+`" = "pepper"
"`+knob+`" = "knob"
[season]
grams_per_shake = { salt = 0.5, pepper = 0.2 }
`))
}

func msg(device string, ts, seq uint64, ev DeviceEvent) DeviceMessage {
	return DeviceMessage{Device: device, Ts: ts, Seq: seq, Event: ev}
}

func shake(intensity float64) DeviceEvent { return Shake{Intensity: intensity, Tilt: 70} }

// knobAt は段階 level のつまみ。角度は段階のまん中あたり（切 0・弱 50・中 95・強 140 度）
func knobAt(level uint8) DeviceEvent { return Knob{Level: level, Angle: knobAngles[level]} }

var knobAngles = [4]int32{0, 50, 95, 140}

// fireAt は、knobAt(level) が届いたときに画面へ出る火
func fireAt(level uint8) FireOut {
	a := knobAngles[level]
	return FireOut{Level: level, Angle: &a}
}

// kitchenKnobToo は --knob-too（塩・こしょうのデバイスのつまみでも火を変える）のときの本体
func kitchenKnobToo(t *testing.T) *Kitchen {
	t.Helper()
	k := kitchen(t)
	k.config.ShakerAlsoKnob = true
	return k
}

func near(t *testing.T, got, want float64) {
	t.Helper()
	if math.Abs(got-want) > 1e-9 {
		t.Fatalf("got %v want %v", got, want)
	}
}

func isAccepted(t *testing.T, h Handled) {
	t.Helper()
	if h.Kind != Accepted {
		t.Fatalf("受け付けなかった：%#v", h)
	}
}

func TestShakesAddGramsByIntensity(t *testing.T) {
	k := kitchen(t)
	eq(t, k.Handle(msg(salt, 100, 1, shake(1.0))), accepted(SeasonOut{Item: "salt", AmountG: 0.5, TotalG: 0.5}))
	// 弱い振り（持ち替えの誤検知など）は少ししか入らない
	eq(t, k.Handle(msg(salt, 200, 2, shake(0.1))), accepted(SeasonOut{Item: "salt", AmountG: 0.05, TotalG: 0.55}))
	k.Handle(msg(pepper, 300, 1, shake(1.0)))
	near(t, k.SeasoningG(RoleSalt), 0.55)
	near(t, k.SeasoningG(RolePepper), 0.2)
}

func TestTenShakesMakeFiveGramsOfSalt(t *testing.T) {
	k := kitchen(t)
	for i := uint64(1); i <= 10; i++ {
		k.Handle(msg(salt, i*300, i, shake(1.0)))
	}
	near(t, k.SeasoningG(RoleSalt), 5.0)
}

func TestKnobChangesFireOnlyWhenLevelChanges(t *testing.T) {
	k := kitchen(t)
	eq(t, k.Handle(msg(knob, 100, 1, knobAt(2))), accepted(fireAt(2)))
	eq(t, k.Handle(msg(knob, 200, 2, knobAt(2))), accepted())
	eq(t, k.Handle(msg(knob, 300, 3, knobAt(0))), accepted(fireAt(0)))
	eq(t, k.Fire(), uint8(0))
}

func TestKnobSendsAngleWhenItMovesWithinTheSameLevel(t *testing.T) {
	// デバイスが角度をこまめに送るようになったとき：段階が同じでも、3 度以上動いたら画面に伝える（炎をなめらかに）
	k := kitchen(t)
	a1, a2 := int32(80), int32(90)
	eq(t, k.Handle(msg(knob, 100, 1, Knob{Level: 2, Angle: 80})), accepted(FireOut{Level: 2, Angle: &a1}))
	eq(t, k.Handle(msg(knob, 200, 2, Knob{Level: 2, Angle: 81})), accepted())
	eq(t, k.Handle(msg(knob, 300, 3, Knob{Level: 2, Angle: 90})), accepted(FireOut{Level: 2, Angle: &a2}))
}

func TestKnobTooLetsTheShakerChangeTheFire(t *testing.T) {
	// --knob-too：塩のデバイス 1 台で、振る（塩）とつまみ（火）の両方を試す
	k := kitchenKnobToo(t)
	eq(t, k.Handle(msg(salt, 100, 1, knobAt(2))), accepted(fireAt(2)))
	eq(t, k.Handle(msg(salt, 200, 2, shake(1.0))), accepted(SeasonOut{Item: "salt", AmountG: 0.5, TotalG: 0.5}))
	eq(t, k.Fire(), uint8(2))
}

func TestKnobTooIgnoresTheKnobRightAfterAShake(t *testing.T) {
	// 振ると本体が回って、つまみの角度が変わる。振ってから 2 秒は、つまみで火を変えない
	k := kitchenKnobToo(t)
	k.Handle(msg(salt, 1_000, 1, knobAt(1)))
	k.Handle(msg(salt, 5_000, 2, shake(1.0)))
	eq(t, k.Handle(msg(salt, 5_300, 3, knobAt(3))), accepted())
	eq(t, k.Handle(msg(salt, 6_900, 4, knobAt(3))), accepted())
	eq(t, k.Fire(), uint8(1))
	// 2 秒たったら、また見る
	eq(t, k.Handle(msg(salt, 7_100, 5, knobAt(3))), accepted(fireAt(3)))
}

func TestIgnoresEventsThatDoNotFitTheRole(t *testing.T) {
	// 振ると knob も出る（2026-10-13 の実機）。塩のデバイスの knob は火を変えない
	k := kitchen(t)
	eq(t, k.Handle(msg(salt, 100, 1, knobAt(3))), Handled{Kind: NotForRole, Role: RoleSalt})
	eq(t, k.Handle(msg(knob, 200, 1, shake(1.0))), Handled{Kind: NotForRole, Role: RoleKnob})
	eq(t, k.Fire(), uint8(0))
	eq(t, k.SeasoningG(RoleSalt), 0.0)
}

func TestDropsDuplicates(t *testing.T) {
	k := kitchen(t)
	k.Handle(msg(salt, 100, 5, shake(1.0)))
	eq(t, k.Handle(msg(salt, 100, 5, shake(1.0))), Handled{Kind: Duplicate})
	eq(t, k.Handle(msg(salt, 150, 4, shake(1.0))), Handled{Kind: Duplicate})
	near(t, k.SeasoningG(RoleSalt), 0.5)
}

func TestAcceptsEventsAfterDeviceRestart(t *testing.T) {
	k := kitchen(t)
	k.Handle(msg(salt, 90_000, 120, shake(1.0)))
	// 再起動：ts も seq も小さくなる
	isAccepted(t, k.Handle(msg(salt, 800, 1, shake(1.0))))
	isAccepted(t, k.Handle(msg(salt, 900, 2, shake(1.0))))
	near(t, k.SeasoningG(RoleSalt), 1.5)
}

func TestUnknownDeviceIsReported(t *testing.T) {
	k := kitchen(t)
	eq(t, k.Handle(msg("11:22:33:44:55:66", 1, 1, shake(1.0))), Handled{Kind: UnknownDevice})
}

func cam(ts int64, seq uint64, ev CameraEvent) CameraMessage {
	return CameraMessage{Ts: ts, Seq: seq, Event: ev}
}

func TestCameraEventsGoToUnity(t *testing.T) {
	k := kitchen(t)
	knife := Position{Item: "knife", Tip: xy(0.3, 0.1), Grip: xy(0.5, 0.0), Visible: true}
	eq(t, k.HandleCamera(1, cam(1000, 1, knife)),
		accepted(PositionOut{Item: "knife", Tip: xy(0.3, 0.1), Grip: xy(0.5, 0.0), Visible: true}))
	eq(t, k.HandleCamera(1, cam(1100, 2, Cut{Item: "carrot", Count: 3})), accepted(CutOut{Item: "carrot", Count: 3}))
	eq(t, k.HandleCamera(1, cam(1200, 3, Add{Item: "carrot", Zone: "pan", Count: 2})),
		accepted(AddOut{Item: "carrot", Zone: "pan", Count: 2}))
	k.HandleCamera(1, cam(1300, 4, Add{Item: "carrot", Zone: "pan", Count: 1}))
	eq(t, k.Pieces("carrot"), uint32(3))
	eq(t, k.InZone("pan", "carrot"), uint32(3))
	// 手の有無は画面に出さない
	eq(t, k.HandleCamera(1, cam(1400, 5, Hand{Present: true})), accepted())
}

func TestCameraDuplicatesArePerConnection(t *testing.T) {
	k := kitchen(t)
	swing := Swing{Item: "knife"}
	k.HandleCamera(1, cam(1000, 10, swing))
	eq(t, k.HandleCamera(1, cam(1000, 10, swing)), Handled{Kind: Duplicate})
	// 別のカメラのプログラム（つながりが別）は、seq が小さくても受け付ける
	isAccepted(t, k.HandleCamera(2, cam(1000, 3, swing)))
	isAccepted(t, k.HandleCamera(1, cam(1001, 11, swing)))
	isAccepted(t, k.HandleCamera(2, cam(1001, 4, swing)))
	// 起動し直してつなぎ直した（新しいつながり）：seq は 1 から
	isAccepted(t, k.HandleCamera(3, cam(5000, 1, swing)))
}

func TestResetClearsFoodButKeepsFire(t *testing.T) {
	k := kitchen(t)
	k.Handle(msg(salt, 100, 1, shake(1.0)))
	k.Handle(msg(knob, 100, 1, knobAt(2)))
	k.HandleCamera(1, cam(1000, 1, Cut{Item: "carrot", Count: 4}))
	k.HandleCamera(1, cam(1100, 2, Add{Item: "carrot", Zone: "pan", Count: 4}))
	// 火はつまみの位置のままなので、リセットのあとに今の火をもう一度伝える
	eq(t, k.Reset(), []ServerEvent{ResetOut{}, fireAt(2)})
	eq(t, k.SeasoningG(RoleSalt), 0.0)
	eq(t, k.Pieces("carrot"), uint32(0))
	eq(t, k.InZone("pan", "carrot"), uint32(0))
	eq(t, k.Fire(), uint8(2))
	// 次の人の塩は 0 から数える
	eq(t, k.Handle(msg(salt, 200, 2, shake(1.0))), accepted(SeasonOut{Item: "salt", AmountG: 0.5, TotalG: 0.5}))
	k.Handle(msg(knob, 300, 2, knobAt(0)))
	eq(t, k.Reset(), []ServerEvent{ResetOut{}})
}

func TestKeepsBatteryPerDevice(t *testing.T) {
	k := kitchen(t)
	k.Handle(msg(salt, 100, 1, Battery{Percent: 63}))
	eq(t, k.Battery()[salt], int32(63))
}

func TestCameraItemsGoToUnity(t *testing.T) {
	k := kitchen(t)
	seen := []SeenItem{{Item: "pepper", X: 0.3, Y: 0.6}}
	eq(t, k.HandleCamera(1, cam(1000, 1, Items{Zone: "stove", Items: seen})),
		accepted(ItemsOut{Zone: "stove", Items: seen}))
}

func TestCameraDoorGoesToUnity(t *testing.T) {
	k := kitchen(t)
	eq(t, k.HandleCamera(1, cam(1000, 1, Door{Open: true, Angle: f64(30)})),
		accepted(DoorOut{Open: true, Angle: f64(30)}))
}

func TestPanTiltToScreen(t *testing.T) {
	k := kitchen(t)
	const pan = "AA:BB:CC:DD:EE:04"
	k.config.Roles[pan] = RolePan
	m := parseDevice(t, `{"device":"AA:BB:CC:DD:EE:04","ts":10,"seq":1,"event":"tilt","tilt":45,"pitch":30,"roll":-30}`)
	eq(t, k.Handle(msg(knob, 10, 1, m.Event)).Kind, NotForRole)
	for seq := uint64(1); seq <= 2; seq++ {
		m.Seq = seq
		got := k.Handle(m)
		eq(t, got.Kind, Accepted)
		eq(t, len(got.Events), 1)
		data, err := Stamp(got.Events[0], 123, 4)
		if err != nil {
			t.Fatal(err)
		}
		eq(t, string(data), `{"device":"server","ts":123,"seq":4,"event":"tilt","tilt":45,"pitch":30,"roll":-30}`)
		eq(t, k.Handle(m).Kind, Duplicate)
	}
	// 古い形式は方向不明。水平と区別し、勝手に傾けない。
	old := parseDevice(t, `{"device":"AA:BB:CC:DD:EE:04","ts":20,"seq":3,"event":"tilt","tilt":35}`)
	eq(t, len(k.Handle(old).Events), 0)
	zero := parseDevice(t, `{"device":"AA:BB:CC:DD:EE:04","ts":30,"seq":4,"event":"tilt","tilt":0,"pitch":0,"roll":0,"autoZero":true}`)
	got := k.Handle(zero)
	eq(t, len(got.Events), 1)
	data, err := Stamp(got.Events[0], 456, 5)
	if err != nil {
		t.Fatal(err)
	}
	eq(t, string(data), `{"device":"server","ts":456,"seq":5,"event":"tilt","tilt":0,"pitch":0,"roll":0,"autoZero":true}`)
}

// ---- 提供（2026-12-21） ----

// clockKitchen は時刻を自分で進められる Kitchen
func clockKitchen(t *testing.T) (*Kitchen, *int64) {
	k := kitchen(t)
	now := int64(1_000_000)
	k.clock = func() int64 { return now }
	return k, &now
}

func counterMsg(seq uint64, placed bool) CameraMessage {
	return CameraMessage{Ts: 1, Seq: seq, Event: Counter{Placed: placed}}
}

func TestServeScoresWhenPlaced(t *testing.T) {
	k, now := clockKitchen(t)
	// 塩 3g（0.5g × 6 回）、こしょう 1g（0.2g × 5 回）、中火で 12 秒
	for i := uint64(1); i <= 6; i++ {
		k.Handle(msg(salt, i*100, i, shake(1)))
	}
	for i := uint64(1); i <= 5; i++ {
		k.Handle(msg(pepper, i*100, i, shake(1)))
	}
	k.Handle(msg(knob, 100, 1, knobAt(2)))
	*now += 12_000
	k.Handle(msg(knob, 200, 2, knobAt(0)))

	h := k.HandleCamera(9, counterMsg(1, true))
	if len(h.Events) != 1 {
		t.Fatalf("serve が出ない：%v", h.Events)
	}
	if got := h.Events[0].(ServeOut); got.Score != 100 || got.Comment != "perfect" {
		t.Fatalf("got %+v", got)
	}
}

func TestServeOnlyOncePerPlacing(t *testing.T) {
	k, now := clockKitchen(t)
	if h := k.HandleCamera(9, counterMsg(1, true)); len(h.Events) != 1 {
		t.Fatal("1 回目が出ない")
	}
	// 置いたまま、もう一度 placed が来ても出さない
	if h := k.HandleCamera(9, counterMsg(2, true)); len(h.Events) != 0 {
		t.Fatal("置いたままで 2 回出た")
	}
	// どけてすぐ置き直しても、5 秒たつまでは出さない
	k.HandleCamera(9, counterMsg(3, false))
	*now += 2000
	if h := k.HandleCamera(9, counterMsg(4, true)); len(h.Events) != 0 {
		t.Fatal("すぐ置き直して出た")
	}
	k.HandleCamera(9, counterMsg(5, false))
	*now += 5000
	if h := k.HandleCamera(9, counterMsg(6, true)); len(h.Events) != 1 {
		t.Fatal("時間がたったのに出ない")
	}
}

func TestResetClearsHeat(t *testing.T) {
	k, now := clockKitchen(t)
	k.Handle(msg(knob, 100, 1, knobAt(3)))
	*now += 10_000
	if h := k.Heat(); math.Abs(h-20) > 1e-9 {
		t.Fatalf("強火 10 秒で 20 のはず：%v", h)
	}
	k.Reset()
	*now += 1000
	if h := k.Heat(); math.Abs(h-2) > 1e-9 {
		t.Fatalf("リセットのあと 1 秒で 2 のはず：%v", h)
	}
}

func TestScore(t *testing.T) {
	cases := []struct {
		salt, pepper, heat float64
		score              int
		comment            string
	}{
		{3, 1, 10, 100, "perfect"},
		{1, 1, 10, 90, "good"},
		{6, 1, 10, 70, "too_salty"},
		{3, 1, 1, 60, "raw"},
		{3, 1, 50, 60, "burnt"},
		{0, 0, 0, 35, "raw"},
	}
	for _, c := range cases {
		s, cm := Score(c.salt, c.pepper, c.heat)
		if s != c.score || cm != c.comment {
			t.Errorf("Score(%v, %v, %v) = %d %s、ほしいのは %d %s", c.salt, c.pepper, c.heat, s, cm, c.score, c.comment)
		}
	}
}

func TestServeTellsWhatIsInThePan(t *testing.T) {
	k, now := clockKitchen(t)
	// 番号付きのコンロのカメラ：フライパンの中のナス 2 つと玉ねぎ 1 つ、外のニンジン（数えない）
	k.HandleCamera(3, CameraMessage{Ts: 1, Seq: 1, Event: Items{Zone: "stove", Items: []SeenItem{
		{Item: "eggplant", TrackID: 1, InPan: true}, {Item: "eggplant", TrackID: 2, InPan: true},
		{Item: "onion", TrackID: 3, InPan: true}, {Item: "carrot", TrackID: 4}, {Item: "pan"},
	}}})
	// 一瞬 1 つしか見えなくても、いちばん多いときの数を覚えている
	k.HandleCamera(3, CameraMessage{Ts: 2, Seq: 2, Event: Items{Zone: "stove", Items: []SeenItem{{Item: "eggplant", TrackID: 1, InPan: true}}}})
	k.Handle(msg(knob, 100, 1, knobAt(2)))
	*now += 12_000
	h := k.HandleCamera(9, counterMsg(1, true))
	got := h.Events[0].(ServeOut)
	eq(t, got.Dish, []string{"eggplant", "onion"})
	if got.Doneness != "good" || got.Salt != "none" || got.Pepper != "none" {
		t.Fatalf("got %+v", got)
	}
	k.Reset()
	if len(k.Dish()) != 0 {
		t.Fatal("リセットで空にならない")
	}
}
