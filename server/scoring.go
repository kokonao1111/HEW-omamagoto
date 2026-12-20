// 採点（要件定義書 5.9・2.4。2026-12-21）
// 提供の台に皿を置いたとき（カメラの counter placed）に、塩・こしょうの量と、火にかけた分（焼き加減）から 100 点満点で採点し、
// いちばん減点の大きいわけを comment にする。comment は Unity の GuestReaction が、くまの気持ち・ひとことに変える。
// レシピはまだ決まっていない（2.4）ので、正解の幅は 2.4 の例のまま。遊んでみて、ここの数字を変える。

package main

import "math"

// Review は採点の結果。Doneness・Salt・Pepper は焼き加減・味の段階（Unity が、料理ごとの感想を言うのに使う）
type Review struct {
	Score    int
	Comment  string
	Doneness string // raw・undercooked・good・overcooked・burnt
	Salt     string // none・low・good・high
	Pepper   string // none・good・high
}

// 正解の幅（2.4 の例）
const (
	saltMinG, saltMaxG     = 2.0, 4.0
	pepperMinG, pepperMaxG = 0.5, 1.5
	// 焼き加減：火の強さ × 秒（弱 0.5・中 1・強 2 / 秒）。「中で 10 秒」が 10
	heatRaw, heatUnder = 3.0, 8.0 // これより少なければ 生・生焼け
	heatOver, heatBurn = 25.0, 45.0
)

// heatPerSecond は火の段階ごとの、1 秒の焼き加減（0=切・1=弱・2=中・3=強）
var heatPerSecond = [4]float64{0, 0.5, 1, 2}

// Score は点数（0〜100）と comment（perfect・good・too_salty・too_peppery・bland・raw・undercooked・overcooked・burnt）
func Score(saltG, pepperG, heat float64) (int, string) {
	r := Rate(saltG, pepperG, heat)
	return r.Score, r.Comment
}

// Rate は採点して、点数・comment と、味・焼き加減の段階を返す
func Rate(saltG, pepperG, heat float64) Review {
	r := Review{Doneness: "good", Salt: "good", Pepper: "good"}
	type minus struct {
		points  float64
		comment string
	}
	var all []minus
	add := func(points float64, comment string) {
		if points > 0 {
			all = append(all, minus{points, comment})
		}
	}

	switch {
	case saltG <= 0:
		add(20, "bland")
		r.Salt = "none"
	case saltG < saltMinG:
		add(10, "bland")
		r.Salt = "low"
	case saltG > saltMaxG:
		add(math.Min(40, 10+10*(saltG-saltMaxG)), "too_salty")
		r.Salt = "high"
	}
	switch {
	case pepperG <= 0:
		add(5, "bland")
		r.Pepper = "none"
	case pepperG > pepperMaxG:
		add(math.Min(30, 10+15*(pepperG-pepperMaxG)), "too_peppery")
		r.Pepper = "high"
	}
	switch {
	case heat < heatRaw:
		add(40, "raw")
		r.Doneness = "raw"
	case heat < heatUnder:
		add(20, "undercooked")
		r.Doneness = "undercooked"
	case heat > heatBurn:
		add(40, "burnt")
		r.Doneness = "burnt"
	case heat > heatOver:
		add(20, "overcooked")
		r.Doneness = "overcooked"
	}

	score, worst := 100.0, minus{}
	for _, m := range all {
		score -= m.points
		if m.points > worst.points {
			worst = m
		}
	}
	r.Score = int(math.Max(0, math.Round(score)))
	switch {
	case len(all) == 0:
		r.Comment = "perfect"
	case r.Score >= 80 && worst.points <= 10:
		r.Comment = "good"
	default:
		r.Comment = worst.comment
	}
	return r
}
