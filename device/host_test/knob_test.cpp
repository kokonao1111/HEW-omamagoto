// つまみ判定（src/knob.cpp）を Mac 上で合成データで確かめる
//   画面を正面に向けて、前から見て右回りに deg 回したときの加速度 = 画面の中で重力の向きが逆に回る
//   （右回りだと atan2(ax, ay) が減る。2026-12-15 実機で確かめた）
#include <math.h>
#include <stdio.h>

#include "knob.h"

static int failed = 0;

static void feed(KnobDetector& k, float deg, int n = 100, float noise = 0) {
  float r = -deg * (float)M_PI / 180;
  for (int i = 0; i < n; i++) {
    float e = noise * sinf(i * 1.7f);
    k.update(sinf(r) + e, cosf(r) - e, 0.02f);
  }
}

static void expect(const char* name, bool ok) {
  if (!ok) failed++;
  printf("%s  %s\n", ok ? "OK  " : "FAIL", name);
}

// 実際に回すように、少しずつ（1 度ずつ）角度を変える
static void turn(KnobDetector& k, float& now, float to) {
  float step = to > now ? 1.0f : -1.0f;
  while (fabsf(to - now) > 0.5f) {
    now += step;
    feed(k, now, 5);
  }
  feed(k, now);
}

int main() {
  // 貼り方がずれていて「切」が 200 度の位置でも、長押しで合わせた位置から角度が出るか
  {
    KnobDetector k;
    feed(k, 200);
    k.setZero();
    float now = 200;
    struct { float turn; int level; } steps[] = {
        {0, 0}, {10, 0}, {20, 1}, {80, 1}, {95, 2}, {170, 2}, {185, 3}, {260, 3},
        {300, 3}, {350, 3}, {400, 3},  // 270 度より先も強のまま（1 周を超えても）
        {175, 3},  // 戻すときは 8 度余計に戻すまで下げない
        {170, 2}, {80, 1}, {5, 0},
        {-30, 0}, {-100, 0},  // 左回りに回した分は 0 度（切）
        {0, 0}, {30, 1},
    };
    bool ok = true;
    for (auto& s : steps) {
      turn(k, now, 200 + s.turn);
      if (k.level() != s.level) {
        ok = false;
        printf("      %+.0f 度で段階 %d（期待 %d、角度 %.0f）\n", s.turn, k.level(), s.level, k.angle());
      }
    }
    expect("右回りに 切 15 未満・弱 15〜90・中 90〜180・強 180 以上（戻すときは 8 度の余裕、左回りは切）", ok);
  }
  // 重力の向き（atan2(ax, ay)）が増える向き＝左回りでは数えない
  {
    KnobDetector k;
    k.update(0, 1, 0.02f);
    k.setZero();
    for (int d = 0; d <= 100; d++) {
      float r = d * (float)M_PI / 180;
      for (int i = 0; i < 5; i++) k.update(sinf(r), cosf(r), 0.02f);
    }
    expect("左回りに 100 度回しても切のまま", k.level() == 0 && k.angle() == 0);
  }
  // 起動直後（道のりがわからないとき）は今の向きで決める：逆に 45 度以内なら切、それより先は決めた向きに回したとみなす
  {
    KnobConfig c;
    bool ok = true;
    struct { float at; int level; } cases[] = {{-30, 0}, {50, 1}, {120, 2}, {200, 3}, {290, 3}};
    for (auto& cs : cases) {
      KnobDetector k(c);
      k.setZero(-10);  // 右に 10 度の位置（atan2 では -10 度）を切にする
      feed(k, 10 + cs.at);
      if (k.level() != cs.level) {
        ok = false;
        printf("      起動時 %+.0f 度で段階 %d（期待 %d）\n", cs.at, k.level(), cs.level);
      }
    }
    expect("起動時の位置から段階が決まる（左に 45 度以内は切）", ok);
  }
  // 境目（90 度）付近で揺らしても段階がばたつかないか
  {
    KnobDetector k;
    feed(k, 0);
    k.setZero();
    float now = 0;
    turn(k, now, 91);
    int flips = 0, last = k.level();
    for (int i = 0; i < 50; i++) {
      feed(k, 91 + ((i % 2) ? -4.0f : 4.0f), 20, 0.02f);
      if (k.level() != last) {
        flips++;
        last = k.level();
      }
    }
    expect("境目 91±4 度で 50 回揺らしても段階が変わらない", flips == 0);
  }
  // 平置き（画面が上向き）では角度を出さない
  {
    KnobDetector k;
    for (int i = 0; i < 100; i++) k.update(0.05f, 0.05f, 1.0f);
    expect("平置きでは角度を出さない", !k.valid());
  }
  // 起動直後に違う段階を出さない（2026-09-30 の実機で起動直後に一瞬 HIGH が出た不具合）
  {
    KnobDetector k;
    int changes = 0;
    for (int i = 0; i < 200; i++) changes += k.update(0.0f, 1.0f, 0.02f);
    expect("起動直後に段階が変わらない", changes == 0 && k.level() == 0);
  }
  return failed ? 1 : 0;
}
