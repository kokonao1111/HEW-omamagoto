#include "height.h"
#include "rotate_up.h"
#include <math.h>

static float norm(float x, float y, float z) {
  return sqrtf(x * x + y * y + z * z);
}

void HeightEstimator::hold(float cm) {
  height_ = aboveBase(cm);
  return_from_ = mode_ == PAN ? height_ : 0;
  return_start_us_ = last_us_;
  travel_ = velocity_ = peak_speed_ = elapsed_ = quiet_ = pan_quiet_ = filtered_g_ = 0;
  state_ = HOLD;
}

// 机への着地を推定する。静止だけでは空中で持ち続けた場合と区別できない。
bool HeightEstimator::landed(float dt, float ax, float ay, float az, float g,
                             float rate, float vertical) {
  highest_ = fmaxf(highest_, cm());
  descent_left_ = fmaxf(0, descent_left_ - dt);
  contact_left_ = fmaxf(0, contact_left_ - dt);
  if (highest_ >= 5 && highest_ - cm() >= 5 && velocity_ < -5) {
    descent_left_ = 0.5f;
  }
  // 基準付近で急に止まったか、短い上向きの衝撃があったときだけ着地候補にする。
  bool contact = vertical > 0.18f || (vertical > 0.1f && vertical - last_vertical_ > 0.07f);
  // 着地判定では基準より下に大きくずれた場合を区別する。
  if (descent_left_ > 0 && fabsf(height_ + travel_) <= 8 && contact) {
    contact_left_ = 2.5f;
    descent_left_ = 0;
  }
  last_vertical_ = vertical;
  // 接触後も積分誤差で下にずれるため、高さの判定は接触時に行う。
  if (cm() > 8) contact_left_ = 0;
  // 基準から約 8 度以内に戻り、静止が続いたら一度だけゼロにする。
  float alignment = base_x_ * ax + base_y_ * ay + base_z_ * az;
  if (contact_left_ > 0 && alignment >= 0.99f * g && fabsf(g - gravity_) < 0.015f &&
      rate < 2.5f) {
    rest_time_ += dt;
  } else if (contact_left_ > 0 && alignment >= 0.99f * g && fabsf(g - gravity_) < 0.03f &&
             rate < 6) {
    // 単発の小さな振動なら積み上げた静止時間を少し戻す。
    rest_time_ = fmaxf(0, rest_time_ - 2 * dt);
  } else {
    rest_time_ = 0;
  }
  if (rest_time_ < 0.8f) return false;
  x_ = ax / g;
  y_ = ay / g;
  z_ = az / g;
  highest_ = descent_left_ = contact_left_ = rest_time_ = 0;
  zero_notice_ = 1.5f;
  return true;
}

// 相補フィルター。高さには方位角が不要なので、上方向だけを本体座標で追う。
void HeightEstimator::trackUp(float dt, float ax, float ay, float az, float g,
                              float gx, float gy, float gz, float rate) {
  rotateUp(x_, y_, z_, dt, gx, gy, gz, rate);

  // 重力に近く、予測した向きとも合うときだけ加速度でジャイロのずれを戻す。
  // 横移動や衝撃の加速度を重力方向として学習しない。
  float error = norm(ax - g * x_, ay - g * y_, az - g * z_);
  if (fabsf(g - gravity_) < 0.035f && error < 0.08f) {
    float blend = dt / (0.25f + dt);
    x_ += blend * (ax / g - x_);
    y_ += blend * (ay / g - y_);
    z_ += blend * (az / g - z_);
  }
  float length = norm(x_, y_, z_);
  x_ /= length;
  y_ /= length;
  z_ /= length;
}

void HeightEstimator::update(uint32_t us, float ax, float ay, float az,
                             float gx, float gy, float gz) {
  float dt = (us - last_us_) * 1e-6f;
  last_us_ = us;
  ax -= bias_.x;
  ay -= bias_.y;
  az -= bias_.z;
  float g = norm(ax, ay, az);
  // 強い衝撃の後は積分を止める。再び衝撃があれば静止時間を取り直す。
  // TIMEOUT の表示中でも、新たな衝撃から再校正できる。
  if (g > max_accel_g) {
    reset();
    state_ = IMPACT;
    impact_g_ = g;
    last_us_ = us;
    return;
  }
  if (state_ == TIMEOUT) return;
  if (state_ == ZEROING || state_ == IMPACT) {
    bool after_impact = state_ == IMPACT;
    bool changed = samples_ && (dt > 0.06f || norm(ax - x_, ay - y_, az - z_) > 0.025f);
    if (norm(gx, gy, gz) > (after_impact ? 3 : 5) ||
        fabsf(g - 1) > (after_impact ? 0.035f : 0.08f) || changed) {
      samples_ = 0;
      return;
    }
    if (!samples_) still_since_us_ = us;
    ++samples_;
    x_ += (ax - x_) / samples_;
    y_ += (ay - y_) / samples_;
    z_ += (az - z_) / samples_;
    bx_ += (gx - bx_) / samples_;
    by_ += (gy - by_) / samples_;
    bz_ += (gz - bz_) / samples_;
    if (us - still_since_us_ < (after_impact ? 500000u : 1000000u)) return;
    gravity_ = norm(x_, y_, z_);
    x_ /= gravity_;
    y_ /= gravity_;
    z_ /= gravity_;
    base_x_ = x_;
    base_y_ = y_;
    base_z_ = z_;
    if (after_impact) zero_notice_ = 1.5f;
    hold(0);
    return;
  }

  // 欠測区間は積分せず、直前の高さと速度から次のサンプルで再開する。
  if (dt > 0.06f) {
    quiet_ = pan_quiet_ = rest_time_ = 0;
    descent_left_ = contact_left_ = 0;
    return;
  }
  gx -= bx_;
  gy -= by_;
  gz -= bz_;
  float rate = norm(gx, gy, gz);
  trackUp(dt, ax, ay, az, g, gx, gy, gz, rate);

  // 回転や横方向の加速だけでは積分を開始しない。
  float vertical = (ax * x_ + ay * y_ + az * z_) - gravity_;
  zero_notice_ = fmaxf(0, zero_notice_ - dt);
  if (mode_ == MEASURE && landed(dt, ax, ay, az, g, rate, vertical)) {
    hold(0);
    return;
  }
  float tau = state_ == HOLD ? 0.035f : 0.06f;
  filtered_g_ += (vertical - filtered_g_) * dt / (tau + dt);
  if (state_ == HOLD) {
    if (returning()) {
      // 両端の速度がゼロになる補間。途中で振ったら今の高さから積分を再開する。
      float t = fminf(1, (us - return_start_us_) / 500000.0f);
      height_ = return_from_ * (1 - t * t * (3 - 2 * t));
      if (t >= 1) return_from_ = 0;
    }
    if (fabsf(vertical) < 0.032f && fabsf(filtered_g_) < 0.015f) return;
    return_from_ = 0;
    zero_notice_ = 0;
    state_ = MOVING;
  }

  float a = vertical * 980.665f;
  travel_ += (velocity_ + 0.5f * a * dt) * dt;
  velocity_ += a * dt;
  if (mode_ == PAN && height_ + travel_ <= 0) {
    // 床より下の変位と下降速度を残さず、次の上向きの動きにすぐ反応させる。
    if (velocity_ <= 0) {
      hold(0);
      return;
    }
    height_ = travel_ = 0;  // 同じサンプル内で上向きに転じた場合は上昇速度を保つ
  }
  peak_speed_ = fmaxf(peak_speed_, fabsf(velocity_));
  elapsed_ += dt;
  if (elapsed_ > 8) {
    if (mode_ == PAN) {
      // 姿勢の追跡は続け、誤差がたまった積分区間だけ打ち切る。
      hold(0);
      zero_notice_ = 1.5f;
    } else {
      state_ = TIMEOUT;
    }
    return;
  }
  // 上下の動きが止まれば、ゆっくり向きを変えていても停止とみなせる。
  // 等速で移動中の誤判定を抑えるため、速度と瞬間的な大きい動きも確認する。
  float residual = norm(ax - g * x_, ay - g * y_, az - g * z_);
  // 強い減速後は速度の積分誤差が残る。加速度と角速度が十分に静かな場合だけ
  // 残留速度を許容する。等速のままならピークから減速していないので該当しない。
  bool braked = fabsf(velocity_) < fminf(15, 0.4f * peak_speed_) &&
                rate < 8 && residual < 0.03f;
  if (fabsf(filtered_g_) < 0.015f && fabsf(vertical) < 0.055f &&
      rate < 35 && residual < 0.09f && (fabsf(velocity_) < 8 || braked)) {
    quiet_ += dt;
  } else {
    quiet_ = 0;
  }
  // フライパンは等速移動より、振った後に残る速度の誤差を切ることを優先する。
  if (mode_ == PAN && rate < 40 && residual < 0.10f && fabsf(vertical) < 0.05f) {
    pan_quiet_ += dt;
  } else {
    pan_quiet_ = 0;
  }
  if (quiet_ < 0.30f && pan_quiet_ < 0.30f) return;

  // フライパンでは停止補正による表示の急変を避け、直前の高さから戻す。
  hold(mode_ == PAN ? cm() : height_ + travel_ - 0.5f * velocity_ * elapsed_);
}
