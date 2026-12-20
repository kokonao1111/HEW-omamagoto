#pragma once
#include <stdint.h>

// ゼロ合わせ時の水平面を基準にした傾き。単位は度。
struct PanAngles {
  float tilt;   // どの方向でも水平から 0〜180 度
  float pitch;  // 画面の上端を下げると正
  float roll;   // 画面の右端を下げると正
};

class PanTilt {
 public:
  void reset() { *this = PanTilt(); }
  void setZero();
  bool ready() const { return ready_; }
  bool autoZeroed() const { return notice_us_ != 0; }
  void update(uint32_t us, float ax, float ay, float az, float gx, float gy, float gz);
  PanAngles angles() const;

 private:
  void checkIdle(uint32_t us, bool still);
  uint32_t idle_since_us_ = 0, notice_us_ = 0;
  float idle_x_ = 0, idle_y_ = 0, idle_z_ = 0;
  bool timing_ = false, zeroed_until_move_ = false;
  bool ready_ = false;
  uint32_t last_us_ = 0, start_us_ = 0;
  unsigned samples_ = 0;
  float bx_ = 0, by_ = 0, bz_ = 0;  // ジャイロの静止時のずれ
  float x_ = 0, y_ = 0, z_ = 0;     // 現在の上方向
  float nx_ = 0, ny_ = 0, nz_ = 0;  // 基準の上方向
  float quiet_ = 0;
};
