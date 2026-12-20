#pragma once
#include <stdint.h>

// フライパン操作用の高さ。比較用の MEASURE では静止後も相対高さを保持する。
class HeightEstimator {
 public:
  enum Mode { PAN, MEASURE };
  enum State { ZEROING, HOLD, MOVING, TIMEOUT, IMPACT };
  static constexpr float max_accel_g = 3.9f;  // 重力込みの 3 軸合成。高さ推定用の暫定値

  // 個体固有の加速度オフセット (g) はゼロ合わせをしても保持する。
  struct Bias { float x, y, z; };
  HeightEstimator() = default;
  explicit HeightEstimator(Bias bias) : bias_(bias) {}
  void reset(Mode mode) {
    *this = HeightEstimator(bias_);
    mode_ = mode;
  }
  void reset() { reset(mode_); }
  Mode mode() const { return mode_; }
  bool returning() const { return state_ == HOLD && return_from_ > 0; }
  // 加速度は g、角速度は度/秒
  void update(uint32_t us, float ax, float ay, float az, float gx, float gy, float gz);
  State state() const { return state_; }
  float impactG() const { return impact_g_; }
  float cm() const { return aboveBase(height_ + travel_); }
  bool autoZeroed() const { return state_ == HOLD && zero_notice_ > 0; }

 private:
  static float aboveBase(float value) { return value > 0 ? value : 0.0f; }
  bool landed(float dt, float ax, float ay, float az, float g, float rate, float vertical);
  void hold(float cm);
  void trackUp(float dt, float ax, float ay, float az, float g,
               float gx, float gy, float gz, float rate);

  Bias bias_ = {};
  Mode mode_ = PAN;
  float return_from_ = 0;
  uint32_t return_start_us_ = 0;
  float pan_quiet_ = 0;
  float bx_ = 0, by_ = 0, bz_ = 0;  // ゼロ合わせ時のジャイロの平均 (度/秒)
  State state_ = ZEROING;
  float impact_g_ = 0;
  uint32_t last_us_ = 0;
  uint32_t still_since_us_ = 0;
  unsigned samples_ = 0;
  float quiet_ = 0;
  float x_ = 0, y_ = 0, z_ = 0;  // 静止時の平均。校正後は上向き単位ベクトル
  float gravity_ = 0;
  float height_ = 0;  // 直前の静止位置 (cm)
  float elapsed_ = 0, velocity_ = 0, travel_ = 0;
  float peak_speed_ = 0;
  float filtered_g_ = 0;  // 停止判定用の重力との差 (g)
  float base_x_ = 0, base_y_ = 0, base_z_ = 0;  // 手動で基準を取ったときの上方向
  float highest_ = 0, last_vertical_ = 0;
  float descent_left_ = 0, contact_left_ = 0, rest_time_ = 0, zero_notice_ = 0;
};
