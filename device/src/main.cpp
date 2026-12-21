// センサーデバイス共通ファームウェア（要件定義書 5.1〜5.2、5.4、6.2、6.6）
// イベントは 1 行 1 JSON で、BLE（サーバーがつながっているとき）と USB シリアルの両方に出す。
//   USB シリアルは pio device monitor で見られる。BLE は tools/ble_monitor.py で見られる。
//
// 画面：MAC アドレス（サーバーの設定で役割を決めるときに使う）、バッテリー、傾き、振った回数、つまみの角度と段階
// ボタン A を押す：振った回数を 0 に戻す
// ボタン A を長押し：今の位置をつまみの「切」にする（本体に保存するので電源を切っても残る）
// ボタン B：フライパンの傾き表示・終了。測定中の A はゼロ合わせ
// シリアルに r を送る：センサーの生データ（raw,ts,ax,ay,az,tilt）の出力を切り替える。しきい値の調整用
#include <ArduinoJson.h>
#include <M5Unified.h>
#include <Preferences.h>
#include <esp_mac.h>

#include "ble.h"
#include "height.h"
#include "knob.h"
#include "shake.h"
#include "tilt.h"

static constexpr uint32_t BATTERY_INTERVAL_MS = 30000;
static constexpr uint32_t SCREEN_INTERVAL_MS = 100;
// つまみ：段階が変わったときだけでなく、回しているあいだも角度を送る（Unity のつまみを本物と同じに回す。2026-12-21）。
// これだけ角度が変わったら、これより短い間隔では送らない
static constexpr float KNOB_SEND_STEP_DEG = 3.0f;
static constexpr uint32_t KNOB_SEND_INTERVAL_MS = 40;

static char device_id[18];  // "AA:BB:CC:DD:EE:FF"
static uint32_t seq = 0;
static ShakeDetector shake;
static uint32_t shake_count = 0;
static float last_intensity = 0;
static KnobDetector knob;
static Preferences prefs;
static bool raw_mode = false;
enum class Screen { Normal, Tilt, Height };
static Screen screen = Screen::Normal;
static PanTilt pan;
static uint32_t last_tilt_ms = 0;
static HeightEstimator::Bias accel_bias = {};
static bool log_imu = false;
static HeightEstimator height;
static const char* const HEIGHT_STATES[] = {"ZEROING", "HOLD", "MOVING", "TIMEOUT", "HIGH G"};

static void setScreen(Screen next, HeightEstimator::Mode mode = HeightEstimator::PAN) {
  screen = next;
  // USB モニターを閉じたときの送信待ち（標準 100 ms）で IMU の読み取りを止めない。
  Serial.setTxTimeoutMs(next == Screen::Normal ? 100 : 2);
  if (next == Screen::Height) height.reset(mode);
  if (next == Screen::Tilt) pan.reset();
  M5.Display.fillScreen(TFT_BLACK);
}

static void showHeight(uint32_t now) {
  auto& d = M5.Display;
  auto state = height.state();
  bool valid = state == HeightEstimator::HOLD || state == HeightEstimator::MOVING;
  d.startWrite();
  d.setCursor(6, 18);
  d.setTextSize(2);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.print(height.mode() == HeightEstimator::PAN ? "PAN    cm" : "HEIGHT cm");
  d.setCursor(6, 69);
  d.setTextSize(3);
  d.setTextColor(state == HeightEstimator::HOLD ? TFT_GREEN : TFT_YELLOW, TFT_BLACK);
  if (valid) d.printf("%+6.1f ", height.cm());
  else d.print("  ---  ");
  d.setCursor(6, 121);
  d.setTextSize(2);
  const char* status = height.autoZeroed() ? "AUTO ZERO" : HEIGHT_STATES[state];
  d.printf("%-9s", status);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.setTextSize(1);
  d.setCursor(6, 140);
  if (state == HeightEstimator::IMPACT) {
    d.printf("%4.2f g > %.1f g       ", height.impactG(), HeightEstimator::max_accel_g);
  } else {
    d.print("                    ");
  }
  d.setCursor(6, 155);
  d.printf("%-20s", state == HeightEstimator::ZEROING ? "Keep still for 1s" :
                      state == HeightEstimator::IMPACT ? "Keep still for 0.5s" :
                      state == HeightEstimator::TIMEOUT ? "Press A to retry" : "");
  d.setCursor(6, 197);
  d.print("A  Set zero");
  d.setCursor(6, 213);
  d.print("B  Exit");
  d.endWrite();

  // 実験値は USB だけに出す。BLE のイベント形式・連番は変えない。
  if (valid) Serial.printf("height,%lu,%s,%.2f\n", (unsigned long)now, status, height.cm());
  else Serial.printf("height,%lu,%s,\n", (unsigned long)now, status);
}

static const char* const LEVEL_NAMES[] = {"OFF", "LOW", "MID", "HIGH"};

static void send(JsonDocument& doc) {
  doc["device"] = device_id;
  doc["ts"] = millis();
  doc["seq"] = ++seq;
  char line[256];
  size_t len = serializeJson(doc, line, sizeof(line));
  Serial.write(line, len);
  Serial.println();
  ble::send(line, len);
}

static void showTilt(uint32_t now) {
  bool stale = now - last_tilt_ms >= 250;
  bool valid = pan.ready() && !stale;
  PanAngles a = valid ? pan.angles() : PanAngles{};
  auto& d = M5.Display;
  d.startWrite();
  d.setTextSize(2);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.setCursor(6, 14);
  d.print("TILT  deg");
  d.setCursor(6, 50);
  d.setTextSize(4);
  d.setTextColor(!valid ? TFT_YELLOW : a.tilt >= 30 ? TFT_GREEN : TFT_WHITE, TFT_BLACK);
  if (valid) d.printf("%5.1f", a.tilt);
  else d.print("  ---");
  d.setTextSize(2);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.setCursor(6, 105);
  if (valid) d.printf("F/B %5.1f", fabsf(a.pitch) < 0.05f ? 0.0f : a.pitch);
  else d.print("F/B   ---");
  d.setCursor(6, 135);
  if (valid) d.printf("L/R %5.1f", fabsf(a.roll) < 0.05f ? 0.0f : a.roll);
  else d.print("L/R   ---");
  d.setTextSize(1);
  d.setCursor(6, 167);
  d.printf("%-20s", stale ? "No IMU data" : !valid ? "Keep still for 0.5s" :
                      pan.autoZeroed() ? "AUTO ZERO" : "");
  d.setCursor(6, 197);
  d.print("A  Set zero");
  d.setCursor(6, 213);
  d.print("B  Exit");
  d.endWrite();

  if (!valid) return;
  JsonDocument doc;
  doc["event"] = "tilt";
  doc["tilt"] = (int)lroundf(a.tilt);
  doc["pitch"] = (int)lroundf(a.pitch);
  doc["roll"] = (int)lroundf(a.roll);
  if (pan.autoZeroed()) doc["autoZero"] = true;
  send(doc);
}

static void sendBattery() {
  JsonDocument doc;
  doc["event"] = "battery";
  doc["percent"] = M5.Power.getBatteryLevel();
  send(doc);
}

static void drawScreen() {
  auto& d = M5.Display;
  d.startWrite();
  d.setCursor(0, 0);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.setTextSize(1);
  d.printf("%s\n", device_id);
  d.printf("bat %3d%%  %s\n\n", M5.Power.getBatteryLevel(), M5.Power.isCharging() ? "chg" : "   ");

  d.setTextSize(2);
  float tilt = shake.tilt();
  d.setTextColor(tilt >= 45 ? TFT_GREEN : TFT_DARKGREY, TFT_BLACK);
  d.printf("tilt %4d\n", (int)lroundf(tilt));
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.printf("\n");
  d.setTextSize(4);
  d.printf("%4lu\n", (unsigned long)shake_count);
  d.setTextSize(1);
  d.printf("last %.2f\n\n", last_intensity);

  d.setTextSize(2);
  if (knob.valid()) {
    d.printf("knob %4d\n", (int)lroundf(knob.angle()));
    d.setTextColor(knob.level() > 0 ? TFT_ORANGE : TFT_DARKGREY, TFT_BLACK);
    d.printf("%-5s\n\n", LEVEL_NAMES[knob.level()]);
  } else {
    d.printf("knob  ---\n");
    d.setTextColor(TFT_DARKGREY, TFT_BLACK);
    d.printf("flat \n\n");
  }
  d.setTextSize(1);
  d.setTextColor(TFT_WHITE, TFT_BLACK);
  d.printf("%s\n", ble::name());
  if (ble::connected()) {
    d.setTextColor(TFT_GREEN, TFT_BLACK);
    d.printf("BLE connected \n");
  } else {
    d.setTextColor(TFT_YELLOW, TFT_BLACK);
    d.printf("BLE waiting   \n");
  }
  d.print("B  Tilt");
  d.endWrite();
}

void setup() {
  auto cfg = M5.config();
  M5.begin(cfg);
  Serial.begin(115200);

  uint8_t mac[6];
  esp_read_mac(mac, ESP_MAC_WIFI_STA);
  snprintf(device_id, sizeof(device_id), "%02X:%02X:%02X:%02X:%02X:%02X",
           mac[0], mac[1], mac[2], mac[3], mac[4], mac[5]);

  // この個体を 8 方向で静止させたログから、加速度の球の中心を最小二乗で推定。
  // フライパンの傾きと高さだけで補正し、他の個体や振り・つまみの入力には適用しない。
  if (strcmp(device_id, "AC:27:6E:D3:5C:3C") == 0) {
    accel_bias = {-0.02357f, -0.00082f, -0.00157f};
    height = HeightEstimator(accel_bias);
  }

  M5.Display.setRotation(0);  // 縦向き。USB が下
  M5.Display.fillScreen(TFT_BLACK);

  ble::begin(device_id);

  prefs.begin("device");
  if (prefs.isKey("knob_zero")) knob.setZero(prefs.getFloat("knob_zero"));

  JsonDocument doc;
  doc["event"] = "hello";
  doc["board"] = M5.getBoard();
  doc["imu"] = M5.Imu.isEnabled();
  send(doc);
  sendBattery();
}

void loop() {
  M5.update();
  uint32_t now = millis();

  if (M5.BtnB.wasClicked()) setScreen(screen == Screen::Normal ? Screen::Tilt : Screen::Normal);
  if (screen == Screen::Tilt) {
    if (M5.BtnA.wasClicked() && now - last_tilt_ms < 250) pan.setZero();
  } else if (screen == Screen::Height) {
    if (M5.BtnA.wasClicked()) height.reset();
  } else if (M5.BtnA.wasClicked()) {
    shake_count = 0;
    last_intensity = 0;
  }
  if (screen == Screen::Normal && M5.BtnA.wasHold() && knob.valid()) {
    knob.setZero();
    prefs.putFloat("knob_zero", knob.zero());
  }

  while (Serial.available()) {
    int cmd = Serial.read();
    if (cmd == 'r') raw_mode = !raw_mode;
    if (cmd == 'v') log_imu = !log_imu;
    if (cmd == 't') setScreen(Screen::Tilt);
    if (cmd == 'h') setScreen(Screen::Height);
    if (cmd == 'm') setScreen(Screen::Height, HeightEstimator::MEASURE);
    if (cmd == 'q') setScreen(Screen::Normal);
  }

  auto sensors = M5.Imu.update();
  if (sensors) {
    auto data = M5.Imu.getImuData();
    auto& a = data.accel;
    if (screen != Screen::Normal && (sensors & m5::IMU_Class::sensor_mask_accel)) {
      auto& w = data.gyro;
      if (screen == Screen::Tilt) {
        last_tilt_ms = now;
        pan.update(data.usec, a.x - accel_bias.x, a.y - accel_bias.y, a.z - accel_bias.z,
                   w.x, w.y, w.z);
      } else {
        height.update(data.usec, a.x, a.y, a.z, w.x, w.y, w.z);
      }
      if (log_imu) {
        Serial.printf("imu,%lu,%.6f,%.6f,%.6f,%.3f,%.3f,%.3f\n",
                      (unsigned long)data.usec, a.x, a.y, a.z, w.x, w.y, w.z);
      }
    }
    if (screen != Screen::Tilt) {
      Shake found;
      bool hit = shake.update(a.x, a.y, a.z, now, found);
      if (raw_mode) {
        Serial.printf("raw,%lu,%.3f,%.3f,%.3f,%.1f\n", (unsigned long)now, a.x, a.y, a.z, shake.tilt());
      }
      static float sent_knob_angle = 0;
      static uint32_t sent_knob_ms = 0;
      bool level_changed = knob.update(a.x, a.y, a.z);
      bool turned = knob.valid() && fabsf(knob.angle() - sent_knob_angle) >= KNOB_SEND_STEP_DEG &&
                    now - sent_knob_ms >= KNOB_SEND_INTERVAL_MS;
      if (level_changed || turned) {
        sent_knob_angle = knob.angle();
        sent_knob_ms = now;
        JsonDocument doc;
        doc["event"] = "knob";
        doc["level"] = knob.level();
        doc["angle"] = (int)lroundf(knob.angle());
        send(doc);
      }
      if (hit) {
        shake_count++;
        last_intensity = found.intensity;
        JsonDocument doc;
        doc["event"] = "shake";
        doc["intensity"] = roundf(found.intensity * 100) / 100;
        doc["tilt"] = (int)lroundf(found.tilt);
        send(doc);
      }
    }
  }

  static uint32_t last_battery = 0;
  if (now - last_battery >= BATTERY_INTERVAL_MS) {
    last_battery = now;
    sendBattery();
  }

  static uint32_t last_screen = 0;
  if (now - last_screen >= (screen == Screen::Height && height.returning() ? 33u : SCREEN_INTERVAL_MS)) {
    last_screen = now;
    if (screen == Screen::Tilt) showTilt(now);
    else if (screen == Screen::Height) showHeight(now);
    else drawScreen();
  }
}
