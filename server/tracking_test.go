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
