#include "knob.h"

#include <math.h>

// -180〜180 度にそろえる
static float wrap180(float d) {
  while (d > 180) d -= 360;
  while (d <= -180) d += 360;
  return d;
}

bool KnobDetector::update(float ax, float ay, float az) {
  // 回している途中の揺れを抑える（200Hz で約 0.1 秒）
  const float a = 0.05f;
  if (!started_) {
    gx_ = ax;
    gy_ = ay;
    gz_ = az;
    started_ = true;
  }
  gx_ += (ax - gx_) * a;
  gy_ += (ay - gy_) * a;
  gz_ += (az - gz_) * a;

  // 画面が上か下を向いていると、画面の中の重力が小さくなり角度が決まらない
  valid_ = sqrtf(gx_ * gx_ + gy_ * gy_) >= 0.5f;
  if (!valid_) {
    tracking_ = false;
    return false;
  }

  raw_deg_ = atan2f(gx_, gy_) * 180.0f / (float)M_PI;
  if (!tracking_) {
    // 今の向きだけで決める：-back_deg 〜 360-back_deg 度
    float d = wrap180(raw_deg_ - zero_deg_) * cfg_.direction;
    if (d < -cfg_.back_deg) d += 360;
    turn_ = d;
    tracking_ = true;
  } else {
    // 1 サンプルで回るのは数度なので、前との差を足していけば 1 周を超えても道のりがわかる
    turn_ += wrap180(raw_deg_ - prev_raw_) * cfg_.direction;
  }
  prev_raw_ = raw_deg_;
  angle_ = turn_ > 0 ? turn_ : 0;

  const float th[] = {cfg_.low_deg, cfg_.mid_deg, cfg_.high_deg};
  int next = level_;
  while (next < 3 && angle_ >= th[next]) next++;
  while (next > 0 && angle_ < th[next - 1] - cfg_.hysteresis_deg) next--;
  if (next == level_) return false;
  level_ = next;
  return true;
}
