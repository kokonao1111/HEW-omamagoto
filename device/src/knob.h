// コンロつまみ（要件定義書 5.4）
// 正面に付いたつまみに、画面を正面に向けて貼る。回すと画面の中で重力の向きが変わるので、
// その角度から「切」の位置から何度回したかを出し、切・弱・中・強の 4 段階にする。
// 前から見て右回り（時計回り）にだけ数える。左回りに回した分は 0 度として扱う。
// 回してきた道のりを数えるので、左に少し回した位置と、右に 360 度近く回した位置を区別できる。
#pragma once
#include <stdint.h>

struct KnobConfig {
  float low_deg = 15.0f;    // これ以上回したら弱（15 度未満は切）
  // 2026-12-21：前の強（180 度）の所を中にして、強はさらに 90 度先にした（ユーザーと決めた。Unity の GasBurnerShape.KnobDegrees と同じ）
  float mid_deg = 180.0f;   // 中
  float high_deg = 270.0f;  // 強（もっと先まで回しても強のまま）
  float hysteresis_deg = 8.0f;  // 境目で段階が行ったり来たりしないよう、戻すときはこれだけ余計に戻す
  // 道のりを見失ったあと（起動直後・画面が上か下を向いたあと）は、今の向きだけで角度を決め直す。
  // そのとき「切」から左回りにこの角度以内なら、左に回したとみなす（それより先は、右に回したとみなす）
  float back_deg = 45.0f;
  // 右回りのときの、画面の中の重力の向き（atan2(ax, ay)）の変わり方。M5StickS3 では右回りで減るので -1
  // （2026-12-15 実機で、画面を正面に向けて右回りに 60 度回して確かめた）
  int direction = -1;
};

class KnobDetector {
 public:
  explicit KnobDetector(const KnobConfig& cfg = KnobConfig()) : cfg_(cfg) {}

  // 加速度（g、デバイス座標）を 1 サンプル入れる。段階が変わったら true を返す
  bool update(float ax, float ay, float az);

  // 今の位置を「切」にする
  void setZero() {
    zero_deg_ = raw_deg_;
    turn_ = 0;
  }
  void setZero(float deg) {
    zero_deg_ = deg;
    tracking_ = false;
  }
  float zero() const { return zero_deg_; }

  float angle() const { return angle_; }  // 切の位置から右回りに何度回したか（0 以上。左回りは 0）
  int level() const { return level_; }    // 0=切・1=弱・2=中・3=強
  bool valid() const { return valid_; }   // 画面が上か下を向いていて角度が出せないときは false

 private:
  KnobConfig cfg_;
  float gx_ = 0, gy_ = 0, gz_ = 0;   // ローパスした重力方向
  bool started_ = false;             // 最初のサンプルでローパスを初期化する（起動直後に違う段階を出さない）
  float raw_deg_ = 0;                // 画面の中での重力の向き
  float zero_deg_ = 0;
  bool tracking_ = false;            // 道のりを数えているか
  float prev_raw_ = 0;
  float turn_ = 0;                   // 切の位置から右回りに回した道のり（左回りはマイナス）
  float angle_ = 0;
  int level_ = 0;
  bool valid_ = false;
};
