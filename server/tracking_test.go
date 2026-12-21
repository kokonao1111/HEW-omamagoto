package main

import (
	"fmt"
	"testing"
)

func TestSharedHandoff(t *testing.T) {
	k := NewKitchen(Config{})
	send := func(source uint64, camera string, at int, local int, x int, extra string) []SeenItem {
		t.Helper()
		line := fmt.Sprintf(`{"event":"observations","seq":%d,"ts":%d,"capturedAt":%d,"camera":"%s","items":[{"item":"eggplant","trackId":%d,"x":%d,"y":120,"confidence":0.9%s}`, at, at+10, at, camera, local, x, extra)
		h := k.HandleCamera(source, parseCamera(t, line))
		if len(h.Events) != 1 {
			t.Fatalf("expected a fused frame, got %#v", h)
		}
		out := h.Events[0].(ItemsOut)
		eq(t, out.Zone, "table")
		return out.Items
	}
	board := send(1, "center", 1000, 12, 580, `}]`)
	eq(t, len(board), 1)
	if board[0].TrackID == 0 {
		t.Fatal("missing ID")
	}
	eq(t, len(k.Dish()), 0)
	id := board[0].TrackID
	send(1, "center", 1050, 12, 620, `}]`)
	both := send(2, "stove", 1070, 3, 640, `}]`)
	eq(t, len(both), 1)
	eq(t, both[0].TrackID, id)
	pan := send(2, "stove", 1130, 3, 709, `,"inPan":true}],"pan":[750,120]`)
	eq(t, len(pan), 2)
	eq(t, pan[0].TrackID, id)
	eq(t, pan[0].InPan, true)
	eq(t, pan[1].Item, "pan")
	eq(t, k.Dish(), []string{"eggplant"})
}

func candidate(id uint32, kind string, x float64) observation {
	return observation{SeenItem: SeenItem{TrackID: id, Item: kind, X: x, Y: 120}, Confidence: 0.9, Size: 60}
}

func TestLocalIDsAreScopedToCameraAndConnection(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	a, b := candidate(1, "pepper", 610), candidate(2, "pepper", 638)
	first, _ := tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{a, b}})
	a.TrackID, b.TrackID = 2, 1
	a.X, b.X = 611, 637
	both, _ := tr.update(2, cameraFrame{Camera: "stove", At: 1010, Items: []observation{b, a}})
	eq(t, len(both.Items), 2)
	eq(t, both.Items[0].TrackID, first.Items[0].TrackID)
	eq(t, both.Items[1].TrackID, first.Items[1].TrackID)
	other, _ := tr.update(3, cameraFrame{Camera: "stove", At: 1040, Items: []observation{candidate(1, "pepper", 800)}})
	eq(t, len(other.Items), 3)
	// 片方の接続が落ちても、もう片方の空フレームで古い物を消す。
	empty, _ := tr.update(1, cameraFrame{Camera: "center", At: 1400})
	eq(t, len(empty.Items), 0)
}

func TestWeightByViewNotFPS(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	veg := candidate(1, "eggplant", 510)
	first, _ := tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{veg}})
	for at := int64(1010); at < 1100; at += 10 {
		out, _ := tr.update(2, cameraFrame{Camera: "stove", At: at, Items: []observation{candidate(1, "onion", 513)}})
		eq(t, len(out.Items), 1)
		eq(t, out.Items[0], first.Items[0])
	}
	veg.Occluded = true
	veg.Confidence = 0.45
	corrected, _ := tr.update(1, cameraFrame{Camera: "center", At: 1100, Items: []observation{veg}})
	eq(t, corrected.Items[0].TrackID, first.Items[0].TrackID)
	eq(t, corrected.Items[0].Item, "onion")
	eq(t, corrected.Items[0].X, float64(513))
}

func TestHandoffDoesNotSwitchKindOnOneWrongVote(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{candidate(5, "eggplant", 660)}})
	out, _ := tr.update(2, cameraFrame{Camera: "stove", At: 1010, Items: []observation{candidate(1, "onion", 675)}})
	eq(t, len(out.Items), 1)
	eq(t, out.Items[0].Item, "eggplant")
	eq(t, out.Items[0].X, float64(675))
}

func TestSingleBadFrameAndLateFrames(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	for i, kind := range []string{"eggplant", "onion", "eggplant"} {
		frame := cameraFrame{Camera: "center", At: 1000 + int64(i*50), Items: []observation{candidate(7, kind, 500+float64(i)*10)}}
		out, _ := tr.update(1, frame)
		eq(t, len(out.Items), 1)
		eq(t, out.Items[0].TrackID, uint32(1))
		eq(t, out.Items[0].Item, "eggplant")
		eq(t, out.Items[0].X, frame.Items[0].X)
		_, ok := tr.update(1, frame)
		eq(t, ok, false)
	}
	_, ok := tr.update(2, cameraFrame{Camera: "stove", At: 999, Items: []observation{candidate(9, "onion", 520)}})
	eq(t, ok, false)
	late, _ := tr.update(2, cameraFrame{Camera: "stove", At: 1010, Items: []observation{candidate(9, "eggplant", 500)}})
	eq(t, len(late.Items), 1)
	eq(t, late.Items[0].X, float64(520))
}

func TestHoldMovesWithPanWithoutVotingAndReset(t *testing.T) {
	k := NewKitchen(Config{})
	veg := candidate(7, "pepper", 720)
	veg.InPan = true
	f := cameraFrame{Camera: "stove", At: 1000, Pan: &[2]float64{750, 120}, Items: []observation{veg}}
	k.HandleCamera(1, cam(1000, 1, f))
	f.At, f.Pan, f.Items = 1200, &[2]float64{800, 120}, nil
	out := k.HandleCamera(1, cam(1200, 2, f)).Events[0].(ItemsOut)
	eq(t, out.Items[0].X, float64(770))
	eq(t, len(k.tracker.tracks[0].history["stove"]), 1)
	k.Reset()
	out = k.HandleCamera(1, cam(1210, 3, cameraFrame{Camera: "center", At: 1210})).Events[0].(ItemsOut)
	eq(t, len(out.Items), 0)
	eq(t, len(k.Dish()), 0)
}

func TestTrackingConfigAndInvalidFrame(t *testing.T) {
	c := mustConfig(t, "[roles]\n[tracking]\nmatch_mm=23\n")
	eq(t, c.Tracking.MatchMM, float64(23))
	eq(t, c.Tracking.SyncMS, int64(100))
	if _, err := ParseConfig("[roles]\n[tracking]\nhold_ms=12"); err == nil {
		t.Fatal("short hold accepted")
	}
	for _, items := range []string{
		`[{"item":"pepper","confidence":0.7}]`,
		`[{"item":"pepper","trackId":2,"confidence":0.5,"inPan":true}]`,
		`[{"item":"pepper","trackId":1,"confidence":0.7},{"item":"tomato","trackId":1,"confidence":0.8}]`,
	} {
		_, err := ParseCameraMessage(`{"seq":2,"ts":1002,"capturedAt":1000,"event":"observations","camera":"center","items":` + items + `}`)
		if err == nil {
			t.Fatalf("invalid items accepted: %s", items)
		}
	}
}

// フライパンは、コンロのカメラに見えていればコンロ、見えなくなったらセンターの位置（まな板のほうへ動かしたとき）。2026-12-21
func TestPanFromCenterWhenStoveLosesIt(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	panOf := func(out ItemsOut) *SeenItem {
		for i := range out.Items {
			if out.Items[i].Item == "pan" {
				return &out.Items[i]
			}
		}
		return nil
	}
	tr.update(1, cameraFrame{Camera: "stove", At: 1000, Pan: &[2]float64{770, 125}})
	both, _ := tr.update(2, cameraFrame{Camera: "center", At: 1010, Pan: &[2]float64{780, 130}})
	eq(t, panOf(both).X, 770.0) // 両方に見えていれば、コンロのカメラ
	// コンロのカメラが今の画像で見失ったら、待たずにセンターへ切りかえる。
	// 2 台のずれ（ここでは 10 mm）は panBlendMS（600）かけてなくす（境目で飛ばない。12-21）
	sw, _ := tr.update(1, cameraFrame{Camera: "stove", At: 1100})
	eq(t, panOf(sw).X, 770.0) // 切りかえた瞬間は前の位置のまま
	half, _ := tr.update(2, cameraFrame{Camera: "center", At: 1400, Pan: &[2]float64{600, 120}})
	eq(t, panOf(half).X, 595.0) // 600 + (770 − 780) × 0.5
	moved, _ := tr.update(2, cameraFrame{Camera: "center", At: 1700, Pan: &[2]float64{450, 110}})
	eq(t, panOf(moved).X, 450.0)
	// どちらにも見えなくなったら、出さない
	gone, _ := tr.update(2, cameraFrame{Camera: "center", At: 2100})
	if panOf(gone) != nil {
		t.Fatal("見えないフライパンを出し続けた")
	}
}

// 12-21：同じ物が 2 つに分かれないように（実測：センターは台より高い物を右へ 45 mm くらいずらして見る）
func ids(out ItemsOut) map[uint32]bool {
	seen := map[uint32]bool{}
	for _, it := range out.Items {
		if it.Item != "pan" {
			seen[it.TrackID] = true
		}
	}
	return seen
}

func TestCenterInPanShiftedByPanOffset(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	inPan := candidate(1, "carrot", 780)
	inPan.InPan = true
	tr.update(1, cameraFrame{Camera: "stove", At: 1000, Pan: &[2]float64{777, 125}, Items: []observation{inPan}})
	// センターは、フライパンも中のにんじんも 46 mm 右に見る（match_mm の 38 より遠い）
	out, _ := tr.update(2, cameraFrame{Camera: "center", At: 1010, Pan: &[2]float64{823, 125},
		Items: []observation{candidate(7, "carrot", 826)}})
	eq(t, len(ids(out)), 1)
}

func TestHandoffMatchesObjectOtherCameraIsFollowing(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{candidate(4, "eggplant", 700)}})
	// コンロのカメラが 90 mm ずれた所に見た（match_mm より遠い）。センターだけが見ている個体なので、同じ物にする
	out, _ := tr.update(2, cameraFrame{Camera: "stove", At: 1020, Items: []observation{candidate(1, "eggplant", 790)}})
	eq(t, len(ids(out)), 1)
}

func TestTwoRealVegetablesStaySeparate(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	// センターが 2 こ見ている。コンロのカメラは右の 1 こだけ見ている
	tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{candidate(1, "carrot", 620), candidate(2, "carrot", 720)}})
	tr.update(2, cameraFrame{Camera: "stove", At: 1020, Items: []observation{candidate(1, "carrot", 722)}})
	out, _ := tr.update(1, cameraFrame{Camera: "center", At: 1060, Items: []observation{candidate(1, "carrot", 620), candidate(2, "carrot", 720)}})
	eq(t, len(ids(out)), 2)
}

func TestSplitObjectsAreMergedLater(t *testing.T) {
	tr := newTableTracker(defaultTracking)
	tr.update(1, cameraFrame{Camera: "center", At: 1000, Items: []observation{candidate(3, "onion", 600)}})
	// コンロのカメラが 160 mm はなれた所に見た（手で持ち上げたときなど。handoff_mm より遠い）→ いったん別の個体
	split, _ := tr.update(2, cameraFrame{Camera: "stove", At: 1020, Items: []observation{candidate(1, "onion", 760)}})
	eq(t, len(ids(split)), 2)
	// センターの個体が動いて近づいた（センターだけ・コンロだけが見ている同じ種類）→ 古い番号にまとめる
	out, _ := tr.update(1, cameraFrame{Camera: "center", At: 1060, Items: []observation{candidate(3, "onion", 700)}})
	eq(t, len(ids(out)), 1)
	for id := range ids(split0(split)) {
		eq(t, ids(out)[id], true) // 古い番号が残る
	}
}

// いちばん小さい番号（先にできた個体）
func split0(out ItemsOut) ItemsOut {
	first := out.Items[0]
	for _, it := range out.Items {
		if it.TrackID < first.TrackID {
			first = it
		}
	}
	return ItemsOut{Items: []SeenItem{first}}
}
