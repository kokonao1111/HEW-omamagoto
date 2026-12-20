// 100 Hz の合成データ。静止時にセンサーが上を向いて示す値を 1.01 g とする。
#include "height.h"

#include <assert.h>
#include <initializer_list>
#include <math.h>
#include <stdio.h>

int main() {
  HeightEstimator h;
  uint32_t us = 0xfff80000;  // 校正中に micros() が一周する
  auto sample = [&](float vertical = 0, float sideways = 0, float gyro = 0) {
    us += 10000;
    float g = 1.01f + vertical / 980.665f + 0.002f * sinf(us * 0.0001f);
    // 斜めに固定し、鉛直方向を (0.6, 0, 0.8) とする
    h.update(us, 0.6f * g, sideways, 0.8f * g, gyro, 0, 0);
  };
  auto still = [&](int count) {
    for (int i = 0; i < count; ++i) sample();
  };
  auto check = [&](float expected) {
    printf("expected %+.1f cm, estimated %+.2f cm\n", expected, h.cm());
    assert(h.state() == HeightEstimator::HOLD);
    assert(fabsf(h.cm() - expected) < 1.0f);
  };

  for (int i = 0; i < 150; ++i) sample(0, 0, 30);
  assert(h.state() == HeightEstimator::ZEROING);
  still(150);
  check(0);
  // フライパンでは HOLD に入った瞬間の値から 0.5 秒かけて戻る。
  auto lift = [&]() {
    for (int i = 0; i < 40; ++i) sample(125);
    for (int i = 0; i < 40; ++i) sample(-125);
    assert(h.state() == HeightEstimator::MOVING);
    for (int i = 0; i < 60 && h.state() == HeightEstimator::MOVING; ++i) sample();
    check(20);
  };
  lift();
  float last = h.cm();
  for (int i = 1; i <= 50; ++i) {
    sample();
    assert(h.state() == HeightEstimator::HOLD);
    assert(h.cm() >= 0 && h.cm() < last && last - h.cm() < 0.7f);
    if (i == 25) check(10);
    last = h.cm();
  }
  assert(h.cm() == 0);
  still(100);
  check(0);
  lift();
  still(25);
  check(10);
  float interrupted = h.cm();
  sample(125);
  assert(h.state() == HeightEstimator::MOVING && fabsf(h.cm() - interrupted) < 0.8f);
  for (int i = 0; i < 20; ++i) sample(125);
  assert(h.cm() > interrupted + 1);
  // 速度の推定だけが残っても、手を止めたら滑らかに 0 へ戻る。
  still(45);
  assert(h.returning());
  still(60);
  check(0);
  assert(h.cm() == 0);
  // 下降で 0 に当たった直後、古い負の変位や速度を打ち消す時間なしで上がる。
  for (int i = 0; i < 100; ++i) sample(-125);
  assert(h.cm() == 0);
  sample(125);
  assert(h.cm() > 0);
  for (int i = 1; i < 40; ++i) sample(125);
  assert(fabsf(h.cm() - 10) < 0.5f);

  // フライパンは 8 秒の積分上限を超えてもボタンなしで次の動きに反応する。
  h.reset();
  still(150);
  for (int i = 0; i < 805; ++i) {
    sample(100);
    assert(h.state() != HeightEstimator::TIMEOUT);
  }
  still(160);
  check(0);
  lift();
  h.reset(HeightEstimator::MEASURE);
  still(150);
  // 0.4 秒ずつ加速・減速。125 cm/s² × (0.4 s)² = 20 cm
  for (int i = 0; i < 40; ++i) sample(125);
  assert(h.state() == HeightEstimator::MOVING && h.cm() > 8);
  for (int i = 0; i < 40; ++i) sample(-125);
  still(60);
  check(20);
  still(6000);
  check(20);
  // 等速区間があっても途中で止まった扱いにしない
  for (int i = 0; i < 20; ++i) sample(-125);
  still(60);
  assert(h.state() == HeightEstimator::MOVING);
  for (int i = 0; i < 20; ++i) sample(125);
  still(60);
  check(0);
  for (int i = 0; i < 40; ++i) sample(0, 0.15f);
  for (int i = 0; i < 40; ++i) sample(0, -0.15f);
  still(60);
  check(0);
  // 1 秒の滑らかな下降。加速度の振幅を 2π × 移動距離 / 秒数² にする
  for (int i = 0; i < 100; ++i) {
    sample(-2 * M_PI * 10 * sinf(2 * M_PI * i / 100));
    assert(h.cm() >= 0 && !signbit(h.cm()));
  }
  still(60);
  check(0);
  assert(h.cm() == 0);
  // 負のずれを次の持ち上げに持ち越さない。
  for (int i = 0; i < 40; ++i) sample(125);
  for (int i = 0; i < 40; ++i) sample(-125);
  still(60);
  check(20);
  h.reset();
  assert(h.state() == HeightEstimator::ZEROING);
  still(150);
  check(0);
  us += 60000;
  sample();
  check(0);  // 静止中に 70 ms だけ途切れても保持する
  for (int i = 0; i < 40; ++i) sample(125);
  float before_gap = h.cm();
  us += 200000;
  sample();
  assert(h.state() == HeightEstimator::MOVING && h.cm() == before_gap);
  for (int i = 0; i < 40; ++i) sample(-125);
  still(60);
  check(20);
  us += 1000000;
  sample();
  check(20);
  h.reset();
  still(150);
  for (int i = 0; i < 900; ++i) sample(100);
  assert(h.state() == HeightEstimator::TIMEOUT);
  h.reset();
  still(150);
  h.update(us += 10000, 0, 0, 3.9f, 0, 0, 0);
  assert(h.state() == HeightEstimator::MOVING);
  // どの軸も単独ではしきい値未満だが、合成で約 4.19 g。
  h.update(us += 10000, 0.965f, -2.119f, 3.488f, 0, 0, 0);
  assert(h.state() == HeightEstimator::IMPACT);
  assert(fabsf(h.impactG() - 4.19f) < 0.01f);
  still(50);  // 最初の静止サンプルから 490 ms
  assert(!h.autoZeroed());
  sample();
  check(0);
  assert(h.autoZeroed());
  still(200);
  assert(!h.autoZeroed());

  // 強い衝撃、回転、欠測があるたび、連続静止の 0.5 秒を取り直す。
  h.update(us += 10000, 4.7f, 0, 0, 0, 0, 0);
  still(40);
  sample(0, 0, 50);
  still(40);
  assert(h.state() == HeightEstimator::IMPACT);
  sample(100);
  still(40);
  assert(h.state() == HeightEstimator::IMPACT);
  us += 80000;
  still(40);
  assert(h.state() == HeightEstimator::IMPACT);
  h.update(us += 10000, 0, 4.1f, 0, 0, 0, 0);
  still(50);
  assert(h.state() == HeightEstimator::IMPACT);
  sample();
  assert(h.autoZeroed());
  // 再校正後はそのまま次の測定を開始できる。
  for (int i = 0; i < 40; ++i) sample(125);
  for (int i = 0; i < 40; ++i) sample(-125);
  still(60);
  check(20);
  h.reset();
  assert(h.state() == HeightEstimator::ZEROING);

  // 3 秒を超える持ち上げ。0.2 秒で 12.5 cm/s まで加速し、等速 3 秒、減速 0.2 秒。
  h.reset();
  still(150);
  for (int i = 0; i < 20; ++i) sample(62.5f);
  still(300);
  assert(h.state() == HeightEstimator::MOVING);
  for (int i = 0; i < 20; ++i) sample(-62.5f);
  // 手に持って静止したときに、小さな揺れで毎回判定がやり直しにならないこと
  for (int i = 0; i < 100; ++i) sample(24 * cosf(2 * M_PI * 8 * (i + 0.5f) / 100));
  check(40);

  // 急な動きの後、積分誤差で速度が 9 cm/s 残った場合。十分な減速後の静止を拾う。
  h.reset();
  still(150);
  for (int i = 0; i < 20; ++i) sample(160);
  for (int i = 0; i < 20; ++i) sample(-115);
  still(100);
  assert(h.state() == HeightEstimator::HOLD);
  float settled = h.cm();
  still(800);
  check(settled);

  // 1 秒で本体を 30 度傾けながら 20 cm 上昇し、傾けたまま停止する。
  h.reset();
  for (int i = -150; i <= 160; ++i) {
    float t = i < 0 ? 0 : i > 100 ? 1 : i * 0.01f;
    float angle = t * M_PI / 6;
    float g = 1 + 2 * M_PI * 20 * sinf(2 * M_PI * t) / 980.665f;
    us += 10000;
    h.update(us, 0, g * sinf(angle), g * cosf(angle), i > 0 && i <= 100 ? 30 : 0, 0, 0);
  }
  check(20);

  // 位置を固定して 90 度ずつ回す。静止時の角速度には 1.5 度/秒のずれがある。
  // 向きによって 1 g の読みが少し変わっても、上下移動として積算しない。
  h.reset();
  float worst = 0;
  for (int i = -150; i <= 500; ++i) {
    int j = i <= 0 ? 0 : i > 400 ? 400 : i;
    float angle = j * M_PI / 200;
    float g = 1 - 0.012f * sinf(angle);
    us += 10000;
    h.update(us, g * sinf(angle), 0, g * cosf(angle), 0,
             (i > 0 && i <= 400 ? -90 : 0) + 1.5f, 0);
    worst = fmaxf(worst, fabsf(h.cm()));
  }
  printf("rotation only: max %.2f cm\n", worst);
  check(0);
  assert(worst < 0.5f);

  // 斜めの軸で 180 度裏返しながら 35 cm 上げ、戻す。3 軸のオフセットを含める。
  HeightEstimator::Bias bias = {-0.023f, 0.001f, -0.002f};
  h = HeightEstimator(bias);
  h.reset(HeightEstimator::MEASURE);
  auto flip = [&](float angle, float speed, float acceleration) {
    us += 10000;
    float g = 1 + acceleration / 980.665f;
    h.update(us, bias.x - 0.6f * g * sinf(angle), bias.y + 0.8f * g * sinf(angle),
             bias.z + g * cosf(angle), 0.8f * speed + 1.2f, 0.6f * speed - 0.7f, 0.4f);
  };
  for (int i = 0; i < 150; ++i) flip(0, 0, 0);
  for (int direction : {1, -1}) {
    for (int i = 1; i <= 100; ++i) {
      float t = direction > 0 ? i * 0.01f : 1 - i * 0.01f;
      flip(M_PI * t, 180 * direction, 2 * M_PI * 35 * sinf(2 * M_PI * t));
    }
    for (int i = 0; i < 70; ++i) flip(direction > 0 ? M_PI : 0, 0, 0);
    check(direction > 0 ? 35 : 0);
  }

  // 上げ下げの推定に 5 cm のずれが残った例。上で止めても基準は変えない。
  auto move = [&](float cm) {
    for (int i = 0; i < 100; ++i) sample(2 * M_PI * cm * sinf(2 * M_PI * i / 100));
  };
  auto contact = [&]() {
    sample(250);
    sample(-250);
  };
  h = HeightEstimator();
  h.reset(HeightEstimator::MEASURE);
  still(150);
  move(25);
  still(200);
  check(25);
  move(-30);
  contact();
  still(45);
  check(0);
  assert(!h.autoZeroed());
  still(100);
  check(0);
  assert(h.autoZeroed());
  still(200);
  assert(!h.autoZeroed());

  // 5 cm の高さで手を止めただけ、または高い場所に置いた場合はリセットしない。
  move(25);
  still(100);
  move(-20);
  still(300);
  check(5);
  move(25);
  still(100);
  move(-15);
  contact();
  still(300);
  check(15);

  // 机に戻したときと向きが違う場合は、衝撃があってもゼロにはしない。
  h.reset();
  still(150);
  move(25);
  still(100);
  move(-20);
  contact();
  for (int i = 1; i <= 350; ++i) {
    float angle = (i > 50 ? 50 : i) * 0.01f;
    us += 10000;
    h.update(us, 0.606f, 0.808f * sinf(angle), 0.808f * cosf(angle),
             i <= 50 ? 57.296f : 0, 0, 0);
  }
  check(5);
}
