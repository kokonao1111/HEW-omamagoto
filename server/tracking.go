package main

import (
	"cmp"
	"errors"
	"math"
	"slices"
)

// カメラの取得時刻 (ms)、台の左手前を原点にした距離 (mm) で照合する。
type TrackingConfig struct {
	SyncMS          int64   `toml:"sync_ms"`
	HoldMS          int64   `toml:"hold_ms"`
	VoteMS          int64   `toml:"vote_ms"`
	MatchMM         float64 `toml:"match_mm"`
	StoveX          float64 `toml:"stove_x_mm"`
	PreferredWeight float64 `toml:"preferred_weight"`
	OccludedWeight  float64 `toml:"occluded_weight"`
}

var defaultTracking = TrackingConfig{
	SyncMS: 100, HoldMS: 320, VoteMS: 450, MatchMM: 38,
	StoveX: 660, PreferredWeight: 1.6, OccludedWeight: 0.35,
}

func (c TrackingConfig) valid() bool {
	return c.SyncMS > 0 && c.HoldMS >= c.SyncMS && c.VoteMS > 0 && c.MatchMM > 0 && c.StoveX > 0 &&
		c.PreferredWeight >= 1 && c.OccludedWeight > 0 && c.OccludedWeight <= 1
}

type observation struct {
	SeenItem
	Confidence float64 `json:"confidence"`
	Size       float64 `json:"sizeMm"`
	Occluded   bool    `json:"occluded"`
}

type cameraFrame struct {
	Camera string
	At     int64
	Pan    *[2]float64
	Items  []observation
}

func parseFrame(f fields) (cameraFrame, error) {
	var frame cameraFrame
	var err error
	if frame.Camera, err = need[string](f, "camera"); err != nil {
		return frame, err
	}
	if frame.Camera != "center" && frame.Camera != "stove" {
		return frame, errors.New("camera は center または stove")
	}
	if frame.At, err = need[int64](f, "capturedAt"); err != nil {
		return frame, err
	}
	if frame.At <= 0 {
		return frame, errors.New("capturedAt は取得時刻（ms）")
	}
	if frame.Pan, err = point(f, "pan"); err != nil {
		return frame, err
	}
	if frame.Pan != nil && frame.Camera != "stove" {
		return frame, errors.New("pan はコンロから送る")
	}
	if frame.Items, err = need[[]observation](f, "items"); err != nil {
		return frame, err
	}
	ids := map[uint32]bool{}
	for _, o := range frame.Items {
		switch {
		case o.TrackID == 0 || ids[o.TrackID]:
			return frame, errors.New("trackId は同じ画像で重複しない正の整数")
		case o.Item == "" || notFood[o.Item] || o.Confidence <= 0 || o.Confidence > 1 || o.Size < 0:
			return frame, errors.New("野菜の種類・確信度・大きさを確認してください")
		case o.InPan && frame.Pan == nil:
			return frame, errors.New("inPan には同じ画像の pan が必要です")
		}
		ids[o.TrackID] = true
	}
	return frame, nil
}

type sample struct {
	observation
	at     int64
	source uint64
	pan    *[2]float64
	weight float64
}

type vegetable struct {
	id      uint32
	kind    string
	latest  sample
	vx, vy  float64
	history map[string][]sample
}

type tableTracker struct {
	config TrackingConfig
	now    int64
	frames map[string]int64
	tracks []*vegetable
	nextID uint32
	pan    *[2]float64
	panAt  int64
}

func newTableTracker(c TrackingConfig) tableTracker {
	if c == (TrackingConfig{}) {
		c = defaultTracking
	}
	return tableTracker{config: c, frames: map[string]int64{}}
}

func (t *tableTracker) measure(f cameraFrame, source uint64, o observation) sample {
	weight := o.Confidence
	if (o.X >= t.config.StoveX || o.InPan) == (f.Camera == "stove") {
		weight *= t.config.PreferredWeight
	}
	if o.Occluded {
		weight *= t.config.OccludedWeight
	}
	return sample{observation: o, source: source, at: f.At, pan: f.Pan, weight: weight}
}

// 同じ接続のカメラ内 ID を優先する。再接続や別の視点では番号を信用しない。
func (t *tableTracker) cost(v *vegetable, camera string, s sample) (float64, bool) {
	h := v.history[camera]
	if len(h) > 0 {
		last := h[len(h)-1]
		if last.source == s.source && last.TrackID == s.TrackID && s.at-last.at <= t.config.HoldMS {
			return -1, true
		}
	}
	p := v.latest
	dt := float64(s.at - p.at)
	if math.Abs(dt) > float64(t.config.SyncMS) {
		return 0, false
	}
	distance := math.Hypot(s.X-p.X-v.vx*dt, s.Y-p.Y-v.vy*dt)
	if distance > t.config.MatchMM {
		return 0, false
	}
	if s.Item != v.kind {
		distance += 6
	}
	if s.Size > 0 && p.Size > 0 {
		distance += min(10, 0.1*math.Abs(s.Size-p.Size))
	}
	return distance, true
}

func (v *vegetable) observe(camera string, s sample) {
	h := v.history[camera]
	if len(h) > 0 {
		last := h[len(h)-1]
		if dt := float64(s.at - last.at); dt > 0 && s.at >= v.latest.at {
			v.vx = 0.5*v.vx + 0.5*(s.X-last.X)/dt
			v.vy = 0.5*v.vy + 0.5*(s.Y-last.Y)/dt
		}
	}
	v.history[camera] = append(h, s)
	if s.at >= v.latest.at {
		v.latest = s
	}
}

// 各視点の票をその視点の枚数で割る。表示を保持しただけのフレームは履歴に入らない。
func (t *tableTracker) result(v *vegetable) SeenItem {
	scores := map[string]float64{}
	support := map[string]int{}
	best := v.latest
	bestWeight := -1.0
	for _, camera := range []string{"center", "stove"} {
		h := v.history[camera]
		// 投票期間を短くしても、照合用の最後の観測は保持する。
		for len(h) > 1 && t.now-h[0].at > t.config.VoteMS {
			h = h[1:]
		}
		v.history[camera] = h
		if len(h) == 0 {
			continue
		}
		if t.now-h[0].at <= t.config.VoteMS {
			for _, s := range h {
				scores[s.Item] += s.weight / float64(len(h))
				support[s.Item]++
			}
		}
		s := h[len(h)-1]
		// 片方で見失ったら、見えている方に任せる。両方が見ていれば担当側を優先。
		if t.frames[camera] != s.at || t.now-s.at > t.config.SyncMS {
			continue
		}
		weight := s.weight
		if s.InPan {
			weight += t.config.PreferredWeight
		}
		if weight > bestWeight {
			best, bestWeight = s, weight
		}
	}
	winner := v.kind
	for kind, score := range scores {
		// 担当カメラが切り替わった瞬間の 1 票だけではモデルを入れ替えない。
		if support[kind] < 2 && scores[v.kind] > 0 {
			continue
		}
		if score > scores[winner] || (score == scores[winner] && winner != v.kind && kind < winner) {
			winner = kind
		}
	}
	v.kind = winner
	out := best.SeenItem
	out.TrackID = v.id
	out.Item = v.kind
	if out.InPan {
		if t.pan == nil {
			out.InPan = false
		} else {
			out.X += t.pan[0] - best.pan[0]
			out.Y += t.pan[1] - best.pan[1]
		}
	}
	return out
}

func (t *tableTracker) update(source uint64, f cameraFrame) (ItemsOut, bool) {
	if f.At <= t.frames[f.Camera] || t.now-f.At > t.config.SyncMS {
		return ItemsOut{}, false
	}
	t.frames[f.Camera] = f.At
	t.now = max(t.now, f.At)
	if f.Pan != nil {
		t.pan, t.panAt = f.Pan, f.At
	}
	if t.now-t.panAt > t.config.HoldMS {
		t.pan = nil
	}
	t.tracks = slices.DeleteFunc(t.tracks, func(v *vegetable) bool { return t.now-v.latest.at > t.config.HoldMS })

	// 近い組から一対一に割り当てる。同一フレームの別個体は絶対にまとめない。
	type pair struct {
		cost float64
		i, j int
	}
	var pairs []pair
	samples := make([]sample, len(f.Items))
	for j, o := range f.Items {
		samples[j] = t.measure(f, source, o)
		for i, v := range t.tracks {
			if cost, ok := t.cost(v, f.Camera, samples[j]); ok {
				pairs = append(pairs, pair{cost, i, j})
			}
		}
	}
	slices.SortStableFunc(pairs, func(a, b pair) int { return cmp.Compare(a.cost, b.cost) })
	used := make([]bool, len(t.tracks))
	matched := make([]*vegetable, len(samples))
	for _, p := range pairs {
		if !used[p.i] && matched[p.j] == nil {
			used[p.i] = true
			matched[p.j] = t.tracks[p.i]
		}
	}
	for j, s := range samples {
		v := matched[j]
		if v == nil {
			t.nextID++
			v = &vegetable{id: t.nextID, kind: s.Item, history: map[string][]sample{}}
			t.tracks = append(t.tracks, v)
		}
		v.observe(f.Camera, s)
	}
	out := ItemsOut{Zone: "table"}
	for _, v := range t.tracks {
		out.Items = append(out.Items, t.result(v))
	}
	if t.pan != nil {
		out.Items = append(out.Items, SeenItem{Item: "pan", X: t.pan[0], Y: t.pan[1]})
	}
	return out, true
}
