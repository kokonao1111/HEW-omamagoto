// サーバーの本体：鍋の状態（要件定義書 5.9）
// デバイス・カメラからの 1 件を受けて状態を変え、Unity に出すイベントを返す。goroutine は使わない。
// 今あるのは調味料・火の強さ・切ったピース数・ゾーンに入った数・リセット。焼き加減・工程・採点は次の段階で足す。

package main

import (
	"math"
	"sort"
	"strings"
	"time"
)

// HandledKind は 1 件を処理した結果の種類
type HandledKind int

const (
	// Accepted は受け付けた。Unity に出すイベントは Events（無いこともある）
	Accepted HandledKind = iota
	// Duplicate は同じものが 2 回届いた
	Duplicate
	// UnknownDevice は設定ファイルに無いデバイス。設定に MAC アドレスを足す
	UnknownDevice
	// NotForRole は役割に合わないイベント（塩のデバイスから来た knob など）
	NotForRole
)

type Handled struct {
	Kind   HandledKind
	Events []ServerEvent
	// NotForRole のときの役割
	Role Role
}

func accepted(events ...ServerEvent) Handled {
	return Handled{Kind: Accepted, Events: events}
}

type stamp struct{ ts, seq uint64 }

type zoneItem struct{ zone, item string }

type Kitchen struct {
	tracker tableTracker
	config  Config
	// デバイスごとに、最後に受け付けた (ts, seq)
	last map[string]stamp
	// 調味料ごとの合計グラム数
	seasoning map[Role]float64
	// 火の強さ（0=切・1=弱・2=中・3=強）
	fire uint8
	// つまみの角度（度。まだ届いていなければ nil）
	fireAngle *int32
	// デバイスごとに、最後に振った時刻（デバイスの ts）。--knob-too のとき、振った直後のつまみを見ないため
	lastShake map[string]uint64
	// デバイスごとのバッテリー残量（%）。運営用画面で使う
	battery map[string]int32
	// カメラのつながり（ws の id）ごとに、最後に受け付けた seq
	cameraLast map[uint64]uint64
	// 野菜ごとの、まな板の上のピース数（最後の cut）
	pieces map[string]uint32
	// (ゾーン, 野菜) ごとに入った数の合計
	zones map[zoneItem]uint32
	// 今の時刻（ミリ秒）。テストでは差しかえる
	clock func() int64
	// 焼き加減（火の強さ × 秒の合計。scoring.go）と、それを最後に足した時刻
	heat     float64
	heatFrom int64
	// 提供の台に皿が置いてあるか・最後に提供した時刻（2026-12-21）
	placed    bool
	lastServe int64
	// フライパンに入った野菜の数（種類ごと。いちどに見えたいちばん多い数か、add の合計）。お客さんの感想に使う（2026-12-21）
	inPan map[string]uint32
}

func NewKitchen(config Config) *Kitchen {
	return &Kitchen{
		tracker:    newTableTracker(config.Tracking),
		config:     config,
		last:       map[string]stamp{},
		seasoning:  map[Role]float64{},
		battery:    map[string]int32{},
		cameraLast: map[uint64]uint64{},
		pieces:     map[string]uint32{},
		zones:      map[zoneItem]uint32{},
		lastShake:  map[string]uint64{},
		clock:      func() int64 { return time.Now().UnixMilli() },
		inPan:      map[string]uint32{},
	}
}

// notFood は野菜ではない物（フライパンの中身に数えない）
var notFood = map[string]bool{"knife": true, "pan": true, "hand": true}

// seePan は、コンロのカメラに今見えている物の一覧から、フライパンの中の野菜を数える。
// 番号付き（--pan-sync）なら inPan の物だけ、そうでなければコンロの上の物を全部
func (k *Kitchen) seePan(e Items) {
	usesInPan := false
	for _, it := range e.Items {
		if it.InPan {
			usesInPan = true
			break
		}
	}
	if !usesInPan && e.Zone != "stove" {
		return
	}
	now := map[string]uint32{}
	for _, it := range e.Items {
		if notFood[it.Item] || (usesInPan && !it.InPan) {
			continue
		}
		now[it.Item]++
	}
	for item, n := range now {
		if n > k.inPan[item] {
			k.inPan[item] = n
		}
	}
}

// Dish はフライパンに入った野菜（多い順。同じ数なら名前の順）
func (k *Kitchen) Dish() []string {
	dish := make([]string, 0, len(k.inPan))
	for item := range k.inPan {
		dish = append(dish, item)
	}
	sort.Slice(dish, func(i, j int) bool {
		if k.inPan[dish[i]] != k.inPan[dish[j]] {
			return k.inPan[dish[i]] > k.inPan[dish[j]]
		}
		return dish[i] < dish[j]
	})
	return dish
}

// 提供したあと、この長さ（ミリ秒）は次の提供を受け付けない（皿を置き直したとき 2 回出さないように。5.11）
const serveGapMs = 5000

// addHeat は、前に足したときから今までの分の焼き加減を足す（火を変える前・採点の前に呼ぶ）
func (k *Kitchen) addHeat() {
	now := k.clock()
	if k.fire > 0 && int(k.fire) < len(heatPerSecond) && k.heatFrom > 0 && now > k.heatFrom {
		k.heat += heatPerSecond[k.fire] * float64(now-k.heatFrom) / 1000
	}
	k.heatFrom = now
}

// Heat は今までの焼き加減
func (k *Kitchen) Heat() float64 {
	k.addHeat()
	return k.heat
}

// 振ったあと、この長さ（ミリ秒）はつまみを見ない（--knob-too のとき。振ると本体が回って、つまみの角度が変わるので）
const knobQuietAfterShakeMs = 2000

// つまみの角度がこれ以上変わったら、段階が同じでも画面に伝える（デバイスが角度をこまめに送るようになったとき用）
const knobAngleStepDeg = 3

// Handle はデバイスからの 1 件
func (k *Kitchen) Handle(msg DeviceMessage) Handled {
	role, ok := k.config.RoleOf(msg.Device)
	if !ok {
		return Handled{Kind: UnknownDevice}
	}
	if k.isDuplicate(msg) {
		return Handled{Kind: Duplicate}
	}
	device := strings.ToUpper(msg.Device)
	k.last[device] = stamp{msg.Ts, msg.Seq}

	switch e := msg.Event.(type) {
	case Hello, UnknownEvent:
		return accepted()
	case Battery:
		k.battery[device] = e.Percent
		return accepted()
	case Tilt:
		if role != RolePan {
			break
		}
		if e.Pitch == nil || e.Roll == nil {
			return accepted()
		}
		// 同じ角度も送り続ける。Unity が静止と通信断を区別するため。
		return accepted(e)
	case Shake:
		if role != RoleSalt && role != RolePepper {
			break
		}
		k.lastShake[device] = msg.Ts
		amount := k.config.Season.GramsPerShake[role] * clamp01(e.Intensity)
		k.seasoning[role] += amount
		return accepted(SeasonOut{Item: string(role), AmountG: round2(amount), TotalG: round2(k.seasoning[role])})
	case Knob:
		shaker := role == RoleSalt || role == RolePepper
		if role != RoleKnob && !(k.config.ShakerAlsoKnob && shaker) {
			break
		}
		if shaker {
			// 振ったすぐあと（本体が回っている）は、つまみを見ない
			if t, ok := k.lastShake[device]; ok && msg.Ts >= t && msg.Ts-t < knobQuietAfterShakeMs {
				return accepted()
			}
		}
		// つなぎ直したあとなどに同じ段階・ほぼ同じ角度が来ても出さない
		angle := e.Angle
		sameAngle := k.fireAngle != nil && absInt32(*k.fireAngle-angle) < knobAngleStepDeg
		if e.Level == k.fire && (k.fireAngle == nil || sameAngle) {
			if k.fireAngle == nil {
				k.fireAngle = &angle
			}
			return accepted()
		}
		k.addHeat() // 変える前の火で、ここまで焼いた分
		k.fire = e.Level
		k.fireAngle = &angle
		return accepted(FireOut{Level: e.Level, Angle: &angle})
	}
	return Handled{Kind: NotForRole, Role: role}
}

// HandleCamera はカメラ（Python）からの 1 件。位置・切った・入れた・振り下ろし・見えている物の一覧を Unity に流す。
// source はつながりの番号。カメラのプログラムが複数でも、起動し直しても、つながりごとに seq を見る
func (k *Kitchen) HandleCamera(source uint64, msg CameraMessage) Handled {
	if seq, ok := k.cameraLast[source]; ok && msg.Seq <= seq {
		return Handled{Kind: Duplicate}
	}
	k.cameraLast[source] = msg.Seq

	switch e := msg.Event.(type) {
	case Position:
		return accepted(PositionOut{Item: e.Item, Tip: e.Tip, Grip: e.Grip, X: e.X, Y: e.Y, Rot: e.Rot, Visible: e.Visible})
	case Cut:
		k.pieces[e.Item] = e.Count
		return accepted(CutOut{Item: e.Item, Count: e.Count})
	case Add:
		k.zones[zoneItem{e.Zone, e.Item}] += e.Count
		if e.Zone == "pan" && !notFood[e.Item] {
			if n := k.zones[zoneItem{e.Zone, e.Item}]; n > k.inPan[e.Item] {
				k.inPan[e.Item] = n
			}
		}
		return accepted(AddOut{Item: e.Item, Zone: e.Zone, Count: e.Count})
	case Swing:
		return accepted(SwingOut{Item: e.Item})
	case cameraFrame:
		out, ok := k.tracker.update(source, e)
		if !ok {
			return accepted()
		}
		k.seePan(Items{Zone: out.Zone, Items: out.Items})
		return accepted(out)
	case Items:
		// コンロのカメラが見ている野菜の一覧。そのまま Unity へ（2026-12-08。前は知らない種類として捨てていた）
		k.seePan(e)
		return accepted(ItemsOut{Zone: e.Zone, Items: e.Items})
	case Door:
		// 電子レンジのカメラが見た扉の開き具合。そのまま Unity へ（2026-12-15）
		return accepted(DoorOut{Open: e.Open, Angle: e.Angle})
	case Counter:
		return accepted(k.counter(e.Placed)...)
	}
	// 手の有無（Hand）は、あとで無操作のリセットに使う。Unity には出さない
	return accepted()
}

// counter は提供の台に皿を置いた・どけた（2026-12-21）。置いたら採点して serve を出す。
// 置いたままの間・提供してすぐ（serveGapMs）は、もう一度は出さない
func (k *Kitchen) counter(placed bool) []ServerEvent {
	was := k.placed
	k.placed = placed
	if !placed || was {
		return nil
	}
	now := k.clock()
	if k.lastServe > 0 && now-k.lastServe < serveGapMs {
		return nil
	}
	k.lastServe = now
	r := Rate(k.seasoning[RoleSalt], k.seasoning[RolePepper], k.Heat())
	return []ServerEvent{ServeOut{Score: r.Score, Comment: r.Comment, Dish: k.Dish(), Doneness: r.Doneness, Salt: r.Salt, Pepper: r.Pepper}}
}

// Reset は来場者が入れ替わったとき。調味料・ピース数・ゾーン・焼き加減を空にする。
// 火はつまみの実際の位置なので戻さない。ついていたら、画面に今の火をもう一度伝える
func (k *Kitchen) Reset() []ServerEvent {
	clear(k.seasoning)
	clear(k.pieces)
	clear(k.zones)
	clear(k.inPan)
	k.tracker = newTableTracker(k.config.Tracking)
	k.heat, k.heatFrom = 0, k.clock()
	return append([]ServerEvent{ResetOut{}}, k.Sync()...)
}

// Sync は画面がつながったとき（起動し直したときなど）に、今の状態に合わせるためのイベント
func (k *Kitchen) Sync() []ServerEvent {
	if k.fire > 0 {
		return []ServerEvent{FireOut{Level: k.fire, Angle: k.fireAngle}}
	}
	return nil
}

func absInt32(v int32) int32 {
	if v < 0 {
		return -v
	}
	return v
}

// isDuplicate：同じデバイスから同じ起動のうちに、受け付けた連番以下が来たら重複。
// デバイスが再起動すると seq は 1 から、ts は 0 から数え直すので、ts が戻っていたら再起動とみなして受け付ける
func (k *Kitchen) isDuplicate(msg DeviceMessage) bool {
	last, ok := k.last[strings.ToUpper(msg.Device)]
	return ok && msg.Ts >= last.ts && msg.Seq <= last.seq
}

func (k *Kitchen) SeasoningG(role Role) float64 { return k.seasoning[role] }

func (k *Kitchen) Fire() uint8 { return k.fire }

func (k *Kitchen) Battery() map[string]int32 { return k.battery }

func (k *Kitchen) Pieces(item string) uint32 { return k.pieces[item] }

func (k *Kitchen) InZone(zone, item string) uint32 { return k.zones[zoneItem{zone, item}] }

// round2 はログと Unity で読みやすいように小数 2 桁にする
func round2(v float64) float64 {
	return math.Round(v*100) / 100
}

func clamp01(v float64) float64 {
	return math.Max(0, math.Min(1, v))
}
