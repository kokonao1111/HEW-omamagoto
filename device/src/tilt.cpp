#include "tilt.h"
#include "rotate_up.h"
#include <math.h>

static float norm(float x, float y, float z) {
  return sqrtf(x*x + y*y + z*z);
}

void PanTilt::setZero() {
  if (!ready_) return;
  // 姿勢追跡とジャイロ補正は継続し、角度の基準だけを更新する。
  nx_ = x_;
  ny_ = y_;
  nz_ = z_;
  timing_ = zeroed_until_move_ = false;
  notice_us_ = 0;
}

void PanTilt::checkIdle(uint32_t us, bool still) {
  constexpr float cos_one_degree = 0.999847695f;
  constexpr uint32_t idle_us = 10000000u;
  if (zeroed_until_move_) {
    if (nx_*x_ + ny_*y_ + nz_*z_ >= cos_one_degree) return;
    zeroed_until_move_ = false;
  }
  // 直前のサンプルとの比較ではゆっくり傾ける動きも静止扱いになる。
  if (!timing_ || idle_x_*x_ + idle_y_*y_ + idle_z_*z_ < cos_one_degree) {
    timing_ = quiet_ > 0;
    if (!timing_) return;
    idle_x_ = x_;
    idle_y_ = y_;
    idle_z_ = z_;
    idle_since_us_ = us;
  } else if (us - idle_since_us_ >= idle_us && still) {
    setZero();
    zeroed_until_move_ = true;
    notice_us_ = 2000000u;
  }
}

void PanTilt::update(uint32_t us, float ax, float ay, float az, float gx, float gy, float gz) {
  uint32_t elapsed_us = us - last_us_;
  notice_us_ = elapsed_us < notice_us_ ? notice_us_ - elapsed_us : 0;
  float dt = elapsed_us * 1e-6f;
  last_us_ = us;
  float g = norm(ax, ay, az);
  if (!ready_) {
    // ボタン操作の揺れが収まってから、連続した 0.5 秒を平均する。
    if (fabsf(g - 1) > 0.08f || norm(gx, gy, gz) > 5 ||
        (samples_ && (dt > 0.06f || norm(ax - x_, ay - y_, az - z_) > 0.03f))) {
      samples_ = 0;
      return;
    }
    if (!samples_) start_us_ = us;
    ++samples_;
    x_ += (ax - x_) / samples_;
    y_ += (ay - y_) / samples_;
    z_ += (az - z_) / samples_;
    bx_ += (gx - bx_) / samples_;
    by_ += (gy - by_) / samples_;
    bz_ += (gz - bz_) / samples_;
    if (us - start_us_ < 500000u) return;
    float length = norm(x_, y_, z_);
    nx_ = x_ /= length;
    ny_ = y_ /= length;
    nz_ = z_ /= length;
    ready_ = true;
    return;
  }

  gx -= bx_;
  gy -= by_;
  gz -= bz_;
  float rate = norm(gx, gy, gz);
  // 単発の微振動や短い読み取り遅延で 10 秒を数え直さない。
  // 画面も無効になる欠測、強い衝撃は前後の姿勢が同じでも区切る。
  if (elapsed_us >= 250000u || fabsf(g - 1) >= 0.25f) timing_ = false;
  if (dt > 0.06f) {
    quiet_ = 0;
    return;
  }
  rotateUp(x_, y_, z_, dt, gx, gy, gz, rate);
  // 振った瞬間の加速は傾きに含めない。欠測などで姿勢が大きくずれたら
  // 静止時に重力から復元する。ゼロ合わせの基準は変更しない。
  bool gravity = fabsf(g - 1) < 0.04f;
  bool still = gravity && rate < 4;
  quiet_ = still ? fminf(0.3f, quiet_ + dt) : 0;
  if (gravity) {
    float error = norm(ax / g - x_, ay / g - y_, az / g - z_);
    if (error < 0.10f || quiet_ >= 0.3f) {
      float blend = error < 0.10f ? dt / (0.18f + dt) : 1.0f;
      x_ += blend * (ax / g - x_);
      y_ += blend * (ay / g - y_);
      z_ += blend * (az / g - z_);
    }
  }
  float length = norm(x_, y_, z_);
  x_ /= length;
  y_ /= length;
  z_ /= length;
  checkIdle(us, quiet_ >= 0.3f);
}

PanAngles PanTilt::angles() const {
  // 基準面に画面の上方向 (+Y) を投影し、その直角方向を右とする。
  float len = hypotf(nx_, nz_);
  float rx = len > 0.001f ? nz_ / len : 1;
  float rz = len > 0.001f ? -nx_ / len : 0;
  float right = rx*x_ + rz*z_;
  float top = ny_*rz*x_ + (nz_*rx - nx_*rz)*y_ - ny_*rx*z_;
  float up = nx_*x_ + ny_*y_ + nz_*z_;
  constexpr float deg = 180.0f / (float)M_PI;
  return {atan2f(hypotf(right, top), up) * deg,
          atan2f(-top, hypotf(right, up)) * deg,
          atan2f(-right, hypotf(top, up)) * deg};
}
