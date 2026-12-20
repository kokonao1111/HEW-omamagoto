#include "tilt.h"
#include <assert.h>
#include <math.h>
#include <stdio.h>

int main() {
  PanTilt pan;
  uint32_t us = 0xfffc0000;  // 校正中に micros() が一周する
  auto sample = [&](float x, float y, float z, float gx = 0, float gy = 0, float gz = 0) {
    us += 10000;
    pan.update(us, x, y, z, gx + 0.3f, gy - 0.4f, gz + 0.1f);
  };
  auto check = [&](float tilt, float pitch, float roll) {
    assert(pan.ready());
    auto a = pan.angles();
    printf("tilt %.1f, pitch %.1f, roll %.1f\n", a.tilt, a.pitch, a.roll);
    assert(fabsf(a.tilt - tilt) < 0.15f);
    assert(fabsf(a.pitch - pitch) < 0.15f);
    assert(fabsf(a.roll - roll) < 0.15f);
  };
  for (int i = 0; i < 80; ++i) sample(0, 0, 1, 10);
  assert(!pan.ready());
  for (int i = 0; i < 60; ++i) sample(0, 0, 1);
  check(0, 0, 0);
  // 水平のまま回す、横に振る、強い衝撃を受ける
  for (int i = 0; i < 100; ++i) sample(0, 0, 1, 0, 0, 90);
  for (int i = 0; i < 20; ++i) sample(0.2f, 0, 1);
  sample(0, 5, 1);
  check(0, 0, 0);

  // 前後。自動ゼロの直前まで傾きと基準を保持する。
  const float rad = (float)M_PI / 180;
  for (int i = 1; i <= 30; ++i) sample(0, -sinf(i*rad), cosf(i*rad), -100);
  check(30, 30, 0);
  for (int i = 0; i < 1000; ++i) sample(0, -0.5f, cosf(30*rad));
  check(30, 30, 0);
  for (int i = 29; i >= -30; --i) sample(0, -sinf(i*rad), cosf(i*rad), 100);
  check(30, -30, 0);
  // 斜めに取り付けた姿勢でゼロ合わせし直す。
  pan.reset();
  assert(!pan.ready());
  for (int i = 0; i < 60; ++i) sample(0, 0.5f, cosf(30*rad));
  check(0, 0, 0);
  for (int i = 1; i <= 30; ++i) sample(0, sinf((30-i)*rad), cosf((30-i)*rad), -100);
  check(30, 30, 0);

  pan.reset();
  for (int i = 0; i < 60; ++i) sample(0, 0, 1);
  for (int i = 1; i <= 45; ++i) sample(-sinf(i*rad), 0, cosf(i*rad), 0, 100);
  check(45, 0, 45);
  for (int i = 44; i >= -45; --i) sample(-sinf(i*rad), 0, cosf(i*rad), 0, -100);
  check(45, 0, -45);
  // 欠測時に回転していても、静止後は重力に合わせ直す。
  us += 250000;
  for (int i = 0; i < 60; ++i) sample(0, 0, -1);
  check(180, 0, 0);
  for (int i = 0; i < 60; ++i) sample(-0.5f, -0.5f, sqrtf(0.5f));
  check(45, 30, 30);

  // 静止 10 秒の途中で micros() が一周しても早まらない。
  pan.reset();
  us = 0u - 5000000u;
  for (int i = 0; i < 60; ++i) sample(0, 0, 1);
  for (int i = 1; i <= 30; ++i) sample(0, -sinf(i*rad), cosf(i*rad), -100);
  auto rest = [&](int n) {
    for (int i = 0; i < n; ++i) sample(0, -0.5f, cosf(30*rad));
  };
  rest(1000);  // 100 Hz で最初の静止サンプルから 9.99 秒
  check(30, 30, 0);
  rest(1);
  check(0, 0, 0);
  assert(pan.autoZeroed());
  rest(200);
  assert(!pan.autoZeroed());
  // 同じ姿勢のまま 24 時間。タイマーが何周しても再発動しない。
  for (int i = 0; i < 24 * 3600 * 100; ++i) {
    rest(1);
    assert(pan.ready() && !pan.autoZeroed());
  }
  check(0, 0, 0);

  // 元の水平に戻す。途中の欠測や衝撃をまたいで静止時間を足さない。
  for (int i = 29; i >= 0; --i) sample(0, -sinf(i*rad), cosf(i*rad), 100);
  check(30, -30, 0);
  auto flat = [&](int n) {
    for (int i = 0; i < n; ++i) sample(0, 0, 1);
  };
  flat(600);
  us += 250000;
  flat(600);
  sample(0, 0, 2);
  flat(600);
  check(30, -30, 0);
  flat(401);
  assert(pan.autoZeroed());
  check(0, 0, 0);

  // 1 サンプルの差が微小でも、ゆっくり動かし続けたら自動ゼロにしない。
  for (int i = 1; i <= 4500; ++i) {
    float a = 0.002f * i * rad;
    sample(0, -sinf(a), cosf(a), -0.2f);
    if (i >= 200) assert(!pan.autoZeroed());
  }
  check(9, 9, 0);
  // A を押しても表示を消さず、次のサンプルから追従する。
  pan.setZero();
  check(0, 0, 0);
  sample(0, -sinf(10*rad), cosf(10*rad), -100);
  check(1, 1, 0);

  // 机の振動や短いサンプル遅延があっても、姿勢が一定なら復帰する。
  pan.reset();
  flat(60);
  for (int i = 1; i <= 30; ++i) sample(0, -sinf(i*rad), cosf(i*rad), -100);
  for (int i = 0; i < 10; ++i) {
    rest(89);
    us += 90000;
    rest(1);
    sample(0, -0.5f, cosf(30*rad), 0, 0, 7);
  }
  sample(0, -0.5f, cosf(30*rad), 0, 0, 7);
  assert(!pan.autoZeroed());
  rest(40);
  assert(pan.autoZeroed());
  check(0, 0, 0);
}
