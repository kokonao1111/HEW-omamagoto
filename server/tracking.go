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
	HandoffMM       float64 `toml:"handoff_mm"`    // もう片方のカメラだけが見ている個体に合わせるときの最大距離（12-21）
	PanRadiusMM     float64 `toml:"pan_radius_mm"` // この中の物を「フライパンの中」としてセンターの位置を直す（12-21）
	// フライパンの中の物を、見えなくても残す時間。フライパンと一緒に動かす（動かしているあいだ一瞬見失って、消えた。12-21）
	PanHoldMS int64 `toml:"pan_hold_ms"`
}

var defaultTracking = TrackingConfig{
	SyncMS: 100, HoldMS: 320, VoteMS: 450, MatchMM: 38,
	StoveX: 660, PreferredWeight: 1.6, OccludedWeight: 0.35,
	HandoffMM: 120, PanRadiusMM: 110, PanHoldMS: 1000,
}

// 種類がちがう観測を、同じ物とみなすときに足す距離 (mm)。
// 12-21：6 だと、動かしているあいだレタスを見失った 1 枚で、近くのにんじんをレタスの番号に合わせ、にんじんが 2 つになった
const otherKindMM = 25

func (c TrackingConfig) valid() bool {
	return c.SyncMS > 0 && c.HoldMS >= c.SyncMS && c.VoteMS > 0 && c.MatchMM > 0 && c.StoveX > 0 &&
		c.PreferredWeight >= 1 && c.OccludedWeight > 0 && c.OccludedWeight <= 1 &&
		c.HandoffMM >= c.MatchMM && c.PanRadiusMM > 0 && c.PanHoldMS >= c.HoldMS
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
	// カメラが見失ったあと、少しのあいだ前のフライパンの位置を送っている（panHeld。12-21）
	PanHeld bool
	Items   []observation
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
	held, err := maybe[bool](f, "panHeld")
	if err != nil {
		return frame, err
	}
	frame.PanHeld = held != nil && *held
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
	apart   map[uint32]int64 // 同じ画像に写った別の個体 → その時刻
}

type tableTracker struct {
	config TrackingConfig
	now    int64
	frames map[string]int64
	tracks []*vegetable
	nextID uint32
	pan    *[2]float64        // 今使うフライパンの位置（choosePan で決める）
	pans   map[string]seenPan // カメラごとに、最後に見たフライパン
	// 使うカメラを切りかえたときの、2 台のずれ（panBlendMS かけて 0 にする。境目で飛ばないように。12-21）
	panFrom  string
	panFix   [2]float64
	panFixAt int64
}

// カメラを切りかえたとき、ずれをこれだけの時間（ms）かけてなくす
const panBlendMS = 600

type seenPan struct {
	at   int64
	pos  [2]float64
	held bool // カメラが見失って、前の位置を送っている
}

func newTableTracker(c TrackingConfig) tableTracker {
	if c == (TrackingConfig{}) {
		c = defaultTracking
	}
	return tableTracker{config: c, frames: map[string]int64{}, pans: map[string]seenPan{}}
}

// フライパンは、コンロのカメラに見えていればコンロのカメラの位置（近くて正確）、
// 見えなければセンターの位置（まな板のほうへ動かしたとき。コンロのカメラには映らない）。2026-12-21
// コンロのカメラが今の画像で見失ったら、待たずにセンターへ切りかえる（前は hold_ms のあいだコンロの古い位置で止まった。12-21）
func (t *tableTracker) choosePan() (*[2]float64, string) {
	cameras := []string{"stove", "center"}
	for _, camera := range cameras {
		if p, ok := t.pans[camera]; ok && !p.held && p.at == t.frames[camera] && t.now-p.at <= t.config.HoldMS {
			return &p.pos, camera
		}
	}
	// どちらも今は見ていない：少しのあいだ、最後の位置を使う
	for _, camera := range cameras {
		if p, ok := t.pans[camera]; ok && t.now-p.at <= t.config.HoldMS {
			return &p.pos, camera
		}
	}
	return nil, ""
}

// フライパンの位置を決める。カメラを切りかえたときは、前の位置から panBlendMS かけてなめらかに移る
func (t *tableTracker) updatePan() {
	pos, camera := t.choosePan()
	if pos == nil {
		t.pan, t.panFrom = nil, ""
		return
	}
	if t.pan != nil && t.panFrom != "" && camera != t.panFrom {
		t.panFix = [2]float64{t.pan[0] - pos[0], t.pan[1] - pos[1]}
		t.panFixAt = t.now
	}
	k := 1 - float64(t.now-t.panFixAt)/panBlendMS
	if k < 0 || t.pan == nil {
		k = 0
	}
	out := [2]float64{pos[0] + t.panFix[0]*k, pos[1] + t.panFix[1]*k}
	t.pan, t.panFrom = &out, camera
}

func (t *tableTracker) measure(f cameraFrame, source uint64, o observation) sample {
	o, pan := t.correctCenterInPan(f, o)
	weight := o.Confidence
	if (o.X >= t.config.StoveX || o.InPan) == (f.Camera == "stove") {
		weight *= t.config.PreferredWeight
	}
	if o.Occluded {
		weight *= t.config.OccludedWeight
	}
	return sample{observation: o, source: source, at: f.At, pan: pan, weight: weight}
}

// センターは、台より高い物を少しずらして見る（映像のはしを、ななめに見るため。12-21 の実測で右へ 45 mm くらい）。
// フライパンの中の物は、両方のカメラに見えているフライパンのずれの分だけ直す（フライパンも中の物も同じくらい高いので、ずれが打ち消される）。
// 直したときは、目印のフライパンもコンロのものにする（inPan のとき、出すときにもう一度ずらさないように。12-21）
func (t *tableTracker) correctCenterInPan(f cameraFrame, o observation) (observation, *[2]float64) {
	if f.Camera != "center" || f.Pan == nil {
		return o, f.Pan
	}
	stovePan, ok := t.pans["stove"]
	// コンロのカメラが今の画像でフライパンを見ているときだけ（見失ったあとの古い位置に合わせると、野菜がそこに残る）
	if !ok || stovePan.held || stovePan.at != t.frames["stove"] || t.now-stovePan.at > t.config.HoldMS {
		return o, f.Pan
	}
	if math.Hypot(o.X-f.Pan[0], o.Y-f.Pan[1]) > t.config.PanRadiusMM {
		return o, f.Pan
	}
	o.X += stovePan.pos[0] - f.Pan[0]
	o.Y += stovePan.pos[1] - f.Pan[1]
	pan := stovePan.pos
	return o, &pan
}

// このカメラが、今この個体を見ているか（hold_ms 以内に見た）
func (t *tableTracker) seenBy(v *vegetable, camera string) bool {
	h := v.history[camera]
	return len(h) > 0 && t.now-h[len(h)-1].at <= t.config.HoldMS
}

// 見えなくなった個体を残す時間。フライパンの中の物は、フライパンが見えているあいだ pan_hold_ms（12-21）
func (t *tableTracker) keepMS(v *vegetable) int64 {
	if v.latest.InPan && t.pan != nil {
		return t.config.PanHoldMS
	}
	return t.config.HoldMS
}

// もう片方のカメラだけが見ている個体への、ゆるい合わせ方（受け渡し）。
// 1 回目の照合（match_mm）で合わなかった観測だけに使う。このカメラがもう見ている個体は取らない
func (t *tableTracker) handoffCost(v *vegetable, s sample) (float64, bool) {
	p := v.latest
	dt := float64(s.at - p.at)
	if math.Abs(dt) > float64(t.keepMS(v)) {
		return 0, false
	}
	distance := gap(s, p, v.vx*dt, v.vy*dt)
	if distance > t.config.HandoffMM {
		return 0, false
	}
	if s.Item != v.kind {
		distance += 30 // 種類がちがうなら、同じ種類のほうを選ぶ
	}
	return distance, true
}

// 2 つの観測の距離。どちらもフライパンの中なら、フライパンからの位置でくらべる
// （速くふると、フライパンも中の物も大きく動くが、フライパンからの位置はあまり変わらない。12-21）。
// そうでなければ、b を速さの分（mx, my）だけ進めた所とくらべる
func gap(a, b sample, mx, my float64) float64 {
	if a.InPan && b.InPan && a.pan != nil && b.pan != nil {
		return math.Hypot((a.X-a.pan[0])-(b.X-b.pan[0]), (a.Y-a.pan[1])-(b.Y-b.pan[1]))
	}
	return math.Hypot(a.X-b.X-mx, a.Y-b.Y-my)
}

// 同じ物が 2 つに分かれていたら、古い番号にまとめる。
// どのカメラも 2 つを同じ画像で見ていなくて（同じ画像に写っていれば本当に 2 こ）、
// 同じ種類で handoff_mm より近いとき（種類がちがっても match_mm より近いとき）。
// 12-21：前は「センターだけ」と「コンロだけ」の組だけだったので、速くふって分かれると、ふっているあいだ 2 つのままだった
func (t *tableTracker) mergeSplits() {
	for i := 0; i < len(t.tracks); i++ {
		for j := i + 1; j < len(t.tracks); j++ {
			keep, gone := t.tracks[i], t.tracks[j]
			if !t.splitPair(keep, gone) {
				continue
			}
			for camera, h := range gone.history {
				merged := append(keep.history[camera], h...)
				slices.SortStableFunc(merged, func(a, b sample) int { return cmp.Compare(a.at, b.at) })
				keep.history[camera] = merged
			}
			if gone.latest.at > keep.latest.at {
				keep.latest = gone.latest
			}
			for id, at := range gone.apart {
				keep.apart[id] = max(keep.apart[id], at)
			}
			t.tracks = slices.Delete(t.tracks, j, j+1)
			j--
		}
	}
}

func (t *tableTracker) splitPair(a, b *vegetable) bool {
	if t.seenTogether(a, b) {
		return false
	}
	if math.Abs(float64(a.latest.at-b.latest.at)) > float64(max(t.keepMS(a), t.keepMS(b))) {
		return false
	}
	distance := gap(a.latest, b.latest, 0, 0)
	if a.kind == b.kind {
		return distance <= t.config.HandoffMM
	}
	// 種類がちがうのは、2 つとも今見えているときだけ（見えなくなったレタスを、にんじんにまとめないように）
	fresh := t.now-a.latest.at <= t.config.HoldMS && t.now-b.latest.at <= t.config.HoldMS
	return fresh && distance <= t.config.MatchMM
}

// どれかのカメラが、apartMS 以内に 2 つを同じ画像で見たか（見ていれば本当に 2 こある）
func (t *tableTracker) seenTogether(a, b *vegetable) bool {
	at, ok := a.apart[b.id]
	return ok && t.now-at <= apartMS
}

// 同じ画像に写った 2 つを「別の物」と覚えておく時間（見えなくなった物を、近くの物にまとめないように。12-21）
const apartMS = 3000

// 同じ接続のカメラ内 ID を優先する。再接続や別の視点では番号を信用しない。
func (t *tableTracker) cost(v *vegetable, camera string, s sample) (float64, bool) {
	h := v.history[camera]
	if len(h) > 0 {
		last := h[len(h)-1]
		// 種類がちがうときは番号を信用しない（カメラが、見失った野菜の番号を近くの別の野菜に付けることがある。12-21）
		if last.source == s.source && last.TrackID == s.TrackID && s.Item == v.kind && s.at-last.at <= t.config.HoldMS {
			return -1, true
		}
	}
	p := v.latest
	dt := float64(s.at - p.at)
	if math.Abs(dt) > float64(t.config.SyncMS) {
		return 0, false
	}
	distance := gap(s, p, v.vx*dt, v.vy*dt)
	if distance > t.config.MatchMM {
		return 0, false
	}
	if s.Item != v.kind {
		distance += otherKindMM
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
		t.pans[f.Camera] = seenPan{f.At, *f.Pan, f.PanHeld}
	}
	t.updatePan()
	t.tracks = slices.DeleteFunc(t.tracks, func(v *vegetable) bool { return t.now-v.latest.at > t.keepMS(v) })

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
	// 2 回目：まだ合っていない観測を、このカメラがまだ見ていない個体に、ゆるい距離（handoff_mm）で合わせる（12-21）。
	// 1 回目だけだと、センターとコンロの位置が match_mm より離れたときに、同じ物が 2 つに分かれた
	pairs = pairs[:0]
	for j, s := range samples {
		if matched[j] != nil {
			continue
		}
		for i, v := range t.tracks {
			if used[i] || t.seenBy(v, f.Camera) {
				continue
			}
			if cost, ok := t.handoffCost(v, s); ok {
				pairs = append(pairs, pair{cost, i, j})
			}
		}
	}
	slices.SortStableFunc(pairs, func(a, b pair) int { return cmp.Compare(a.cost, b.cost) })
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
			v = &vegetable{id: t.nextID, kind: s.Item, history: map[string][]sample{}, apart: map[uint32]int64{}}
			t.tracks = append(t.tracks, v)
			matched[j] = v
		}
		v.observe(f.Camera, s)
	}
	// この画像に一緒に写った物どうしは、別の物（あとで、まとめないように）
	for i, a := range matched {
		for _, b := range matched[i+1:] {
			if a != nil && b != nil && a != b {
				a.apart[b.id], b.apart[a.id] = f.At, f.At
			}
		}
	}
	t.mergeSplits()
	out := ItemsOut{Zone: "table"}
	for _, v := range t.tracks {
		out.Items = append(out.Items, t.result(v))
	}
	if t.pan != nil {
		out.Items = append(out.Items, SeenItem{Item: "pan", X: t.pan[0], Y: t.pan[1]})
	}
	return out, true
}
