#pragma once
#include <math.h>

// 本体座標で見た上方向をジャイロの角速度（度/秒）で更新する。
inline void rotateUp(float& ux, float& uy, float& uz, float dt,
                     float gx, float gy, float gz, float rate) {
  // 回転の逆向きにロドリゲスの公式を適用する。静止判定中も更新する。
  if (rate > 0.001f) {
    float angle = rate * dt * 0.017453293f;
    float c = cosf(angle), s = sinf(angle);
    gx /= rate;
    gy /= rate;
    gz /= rate;
    float dot = (ux * gx + uy * gy + uz * gz) * (1 - c);
    float x = c * ux + s * (uy * gz - uz * gy) + dot * gx;
    float y = c * uy + s * (uz * gx - ux * gz) + dot * gy;
    float z = c * uz + s * (ux * gy - uy * gx) + dot * gz;
    ux = x;
    uy = y;
    uz = z;
  }
}
