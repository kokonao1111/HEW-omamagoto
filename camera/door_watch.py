#!/usr/bin/env python3
"""おもちゃの電子レンジの扉が「どれだけ開いているか（角度）」をカメラで見て、Unity の電子レンジの扉も同じだけ開く（試し用）。

しくみ（カメラは電子レンジを上から見る）:
  扉を閉めたときの映像を 1 枚覚えておき、今の映像との「ちがい」を見る。
  扉が開くと、扉のある所が閉めたときとちがって見える（台の色が何色でも使える。キッチン台も扉も木でもよい）。
  蝶番から角度を変えながら帯を引き、ちがいがいちばん多く乗る向きを「今の扉の向き」とする。
  蝶番と閉めた扉の先は、映像をクリックして決める（h キー）。いっぱいに開けた向きは、開けて o キーで自動で決まる。
  閉めたときを 0、開けたときを 1 として、その割合を本物の角度（--open-degrees、ふつう 90 度）に直して Unity に送る:
    {"event": "door", "open": true, "angle": 45.0}

  にんじん（学習モデルの「野菜」）も見て、扉が開いている間に扉の入り口で見えなくなり、
  そのまま扉が閉まったら「電子レンジに入れた」とする（今は画面とコンソールに出すだけ。Unity にはまだ送らない）。

  本番では、サーバー（server/）が画面にイベントを配る。この道具は試し用に、
  サーバーの代わりに ws://localhost:9000/screen を開いて、Unity に直接送る。
  なので、本物のサーバー（server/）を動かしているときは使えない（同じ 9000 番を使うため）。
  本物のサーバーを動かしているときは --server ws://localhost:9000/camera を付ける（2026-12-15）。
  そのときは 9000 番を開かず、カメラとしてサーバーへ送る（サーバーが Unity へそのまま流す）。

使い方（Windows）:
  .venv\\Scripts\\python camera\\door_watch.py --camera 2
  そのあと Unity でキッチンのシーンを再生すると、自動でつながる。

キー（カメラの窓で押す）:
  c : 扉を閉めて、手を外に出してから押す（「閉めた」の映像を覚える）
  h : 2 点をクリックする（蝶番 → 閉めた扉の先）
  o : 扉をいっぱいに開けて、手を外に出してから押す（開けた扉の向きを自動で決める）
  t : 判定とは関係なく、開け閉めを Unity に送る（つながりの確認用）
  q : 終わる
カメラが少し動いても（アームで付け外ししても）、1 秒ごとに映像の目印（木目・角など）を見比べて、自動で合わせ直す。
大きく向きを変えて、目印が合わなくなったときだけ、c と h をやり直す。
"""
import argparse
import asyncio
import json
import math
import platform
import sys
import threading
import time
from pathlib import Path

import cv2
import numpy as np

from PIL import Image, ImageDraw

sys.path.insert(0, str(Path(__file__).resolve().parent))
import util  # noqa: E402
from alignment import CameraAlignment, transform_points  # noqa: E402
from camera_source import open_or_exit, source_name  # noqa: E402
from pan_detect import PanFinder  # noqa: E402
from veg_orient import carrot_angle  # noqa: E402
from sender import Sender  # noqa: E402
from util import draw_lines  # noqa: E402

ROOT = Path(__file__).resolve().parent.parent
CONFIG_DIR = ROOT / "camera" / "config"
SCALE = 0.5  # 計算は半分の大きさの画像でする（速くするため）
MAX_FRACTION = 1.2  # 「いっぱいに開けた」として決めた所の 120% まで見る（もっと大きく開ける人もいるため）
DIFF_THRESHOLD = 28  # 閉めたときと、これだけ明るさがちがえば「変わった」とする（0〜255）
MIN_TURN = 8  # これより小さい角度は探さない（もともと扉があった所と区別できないため）。見つからなければ閉まっている
FOUND_SCORE = 0.35  # 帯の上の、これだけの割合が「変わった」なら、そこに扉がある
LEFT_SCORE = 0.3  # 閉めた扉の所が、これだけ変わっていたら「扉が閉めた所からどいた」
BAND_OFFSETS = (-4, 0, 4)  # 線を 1 本でなく、横に少しずらした 3 本の帯で見る（少しずれていても拾えるように）
MISS_DIR = ROOT / "camera" / "captures" / "door_miss"  # 扉が見つからなかったときの映像（原因を調べる用）
MAX_MISS_IMAGES = 10
SNAPSHOT_PATH = ROOT / "camera" / "captures" / "door_view.jpg"  # 今の画面（1 秒ごとに上書き）
DISPLAY_SCALE = 0.6  # 窓に出すときの大きさ（元の映像の何倍か）
CLICK_NAMES = ["蝶番（扉の回る軸）", "閉めた扉の先"]
OPEN_CLICK_NAMES = ["開けた扉の、蝶番の側のはし", "開けた扉の先"]  # j キー（2026-12-15。o の自動で見つからないとき）
# f キー：電子レンジの前の空いている所の 4 すみ（料理する人から見た向き。12-15。センターのカメラに写らないので、こちらで見る）
FRONT_CLICK_NAMES = ["電子レンジの前の所：左手前", "電子レンジの前の所：右手前", "電子レンジの前の所：右奥", "電子レンジの前の所：左奥"]
FRONT_ZONE = "microwave_front"  # Unity へ送る items の zone。x・y はこの所の中の 0〜1（x：人の左 → 右、y：手前 → 奥）
FRONT_ITEMS = ("broccoli", "carrot", "lettuce", "pepper", "eggplant", "onion")  # この所で送る物（学習モデルのクラスの名前）。12-21：kitchen7 にしたので、ナス・玉ねぎも足した
FRONT_MIN_CONF = 0.4
FRONT_SEND_SECONDS = 0.1  # items を送る間かく（Unity は 1 秒届かないと消す）
FRONT_SIZE_MM = (240, 170)  # この所の 横（電子レンジの横幅）・奥行き（台の手前から電子レンジの手前の面まで）mm。向きの角度用（12-15）
FRONT_COLOR = (255, 255, 0)  # 画面にかく色（水色。センターの「空いている所」と同じ）
# 見つけた物を画面に出すときの色（BGR。veg_watch.py と同じ色・包丁は紫）
SEEN_COLORS = {"pepper": (40, 160, 40), "broccoli": (90, 230, 120), "carrot": (40, 140, 255),
               "lettuce": (120, 255, 160), "knife": (255, 0, 255),
               "eggplant": (250, 166, 215), "onion": (72, 212, 255)}  # ナス・玉ねぎは tools/preview_pair.py と同じ色
CENTER_CALIB = CONFIG_DIR / "calib_cam4.json"  # センターのカメラの位置合わせ。そこに写る所の物は送らない（センターが送るので。12-15）
FOLLOW_SECONDS = 1.0  # これだけおきに、カメラのずれを計算し直す
DARK_VALUE = 75  # テープの印：これより暗い所を「黒」とする（0〜255）
DARK_MAX_SATURATION = 110  # テープの印：これより色がはっきりした所（赤い服など）は黒としない
# テープの線そのものから角度を測るときの決まり（2026-12-01。床や黒い金具を扉とまちがえて 56 度と出たので）
TAPE_MAX_WIDTH = 40        # テープの太さの上限（半分の大きさの画素）。これより太い黒い所（床・金具・影）は、テープではない
                           # （12-15：25 → 40。大きく開けると扉がカメラに近づいてテープが太く写り、25 をほんの少しこえて見失っていた）
TAPE_MIN_RATIO = 3.5       # テープの「長さ ÷ 太さ」の下限（細長い物だけ。12-15：5 → 3.5。太く写る分）
CLOSED_BAND_WIDTH = 25     # 閉めた扉のテープの帯の太さ（閉めたときにもう黒かった所でも、ここはテープ探しに使う）
TAPE_MIN_LENGTH = 0.35     # テープの長さの下限（扉の長さに対する割合）。手で少しかくれても見つかるように、短めでもよい
TAPE_HINGE_DISTANCE = 0.45  # テープの根もとが、蝶番からこれだけ（扉の長さに対する割合）より遠ければ、扉のテープではない
TAPE_HISTORY = 5           # 角度のゆれをおさえるため、最後の何回分の真ん中の値を使うか
WIDE_OPEN_FRACTION = 0.5   # これより大きく開いていて見失ったら、いっぱいに開いたとみなす（12-15）
CLOSED_TAPE_COVER = 0.3    # 閉めた扉のテープの線の上が、これより黒くなければ「閉まっていない」


# ======================== 閉めたときとのちがい ========================
def prepare(frame):
    """見比べやすい形にする：半分の大きさ・ぼかし・全体の明るさをそろえる（カメラが明るさを変えても同じに見えるように）"""
    small = cv2.resize(frame, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
    blurred = cv2.GaussianBlur(small, (5, 5), 0).astype(np.int16)
    return blurred - blurred.reshape(-1, 3).mean(axis=0).astype(np.int16)


def changed_mask(frame, closed):
    """閉めたときから変わった所を True にした画像（半分の大きさ）"""
    difference = np.abs(prepare(frame) - closed).max(axis=2)
    mask = (difference > DIFF_THRESHOLD).astype(np.uint8)
    return cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8)) > 0  # 小さなごみを消す


def dark_mask(frame):
    """黒いテープのような、暗くて色の薄い所を True にした画像（半分の大きさ）"""
    small = cv2.resize(frame, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_AREA)
    hsv = cv2.cvtColor(small, cv2.COLOR_BGR2HSV)
    mask = ((hsv[..., 2] < DARK_VALUE) & (hsv[..., 1] < DARK_MAX_SATURATION)).astype(np.uint8)
    return cv2.morphologyEx(mask, cv2.MORPH_OPEN, np.ones((3, 3), np.uint8)) > 0


def find_tape(frame):
    """扉の上の黒いテープ（黒くて細長い帯）を探して、両はしの点（元の大きさの画素）を返す。見つからなければ None。
    床のように黒くても太くて丸っこい所は、細長くないので選ばない"""
    mask = dark_mask(frame).astype(np.uint8)
    count, labels, stats, _ = cv2.connectedComponentsWithStats(mask)
    best, best_ratio = None, 0.0
    for i in range(1, count):
        if stats[i][4] < 200:
            continue
        ys, xs = np.nonzero(labels == i)
        points = np.stack([xs, ys], axis=1).astype(np.float32)
        center = points.mean(axis=0)
        eigenvalues, eigenvectors = np.linalg.eigh(np.cov((points - center).T))
        length, width = 4 * math.sqrt(max(eigenvalues[1], 1e-6)), 4 * math.sqrt(max(eigenvalues[0], 1e-6))
        if length < 100 or width > 30:
            continue  # 短すぎる・太すぎる（テープではない）
        if length / width > best_ratio:
            axis = eigenvectors[:, 1]
            along = (points - center) @ axis
            best = (center + axis * along.min(), center + axis * along.max())
            best_ratio = length / width
    if best is None:
        return None
    return [list(map(float, end / SCALE)) for end in best]


def rotate(direction, degrees):
    """向きを、画像の上で degrees 度回す（時計回りが +）"""
    angle = math.radians(degrees)
    cos, sin = math.cos(angle), math.sin(angle)
    return np.array([direction[0] * cos - direction[1] * sin, direction[0] * sin + direction[1] * cos])


def signed_angle(from_dir, to_dir):
    """from_dir から to_dir まで、何度回ったか（画像の上で。時計回りが +）"""
    return math.degrees(math.atan2(from_dir[0] * to_dir[1] - from_dir[1] * to_dir[0], from_dir @ to_dir))


# ======================== 扉の角度を測る ========================
class DoorAngle:
    """閉めたときの映像と 3 点（蝶番・閉めた扉の先・開けた扉の先）から、1 枚ごとに扉の角度を測る。

    覚えるもの（camera/config/ に保存）：閉めたときの映像（元の大きさ）と、その映像の上での 3 点。
    カメラが動いたら、CameraAlignment でずれを計算して、3 点と閉めたときの映像を今の映像に合わせてずらす。
    """

    def __init__(self, camera_number, open_degrees, tape=False):
        self.tape = tape  # 扉の上に黒いテープの印があるか（あれば、黒い所で扉を探す）
        self.path = CONFIG_DIR / f"door_cam{camera_number}.json"
        self.image_path = CONFIG_DIR / f"door_cam{camera_number}_closed.png"
        self.open_degrees = open_degrees  # いっぱいに開けたときの、本物の角度
        self.alignment = CameraAlignment()
        self.reference_frame = None  # 閉めたときの映像（覚えたときのカメラの向き）
        self.reference_points = None  # 覚えた映像の上での [蝶番, 閉めた扉の先, 開けた扉の先]
        self.transform = np.eye(3)  # 覚えた映像 → 今の映像 のずれ
        self.aligned_closed = None  # 閉めたときの映像を、今のカメラの向きにずらしたもの
        self.aligned_valid = None  # ずらした映像が届いている所（はみ出した所は比べない）
        self.fraction = None  # 今どれだけ開いているか（0 = 閉めた、1 = いっぱいに開けた）。わからなければ None
        self.score = 0.0
        self.aligned_ok = False
        self.recent_turns = []  # テープから測った、最後の何回分の角度（ゆれをおさえる）
        self.load()

    # ---- 形（今のカメラの向きでの 3 点から決まるもの） ----
    @property
    def ready(self):
        return self.has_open and self.reference_frame is not None and self.aligned_closed is not None

    @property
    def has_open(self):
        """開けた扉の向きが決まっているか（o を押したか）"""
        return self.reference_points is not None and abs(self.full_turn) > 5

    @property
    def points(self):
        """今のカメラの向きでの 3 点（元の大きさの画像の画素）"""
        if self.reference_points is None:
            return None
        return transform_points(self.reference_points, self.transform)

    @property
    def hinge(self):
        return np.array(self.points[0]) * SCALE

    @property
    def closed_dir(self):
        offset = np.array(self.points[1]) * SCALE - self.hinge
        return offset / np.linalg.norm(offset)

    @property
    def full_turn(self):
        """いっぱいに開けるまでに、画像の上で何度回るか（向きつき）"""
        offset = np.array(self.points[2]) * SCALE - self.hinge
        return signed_angle(self.closed_dir, offset / np.linalg.norm(offset))

    @property
    def length(self):
        """扉の長さ（半分の大きさの画像の画素）"""
        return float(np.linalg.norm(np.array(self.points[1]) * SCALE - self.hinge))

    @property
    def degrees(self):
        """今の扉の角度（本物の角度に直したもの）"""
        return None if self.fraction is None else self.fraction * self.open_degrees

    # ---- カメラのずれに合わせる ----
    def follow_camera(self, frame):
        """今の映像と覚えた映像を見比べて、ずれを計算し直す。合わなければ前のずれのまま。
        扉が開いていると、扉がふさいだ所の目印が合わず、ずれの計算が少し狂うので、閉まっているとき（またはまだわからないとき）だけ計算する"""
        if self.reference_frame is None:
            return
        if self.fraction is not None and self.fraction > 0:
            return
        transform = self.alignment.find(frame)
        self.aligned_ok = transform is not None
        if transform is not None:
            self.transform = transform
            self._warp_reference(frame.shape)

    def _warp_reference(self, shape):
        height, width = shape[:2]
        warped = cv2.warpPerspective(self.reference_frame, self.transform, (width, height))
        valid = cv2.warpPerspective(np.full(self.reference_frame.shape[:2], 255, np.uint8), self.transform, (width, height))
        valid = cv2.erode(valid, np.ones((9, 9), np.uint8))  # ふちは少し内側まで比べない
        self.aligned_closed = warped
        self.aligned_valid = cv2.resize(valid, None, fx=SCALE, fy=SCALE, interpolation=cv2.INTER_NEAREST) > 0
        # 閉めたときにもう黒かった所（床など）。テープの印のときは、ここを扉としない。ずれが変わったときだけ計算する
        self.was_black = cv2.dilate(dark_mask(warped).astype(np.uint8), np.ones((9, 9), np.uint8)) > 0

    def _refresh_reference(self):
        """覚えた映像が変わったら、目印を取り直す"""
        if self.reference_frame is not None:
            self.alignment.set_reference(self.reference_frame)

    # ---- 覚える ----
    def remember_closed(self, frame):
        """閉めたときの映像を覚え直す。3 点はもう決めてあれば、カメラのずれの分だけずらして引きつぐ。
        テープの印のときは、テープを探して、そこから蝶番と扉の先を決め直す（カメラが大きく動いても c だけで直る）"""
        if self.tape and self.relocate_from_tape(frame):
            return
        if self.reference_points is not None:
            transform = self.alignment.find(frame)  # 扉は閉まっているので、開き具合に関係なくずれを計算する
            if transform is not None:
                self.transform = transform
            self.reference_points = self.points  # 今のカメラの向きでの 3 点を、新しい基準にする
        self.reference_frame = frame.copy()
        self.transform = np.eye(3)
        self._refresh_reference()
        self._warp_reference(frame.shape)
        cv2.imwrite(str(self.image_path), frame)
        self.save()

    def auto_relocate(self, frame, max_turn=20):
        """起動したときなどに、自動で合わせ直す（テープの印のときだけ）。
        テープが見つかり、その向きが「閉めた扉」の向きに近ければ（max_turn 度以内）、扉は閉まっているとみなして、テープから合わせ直す"""
        if not self.tape or self.reference_points is None:
            return False
        ends = find_tape(frame)
        if ends is None:
            return False
        old_hinge = np.array(self.points[0])
        ends.sort(key=lambda end: np.linalg.norm(np.array(end) - old_hinge))
        tape_dir = np.array(ends[1]) - np.array(ends[0])
        if abs(signed_angle(self.closed_dir, tape_dir / np.linalg.norm(tape_dir))) > max_turn:
            return False  # 扉が開いているか、テープではない物。合わせ直さない
        return self.relocate_from_tape(frame)

    def relocate_from_tape(self, frame):
        """扉を閉めた映像からテープを探し、蝶番（テープの根もと）と閉めた扉の先を決め直す。
        開く向きと大きさ（いっぱいに開けると画像の上で何度回るか）は、前に覚えたものを引きつぐ"""
        ends = find_tape(frame)
        if ends is None:
            print("テープが見つかりません。扉を閉めて、手を外に出してから、もう一度")
            return False
        old_turn = self.full_turn if self.has_open else None
        if self.reference_points is not None:
            # 前の蝶番に近いほうのはしを、蝶番とする（カメラが動いても、根もとは根もとのがわにある）
            old_hinge = np.array(self.points[0])
            ends.sort(key=lambda end: np.linalg.norm(np.array(end) - old_hinge))
        else:
            ends.sort(key=lambda end: -end[1])  # はじめてなら、下のはしを蝶番とする
        hinge, tip = np.array(ends[0]), np.array(ends[1])
        open_tip = tip if old_turn is None else hinge + rotate((tip - hinge) / np.linalg.norm(tip - hinge), old_turn) * np.linalg.norm(tip - hinge)
        self.reference_frame = frame.copy()
        self.transform = np.eye(3)
        self.reference_points = [hinge.tolist(), tip.tolist(), open_tip.tolist()]
        self._refresh_reference()
        self._warp_reference(frame.shape)
        cv2.imwrite(str(self.image_path), frame)
        self.save()
        print(f"テープから合わせ直した：蝶番 {np.round(hinge)}、扉の先 {np.round(tip)}")
        return True

    def set_points(self, hinge, closed_tip):
        """今の映像の上でクリックした 2 点（蝶番・閉めた扉の先）を覚える。開けた扉の先は、まだ仮（o で決める）"""
        points = [hinge, closed_tip, closed_tip]
        self.reference_points = transform_points(points, np.linalg.inv(self.transform))
        self._refresh_reference()
        self.save()

    def set_open_points(self, hinge_end, open_tip):
        """扉をいっぱいに開けた映像の上でクリックした 2 点（蝶番の側のはし・扉の先）から、開けた扉の向きを決める（j キー。2026-12-15）。
        o の自動では、扉が後ろの黒い物と重なると見つからなかったので、自分でクリックして決められるようにした"""
        if self.reference_points is None:
            print("先に h で、蝶番と閉めた扉の先を決めてください")
            return False
        direction = np.array(open_tip, float) - np.array(hinge_end, float)
        if np.linalg.norm(direction) < 10:
            print("2 点が近すぎます。開けた扉の両はしをクリックしてください")
            return False
        hinge = np.array(self.points[0])
        tip = hinge + direction / np.linalg.norm(direction) * self.length / SCALE
        points = [self.points[0], self.points[1], tip.tolist()]
        self.reference_points = transform_points(points, np.linalg.inv(self.transform))
        self._refresh_reference()
        print(f"開けた扉をクリックで決めた：いっぱいに開けると画像の上で {self.full_turn:.0f} 度")
        self.save()
        return True

    def remember_open(self, frame):
        """扉をいっぱいに開けた映像から、開けた扉の向きを決める（蝶番から、どちら回りにも探す）"""
        if self.reference_frame is None or self.reference_points is None:
            return False
        mask, _ = self.door_mask(frame)
        turns = np.concatenate([np.arange(-150, -MIN_TURN + 1, 1.0), np.arange(MIN_TURN, 151, 1.0)])
        turn, score = self.door_direction(mask, turns)
        if turn is None or score < FOUND_SCORE:
            print("開けた扉が見つかりません。扉をいっぱいに開けて、手を外に出してから o をやり直してください")
            return False
        hinge = np.array(self.points[0])
        tip = hinge + rotate(self.closed_dir, turn) * self.length / SCALE
        points = [self.points[0], self.points[1], tip.tolist()]
        self.reference_points = transform_points(points, np.linalg.inv(self.transform))
        self._refresh_reference()
        print(f"蝶番 {np.round(hinge)}、いっぱいに開けると画像の上で {self.full_turn:.0f} 度、扉の長さ {self.length / SCALE:.0f} 画素")
        self.save()
        return True

    # ---- 測る ----
    def measure(self, frame):
        """今の扉の開き具合（fraction）を測る。わかったら True を返す"""
        if not self.ready:
            return False
        if self.tape:
            return self.measure_tape(frame)
        mask, left = self.door_mask(frame)
        sign = 1 if self.full_turn >= 0 else -1
        turns = np.arange(MIN_TURN, abs(self.full_turn) * MAX_FRACTION + 1, 1.0) * sign
        best_turn, best_score = self.door_direction(mask, turns)
        self.score = best_score

        if best_turn is not None and best_score >= FOUND_SCORE and left >= LEFT_SCORE:
            self.fraction = min(MAX_FRACTION, abs(best_turn) / abs(self.full_turn))
            return True
        if left < LEFT_SCORE and best_score < FOUND_SCORE:
            self.fraction = 0.0  # 閉めた所に扉があって、ほかの所も変わっていない → 閉まっている
            return True
        return False  # はっきりしない（手でかくれている など）。前の値のままにする

    def measure_tape(self, frame):
        """
        テープの印のとき：扉の上の黒いテープ（細長い黒い帯）を毎回さがし、その向きから角度を測る。
        「閉めたときから新しく黒くなった所」で探すと、床・黒い金具・影の明るさが少し変わっただけで扉とまちがえた（12-01）。
        テープは細長いので、太い黒い所（床・金具）とは形で見分けられる。扉が回る扇の中だけを見て、
        根もとが蝶番の近くにある物だけをテープとする。見つからないとき（手でかくれた など）は、前の値のまま
        """
        turn = self.tape_turn(frame)
        if turn is None:
            self.score = 0.0
            if self.lost_while_wide_open(frame):
                # 大きく開いていく途中で見失った → いっぱいに開いたとみなす（2026-12-15。ユーザーの了解あり）。
                # いっぱいに開けると、テープがうしろの黒い台と重なり、光の反射もあって、短いかけらしか見えないため。
                # 手でテープをかくしても、いっぱいに開いたと出る（弱いところ）
                self.fraction = 1.0
                self.recent_turns = []
                return True
            return False
        self.recent_turns = (self.recent_turns + [turn])[-TAPE_HISTORY:]
        turn = float(np.median(self.recent_turns))
        self.score = 1.0
        fraction = turn / self.full_turn
        self.fraction = float(min(MAX_FRACTION, max(0.0, fraction)))
        if abs(turn) < MIN_TURN / 2:
            self.fraction = 0.0  # ほんの少しの向きのちがいは、閉まっている
        return True

    def lost_while_wide_open(self, frame):
        """テープを見失ったとき：その前に半分より大きく開いていて（WIDE_OPEN_FRACTION）、
        閉めた扉のテープの所にもテープがない（＝閉まっていない）なら True"""
        if self.fraction is None or self.fraction < WIDE_OPEN_FRACTION:
            return False
        black = dark_mask(frame)
        band = np.zeros(black.shape, np.uint8)
        tip = self.hinge + self.closed_dir * self.length
        cv2.line(band, tuple(int(v) for v in self.hinge), tuple(int(v) for v in tip), 1, 7)
        on_band = band > 0
        return float(black[on_band].mean()) < CLOSED_TAPE_COVER if on_band.any() else False

    def tape_turn(self, frame):
        """扉のテープを見つけて、閉めた向きから何度回っているか（画像の上で、向きつき）を返す。見つからなければ None"""
        black = dark_mask(frame)
        hinge, length = self.hinge, self.length
        was_black = getattr(self, "was_black", None)
        if was_black is not None and was_black.shape == black.shape:
            # 閉めたときにもう黒かった所（後ろの黒い機械・暗い床など）は、テープ探しに使わない（2026-12-15）。
            # 大きく開けると、テープがそれとくっついて 1 つの太い黒いかたまりになり、「太すぎる」で見失っていた。
            # ただし、閉めた扉のテープの所は残す（閉めたとき・少しだけ開けたときに、テープが見つかるように）
            closed_band = np.zeros(black.shape, np.uint8)
            tip = hinge + self.closed_dir * length
            cv2.line(closed_band, tuple(int(v) for v in hinge), tuple(int(v) for v in tip), 1, CLOSED_BAND_WIDTH)
            black = black & ~(was_black & (closed_band == 0))
        fan = self.fan_mask(black.shape)
        mask = (black & fan).astype(np.uint8)
        count, labels, stats, _ = cv2.connectedComponentsWithStats(mask)
        sign = 1 if self.full_turn >= 0 else -1
        low, high = -15.0, abs(self.full_turn) * MAX_FRACTION + 10
        best = None
        for i in range(1, count):
            if stats[i][4] < 80:
                continue
            ys, xs = np.nonzero(labels == i)
            points = np.stack([xs, ys], axis=1).astype(np.float32)
            center = points.mean(axis=0)
            eigenvalues, eigenvectors = np.linalg.eigh(np.cov((points - center).T))
            long_side = 4 * math.sqrt(max(eigenvalues[1], 1e-6))
            width = 4 * math.sqrt(max(eigenvalues[0], 1e-6))
            if width > TAPE_MAX_WIDTH or long_side < TAPE_MIN_LENGTH * length or long_side / max(width, 1.0) < TAPE_MIN_RATIO:
                continue  # 太い（床・金具・影）か、短い（ごみ）
            axis = eigenvectors[:, 1]
            along = (points - center) @ axis
            ends = [center + axis * along.min(), center + axis * along.max()]
            ends.sort(key=lambda end: np.linalg.norm(end - hinge))
            if np.linalg.norm(ends[0] - hinge) > TAPE_HINGE_DISTANCE * length:
                continue  # 根もとが蝶番から遠い（扉のテープではない線）
            direction = (ends[1] - ends[0]) / max(np.linalg.norm(ends[1] - ends[0]), 1e-6)
            turn = signed_angle(self.closed_dir, direction) * sign  # 開く向きを + にそろえる
            if not (low <= turn <= high):
                continue
            if best is None or long_side > best[0]:
                best = (long_side, turn * sign)
        return None if best is None else best[1]

    def fan_mask(self, shape):
        """扉が回る扇の形（閉めた向きの少し手前から、いっぱいに開けた向きの少し先まで。半径は扉の長さの 1.25 倍）"""
        height, width = shape
        hinge, length = self.hinge, self.length
        start, stop = -15.0, abs(self.full_turn) * MAX_FRACTION + 10
        sign = 1 if self.full_turn >= 0 else -1
        polygon = [hinge]
        for turn in np.linspace(start, stop, 40):
            polygon.append(hinge + rotate(self.closed_dir, turn * sign) * length * 1.25)
        fan = np.zeros((height, width), np.uint8)
        cv2.fillPoly(fan, [np.int32(polygon)], 1)
        return fan > 0

    def door_mask(self, frame):
        """扉を探すための画像（扉がありそうな所が True）と、「扉が閉めた所からどいたか」の割合（0〜1）を返す。
        テープの印のとき：新しく黒くなった所（閉めたときは黒くなかった所）を探す。閉めた所にテープが見えていれば、どいていない
        印がないとき：閉めたときから変わった所を探す"""
        if self.tape:
            black = dark_mask(frame)
            return black & ~self.was_black, 1.0 - self.changed_along(black, 0)
        mask = self.changed(frame)
        return mask, self.changed_along(mask, 0)

    def changed(self, frame):
        """閉めたときから変わった所。ずらした「閉めた」がはみ出した所は、今の映像で埋める（変わっていないことにする）"""
        closed = np.where(self.aligned_valid[..., None], prepare(self.aligned_closed), prepare(frame))
        return changed_mask(frame, closed)

    def door_direction(self, mask, turns):
        """角度の候補 turns（度）の中で、扉のある向きを探す。(向き, 点数) を返す。
        斜めから見ると扉は太い帯に見え、いくつもの向きが同じくらい高い点数になるので、
        いちばん高い点数のまわりで、高い点数が続いている範囲の「真ん中」を扉の向きにする"""
        scores = self.changed_along_many(mask, turns)
        if len(scores) == 0 or scores.max() <= 0:
            return None, 0.0
        best = int(scores.argmax())
        high = scores >= scores[best] * 0.85
        start = best
        while start > 0 and high[start - 1]:
            start -= 1
        end = best
        while end < len(scores) - 1 and high[end + 1]:
            end += 1
        return float((turns[start] + turns[end]) / 2), float(scores[best])

    def changed_along(self, mask, turn_degrees):
        """閉めた向きから turn_degrees 回した向きに、蝶番から帯を引き、その上の「変わった」の割合を返す"""
        return float(self.changed_along_many(mask, [turn_degrees])[0])

    def changed_along_many(self, mask, turns):
        """changed_along を、たくさんの向き（turns、度）でまとめて計算する（1 つずつ計算すると遅いため）"""
        height, width = mask.shape
        hinge, closed_dir, length = self.hinge, self.closed_dir, self.length
        angles = np.radians(np.asarray(turns, float))
        cos, sin = np.cos(angles), np.sin(angles)
        directions = np.stack([closed_dir[0] * cos - closed_dir[1] * sin, closed_dir[0] * sin + closed_dir[1] * cos], axis=1)  # (向き, 2)
        sides = np.stack([-directions[:, 1], directions[:, 0]], axis=1)  # 帯の横の向き
        distances = np.linspace(0.25, 0.9, 25) * length  # 蝶番の近くは、ほかの物とまざりやすいので使わない
        offsets = np.array(BAND_OFFSETS, float)
        # 点の位置：(向き, 帯の 3 本, 距離, xy)
        points = (hinge[None, None, None, :]
                  + sides[:, None, None, :] * offsets[None, :, None, None]
                  + directions[:, None, None, :] * distances[None, None, :, None]).astype(int)
        x, y = points[..., 0], points[..., 1]
        inside = (x >= 0) & (x < width) & (y >= 0) & (y < height)
        x, y = np.clip(x, 0, width - 1), np.clip(y, 0, height - 1)
        inside &= self.aligned_valid[y, x]  # 閉めたときの映像が届いていない所（はみ出した所）は数えない
        hits = (mask[y, x] & inside).any(axis=1)  # 3 本のどれかが当たれば、その距離は当たったとみなす
        seen = inside.any(axis=1)
        counts = seen.sum(axis=1)
        scores = np.where(counts >= 5, hits.sum(axis=1) / np.maximum(counts, 1), 0.0)  # ほとんど映像の外なら 0
        return scores

    def in_door_area(self, point):
        """点（元の大きさの画像の画素）が、扉の入り口のあたり（扉が回る扇の形の中）にあるか"""
        if self.points is None:
            return False
        offset = np.array(point) * SCALE - self.hinge
        distance = np.linalg.norm(offset)
        if distance < 1 or distance > self.length * 1.15:
            return False
        turn = signed_angle(self.closed_dir, offset / distance)
        low, high = sorted((-10.0 * np.sign(self.full_turn), self.full_turn * MAX_FRACTION))
        return low <= turn <= high

    def draw(self, view):
        """蝶番と、今の扉の向きを映像に重ねる"""
        if self.points is None:
            return
        hinge = tuple(int(v) for v in self.points[0])
        cv2.circle(view, hinge, 10, (0, 0, 255), 3)
        for tip in self.points[1:]:
            cv2.line(view, hinge, tuple(int(v) for v in tip), (160, 160, 160), 1)  # 閉めた・開けたの向き（細い灰色）
        if self.fraction is not None:
            direction = rotate(self.closed_dir, self.fraction * self.full_turn)
            tip = self.hinge / SCALE + direction * self.length / SCALE
            cv2.line(view, hinge, (int(tip[0]), int(tip[1])), (60, 200, 255), 4)

    # ---- 保存・読み込み ----
    def save(self):
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        self.path.write_text(json.dumps({"points": self.reference_points}, indent=2), encoding="utf-8")

    def load(self):
        if self.image_path.exists():
            self.reference_frame = cv2.imread(str(self.image_path))
            self._warp_reference(self.reference_frame.shape)
        if self.path.exists():
            self.reference_points = json.loads(self.path.read_text(encoding="utf-8")).get("points")
        self._refresh_reference()


# ======================== 電子レンジの前の空いている所（12-15） ========================
class FrontArea:
    """電子レンジの前の空いている所。センターのカメラに写らないので、電子レンジのカメラで見て、
    そこにある野菜を items（zone: microwave_front）で送る。4 すみは f キーでクリックして決める（料理する人から見た 左手前・右手前・右奥・左奥）。
    点は「覚えた映像（閉めた扉）」の上で保存し、カメラが動いたら扉と同じずれ（door.transform）で動かす"""

    def __init__(self, camera_number, center_calib=None):
        self.path = CONFIG_DIR / f"door_cam{camera_number}_front.json"
        self.reference_points = None
        if self.path.exists():
            self.reference_points = json.loads(self.path.read_text(encoding="utf-8")).get("points")
        self.items = []  # 今見えている物 [(名前, x, y, 枠)]
        self.rots = []  # items と同じ順の向き（度。わからなければ None。12-15）
        self.center_items = 0  # センターのカメラに写る所にあったので送らなかった数（画面に出す）
        self.last_sent = 0.0
        self.sent_empty = True
        # センターのカメラに写る所（台の上の mm の形のリスト）。センターの位置合わせが変わったら読み直す
        self.center_calib = Path(center_calib) if center_calib else None
        self.center_mtime = None
        self.center_shapes = []
        self.front_rect = None  # 電子レンジの前の所 [x, y, 横, 奥行き]（mm。table_layout.json）

    def _load_center(self):
        """センターのカメラが受け持つ所（空いている所・まな板）を、台の上の mm の形にして持っておく"""
        if self.center_calib is None or not self.center_calib.exists():
            self.center_shapes = []
            return
        mtime = self.center_calib.stat().st_mtime
        if mtime == self.center_mtime:
            return
        self.center_mtime = mtime
        try:
            from calibration import Calibration, is_counter

            calib = Calibration(self.center_calib, (640, 360))
            mx, my, mw, _ = calib.place("電子レンジ")
            self.front_rect = (mx, 0.0, mw, my)  # 電子レンジの手前の面から、台のいちばん手前まで
            if not calib.has_table:
                self.center_shapes = []
                return
            self.center_shapes = [np.float32([calib.to_table(p) for p in pts])
                                  for zid, pts in calib.corners.items() if is_counter(zid) or (zid == "board" and zid in calib.clicked)]
            print(f"センターのカメラが受け持つ所を読んだ（{len(self.center_shapes)} か所）。そこにある物は送らない")
        except Exception as error:  # noqa: BLE001  センターの設定が読めなくても、扉は動かす
            print("センターのカメラの位置合わせが読めない：", error)
            self.center_shapes = []

    def seen_by_center(self, u, v):
        """この所の中の (u, v) が、センターのカメラに写る所か"""
        if not self.center_shapes or self.front_rect is None:
            return False
        x0, y0, w, d = self.front_rect
        point = (float(x0 + u * w), float(y0 + v * d))
        return any(cv2.pointPolygonTest(shape.reshape(-1, 1, 2), point, False) >= 0 for shape in self.center_shapes)

    @property
    def ready(self):
        return self.reference_points is not None and len(self.reference_points) == 4

    def points(self, door):
        """今の映像の上の 4 すみ"""
        return np.float32(transform_points(self.reference_points, door.transform))

    def set_points(self, points, door):
        self.reference_points = transform_points(points, np.linalg.inv(door.transform))
        CONFIG_DIR.mkdir(parents=True, exist_ok=True)
        self.path.write_text(json.dumps({"points": self.reference_points}, indent=2), encoding="utf-8")
        print("電子レンジの前の所を決めた：", [[round(v) for v in p] for p in points])

    def update(self, detections, door, frame=None):
        """学習モデルの結果から、この所の中にある野菜を集める（センターのカメラに写る所の物はのぞく）。
        frame があれば、にんじんの向き（葉っぱが見えるとき）も測る（12-15）"""
        self.items = []
        self.rots = []  # items と同じ順の向き（度。わからなければ None）
        self.center_items = 0
        if not self.ready:
            return
        self._load_center()
        corners = self.points(door)
        to_unit = cv2.getPerspectiveTransform(corners, np.float32([[0, 0], [1, 0], [1, 1], [0, 1]]))
        for d in detections:
            if d.cls not in FRONT_ITEMS or d.conf < FRONT_MIN_CONF:
                continue
            center = ((d.x1 + d.x2) / 2, (d.y1 + d.y2) / 2)
            if cv2.pointPolygonTest(corners.reshape(-1, 1, 2), center, False) < 0:
                continue
            u, v = cv2.perspectiveTransform(np.float32([[center]]), to_unit)[0][0]
            if self.seen_by_center(u, v):
                self.center_items += 1  # センターが送る（同じ物が Unity に 2 つ出ないように）
                continue
            self.items.append((d.cls, float(u), float(v), (d.x1, d.y1, d.x2, d.y2)))
            rot = None
            if frame is not None and d.cls == "carrot":
                # この所の 0〜1 を mm にして角度を出す（横＝電子レンジの横幅、奥行き＝台の手前から電子レンジの手前の面まで）
                def to_mm(p, to_unit=to_unit):
                    a, b = cv2.perspectiveTransform(np.float32([[p]]), to_unit)[0][0]
                    return float(a) * FRONT_SIZE_MM[0], float(b) * FRONT_SIZE_MM[1]
                rot = carrot_angle(frame, (d.x1, d.y1, d.x2, d.y2), to_mm)
            self.rots.append(rot)

    def send(self, server, now):
        """見えている物の一覧を送る（物があるあいだは 0.1 秒おき。なくなったら、空の一覧を 1 回）"""
        if not self.ready or not hasattr(server, "send_event"):
            return
        if not self.items:
            if not self.sent_empty:
                server.send_event({"event": "items", "zone": FRONT_ZONE, "items": []})
                self.sent_empty = True
            return
        if now - self.last_sent < FRONT_SEND_SECONDS:
            return
        items = []
        for i, (name, u, v, _) in enumerate(self.items):
            item = {"item": name, "x": round(u, 3), "y": round(v, 3)}
            rot = self.rots[i] if i < len(self.rots) else None
            if rot is not None:
                item["rot"] = round(rot, 1)  # 向き（にんじんで葉っぱが見えるとき。12-15）
            items.append(item)
        server.send_event({"event": "items", "zone": FRONT_ZONE, "items": items})
        self.last_sent = now
        self.sent_empty = False

    def draw(self, view, door):
        if not self.ready:
            return
        cv2.polylines(view, [np.int32(self.points(door))], True, FRONT_COLOR, 2)
        for name, u, v, (x1, y1, x2, y2) in self.items:
            cv2.rectangle(view, (int(x1), int(y1)), (int(x2), int(y2)), FRONT_COLOR, 2)
            cv2.putText(view, f"{name} {u:.2f},{v:.2f}", (int(x1), int(y1) - 6), cv2.FONT_HERSHEY_SIMPLEX, 0.7, FRONT_COLOR, 2)


# ======================== にんじんを電子レンジに入れたか ========================
class MicrowaveLoading:
    """にんじんが電子レンジに入ったか・出てきたかを決める。

    入れた：扉が開いている間に、にんじんが扉の入り口のあたりで見えなくなり、そのまま扉が閉まった
    出した：中に入っているときに、にんじんがまた見えた
    """

    HIDDEN_SECONDS = 0.4  # これだけ見えなかったら「見えなくなった」とする（1 枚だけ見落としても気にしない）
    OPEN_DEGREES = 20  # これより開いていたら「開いている」
    CLOSED_DEGREES = 8  # これより閉まっていたら「閉まった」

    def __init__(self):
        self.inside = False  # にんじんが電子レンジの中にあるか
        self.maybe_in = False  # 扉の入り口で見えなくなった（扉が閉まったら「入れた」になる）
        self.last_seen = 0.0
        self.last_center = None
        self.message = ""
        self.message_time = 0.0

    def update(self, carrot, door, now):
        """1 枚ごとに呼ぶ。carrot は見つけたにんじん（なければ None）。起きたこと（"入れた" / "出した" / None）を返す"""
        degrees = door.degrees or 0.0
        if carrot is not None:
            self.last_seen = now
            self.last_center = carrot.center
            self.maybe_in = False
            if self.inside:
                self.inside = False
                return self._say("出した")
            return None

        hidden = now - self.last_seen > self.HIDDEN_SECONDS
        if hidden and not self.inside and degrees > self.OPEN_DEGREES and self.last_center and door.in_door_area(self.last_center):
            self.maybe_in = True
        if self.maybe_in and degrees < self.CLOSED_DEGREES:
            self.maybe_in = False
            self.inside = True
            return self._say("入れた")
        return None

    def _say(self, what):
        self.message, self.message_time = what, time.time()
        print("にんじんを電子レンジに", what)
        return what

    def status(self):
        if time.time() - self.message_time < 2:
            return f"★ にんじんを電子レンジに{self.message}！"
        if self.inside:
            return "にんじん：電子レンジの中"
        if self.maybe_in:
            return "にんじん：入れたかも（扉を閉めたら「入れた」）"
        return "にんじん：外"


def find_carrot(detector, frame, min_conf=0.4, detections=None):
    """学習モデルで「野菜」を探し、いちばん確かなものを返す（なければ None）。detections があれば、それを使う（もう一度調べない）"""
    if detector is None:
        return None
    if detections is None:
        detections = detector(frame)
    vegetables = [d for d in detections if d.cls in ("野菜", "carrot") and d.conf >= min_conf]
    return max(vegetables, key=lambda d: d.conf, default=None)


class CarrotWorker:
    """学習モデルでにんじんを探すのを、別の作業（スレッド）でする。
    学習モデルは重いので、扉の判定と同じ流れでやると、扉の動きが遅れる。こうすると扉の判定は止まらない。
    submit() で新しい映像を渡し、result() でいちばん新しい結果をもらう（古い映像は飛ばす）"""

    def __init__(self, detector):
        self.detector = detector
        self.frame = None
        self.latest = (None, 0.0, 0)  # (にんじん, 調べた映像の時刻, 何回目の結果か)
        self.detections = []  # 見つけた物 全部（電子レンジの前の所で使う。12-15）
        # フライパン（黒くて丸い物。学習モデルにはない）も、ここで探す（扉の判定を遅くしないように。12-15）。
        # 探すのは pan_region（電子レンジの前の所の 4 すみ）の中だけ。うしろの黒い台などをまちがえないように
        self.pan_finder = PanFinder()
        self.pan_region = None
        self.pan = None
        self.lock = threading.Lock()
        self.ready = threading.Event()
        threading.Thread(target=self._run, daemon=True).start()

    def submit(self, frame):
        with self.lock:
            self.frame = (frame, time.time())
        self.ready.set()

    def result(self):
        with self.lock:
            return self.latest

    def _run(self):
        count = 0
        while True:
            self.ready.wait()
            with self.lock:
                frame, taken = self.frame
                self.ready.clear()
            detections = self.detector(frame)
            carrot = find_carrot(self.detector, frame, detections=detections)
            region = self.pan_region
            pan = None if region is None else self.pan_finder(
                frame, region=region, exclude=[(d.x1, d.y1, d.x2, d.y2) for d in detections])
            count += 1
            with self.lock:
                self.latest = (carrot, taken, count)
                self.detections = detections
                self.pan = pan

    def all_detections(self):
        with self.lock:
            return list(self.detections)

    def latest_pan(self):
        with self.lock:
            return self.pan


# ======================== Unity へ送る（サーバーの代わり） ========================
class ScreenServer:
    """ws://<この PC>:<port>/screen を開いて、つないできた画面（Unity）にイベントを配る。
    別のスレッドで動く。send_door() はどのスレッドから呼んでもよい"""

    def __init__(self, port):
        self.port = port
        self.screens = set()
        self.seq = 0
        self.door_angle = 0.0
        self.loop = asyncio.new_event_loop()
        threading.Thread(target=self._run, daemon=True).start()

    def _run(self):
        asyncio.set_event_loop(self.loop)
        self.loop.run_until_complete(self._serve())

    async def _serve(self):
        from websockets.asyncio.server import serve

        async with serve(self._handle, "0.0.0.0", self.port):
            print(f"Unity を待っています: ws://localhost:{self.port}/screen（ほかのカメラの道具は /camera）")
            await asyncio.Future()  # ずっと動かす

    async def _handle(self, connection):
        if connection.request.path.startswith("/camera"):
            await self._relay_camera(connection)
            return
        self.screens.add(connection)
        print("画面がつながりました", connection.remote_address)
        await connection.send(self._message(self._door_body(self.door_angle)))  # 今の状態を伝える
        from websockets.exceptions import ConnectionClosed

        try:
            async for text in connection:
                await self._on_message(text)
        except ConnectionClosed:
            pass  # Unity の再生を止めると、あいさつなしで切れる。よくあることなので、エラーにしない
        finally:
            self.screens.discard(connection)
            print("画面が切れました")

    async def _relay_camera(self, connection):
        """ほかのカメラの道具（veg_watch.py など）から届いたイベントを、そのまま全部の画面に配る（本物のサーバーと同じ形）"""
        from websockets.exceptions import ConnectionClosed

        print("カメラの道具がつながりました", connection.remote_address)
        try:
            async for text in connection:
                try:
                    message = json.loads(text)
                except json.JSONDecodeError:
                    continue
                body = {k: v for k, v in message.items() if k not in ("device", "ts", "seq", "cam")}  # 番号などは付け直す
                await self._broadcast(body)
        except ConnectionClosed:
            pass
        print("カメラの道具が切れました")

    async def _on_message(self, text):
        """画面から届いたもの。reset を頼まれたら、本物のサーバーと同じく全部の画面に reset を配る"""
        try:
            message = json.loads(text)
        except json.JSONDecodeError:
            return
        if message.get("event") == "reset":
            self.door_angle = 0.0
            await self._broadcast({"event": "reset"})

    @staticmethod
    def _door_body(degrees):
        degrees = float(degrees)  # numpy の数のままだと JSON にできない
        return {"event": "door", "open": degrees > 5, "angle": round(degrees, 1)}

    def _message(self, body):
        self.seq += 1
        return json.dumps({"device": "door-test", "ts": int(time.time() * 1000), "seq": self.seq, **body})

    async def _broadcast(self, body):
        text = self._message(body)
        for screen in list(self.screens):
            try:
                await screen.send(text)
            except Exception:  # noqa: BLE001  切れた画面は、次の受け取りで消える
                pass

    def send_door(self, degrees):
        self.door_angle = degrees
        asyncio.run_coroutine_threadsafe(self._broadcast(self._door_body(degrees)), self.loop)

    def send_event(self, body):
        """ほかのイベント（電子レンジの前の所の items など）を、全部の画面に配る"""
        asyncio.run_coroutine_threadsafe(self._broadcast(body), self.loop)

    def status(self):
        return f"Unity: {len(self.screens)} 台つながっている"


class CameraServerSender:
    """本物のサーバー（server/）へ、カメラとして扉の開き具合を送る（--server。2026-12-15）。
    サーバーが Unity へそのまま流す。ScreenServer と同じ使い方（send_door・status）"""

    def __init__(self, url):
        self.sender = Sender(url, device="door-cam")
        self.door_angle = 0.0

    def send_door(self, degrees):
        self.door_angle = degrees
        self.sender.send(ScreenServer._door_body(degrees))

    def send_event(self, body):
        self.sender.send(body)

    def status(self):
        return "サーバー: つながっている" if self.sender.connected else "サーバー: つながっていない"


# ======================== 画面 ========================
def open_camera(source, width, height):
    """カメラ（番号）・URL を開く（Windows・Mac のどちらでも。camera_source.py。2026-12-01）"""
    return open_or_exit(source, width, height)


def draw(frame, door, server, carrot, loading, clicks, clicking, front=None, seen=(), pan=None):
    """カメラの映像に、蝶番・扉の向き・今の角度・にんじんを重ねる。
    seen：学習モデルが見つけた物 全部（野菜・包丁）、pan：フライパン。名前つきの細い枠で出すだけ（12-15）"""
    view = frame.copy()
    door.draw(view)
    for d in seen:
        color = SEEN_COLORS.get(d.cls, (255, 255, 255))
        cv2.rectangle(view, (int(d.x1), int(d.y1)), (int(d.x2), int(d.y2)), color, 2)
        cv2.putText(view, f"{d.cls} {d.conf:.2f}", (int(d.x1), max(20, int(d.y2) + 24)),
                    cv2.FONT_HERSHEY_SIMPLEX, 0.8, color, 2)
    PanFinder.draw(view, pan)
    if carrot is not None:
        cv2.rectangle(view, (int(carrot.x1), int(carrot.y1)), (int(carrot.x2), int(carrot.y2)), (0, 140, 255), 3)
    if front is not None:
        front.draw(view, door)
    for i, point in enumerate(clicks):
        cv2.circle(view, tuple(point), 8, (255, 0, 255), -1)
        if i and clicking is FRONT_CLICK_NAMES:
            cv2.line(view, tuple(clicks[i - 1]), tuple(point), FRONT_COLOR, 2)
    # 日本語の文字は、縮めた画面に描く（大きい画面に描くと遅く、扉の動きが Unity でカクカクする）
    view = cv2.resize(view, None, fx=DISPLAY_SCALE, fy=DISPLAY_SCALE, interpolation=cv2.INTER_AREA)
    angle = "わからない" if door.degrees is None else f"{door.degrees:.0f} 度"
    follow = f"カメラのずれ：合わせた（目印 {door.alignment.matches} 点）" if door.aligned_ok else \
        f"カメラのずれ：合わせられない（目印 {door.alignment.matches} 点。前のずれのまま）"
    lines = [
        f"扉の角度: {angle}（見つかり具合 {door.score:.0%}）",
        loading.status(),
        follow,
        server.status(),
        front_status(front),
        next_step(door, clicks, clicking),
        "c: 閉めたを覚える  h: 蝶番と扉の先をクリック  j: 開けた扉の両はしをクリック  o: 開けたを自動で  "
        "f: 電子レンジの前の所  t: 送る確認  q: 終わる",
    ]
    return draw_text_lines(view, lines, size=16, gap=4)


def draw_text_lines(img, lines, size, gap, x=10, y=8):
    """複数行の日本語を、画像の変換 1 回でまとめて描く（1 行ずつ描くと、そのたびに画像を変換して遅い）"""
    if util._FONT is None:
        return draw_lines(img, lines, size=size, gap=gap)
    pil = Image.fromarray(cv2.cvtColor(img, cv2.COLOR_BGR2RGB))
    canvas = ImageDraw.Draw(pil)
    font = util._FONT.font_variant(size=size)
    for i, line in enumerate(lines):
        position = (x, y + i * (size + gap))
        canvas.text((position[0] + 1, position[1] + 1), line, font=font, fill=(0, 0, 0))
        canvas.text(position, line, font=font, fill=(255, 255, 255))
    return cv2.cvtColor(np.array(pil), cv2.COLOR_RGB2BGR)


def front_status(front):
    if front is None or not front.ready:
        return "電子レンジの前の所：まだ（f で 4 すみをクリック）"
    names = "、".join(name for name, *_ in front.items) or "なし"
    center = f"（センターに写る所に {front.center_items} 個。そちらが送る）" if front.center_items else ""
    return f"電子レンジの前の所：{names}{center}"


def next_step(door, clicks, clicking):
    """次にやることを 1 行で出す。clicking は、クリック中なら名前のリスト（CLICK_NAMES・OPEN_CLICK_NAMES）"""
    if clicking:
        return f"→ クリック：{clicking[len(clicks)]}"
    if door.reference_frame is None:
        return "→ 扉を閉めて、手を外に出して c"
    if door.reference_points is None:
        return "→ h を押して、蝶番 → 閉めた扉の先 をクリック"
    if not door.has_open:
        return "→ 扉をいっぱいに開けて j（両はしをクリック）か、手を外に出して o（自動）"
    if door.tape:
        return "準備できた（赤い丸 = 蝶番、黄色の線 = 扉）。カメラを動かしたら、扉を閉めて c"
    return "準備できた：扉を開け閉めしてみて（赤い丸 = 蝶番、黄色の線 = 扉）"


class MissRecorder:
    """扉がはっきりしなかったときの映像を、数枚だけ保存する（あとで原因を調べるため）"""

    def __init__(self):
        self.saved = 0
        self.last_time = 0.0

    def record(self, frame, door):
        now = time.time()
        if self.saved >= MAX_MISS_IMAGES or now - self.last_time < 0.5:
            return
        MISS_DIR.mkdir(parents=True, exist_ok=True)
        view = frame.copy()
        door.draw(view)
        name = f"{time.strftime('%H%M%S')}_{self.saved}_score{door.score:.2f}.jpg"
        cv2.imwrite(str(MISS_DIR / name), view)
        self.saved += 1
        self.last_time = now


class SendLimiter:
    """角度が少し変わっただけで何度も送らないようにする（1.5 度以上変わったら送る。1 秒に 20 回まで）"""

    def __init__(self):
        self.last_degrees = None
        self.last_time = 0.0

    def should_send(self, degrees):
        now = time.time()
        changed = self.last_degrees is None or abs(degrees - self.last_degrees) >= 1.5
        if changed and now - self.last_time >= 0.05:
            self.last_degrees, self.last_time = degrees, now
            return True
        return False


# ======================== 本体 ========================
def main():
    global DARK_VALUE  # --dark で変える
    ap = argparse.ArgumentParser(description="電子レンジの扉の角度をカメラで見て、Unity に送る（試し用）")
    ap.add_argument("--camera", default="2", help="カメラの番号か、映像の URL")
    ap.add_argument("--port", type=int, default=9000)
    ap.add_argument("--server", default=None, help="本物のサーバーへ送る（ws://localhost:9000/camera）。付けると 9000 番を開かない")
    ap.add_argument("--width", type=int, default=1280)
    ap.add_argument("--height", type=int, default=720)
    ap.add_argument("--open-degrees", type=float, default=90, help="いっぱいに開けたときの、本物の扉の角度（度）")
    ap.add_argument("--model", default=str(ROOT / "models" / "best.onnx"), help="にんじん（野菜）を見つける学習モデル")
    ap.add_argument("--no-carrot", action="store_true", help="にんじんを見ない（扉だけ）")
    ap.add_argument("--center-calib", default=str(CENTER_CALIB),
                    help="センターのカメラの位置合わせ。そこに写る所の物は、電子レンジの前の所でも送らない（センターが送る）")
    ap.add_argument("--tape", action="store_true", help="扉の上に黒いテープの印がある（黒い所で扉を探す。手や人の動きにまどわされにくい）")
    ap.add_argument("--dark", type=int, default=DARK_VALUE,
                    help=f"テープの印：これより暗い所を「黒」とする（0〜255。既定 {DARK_VALUE}）。"
                         "テープが光を反射して灰色に写り、c で「テープが見つかりません」と出るときは上げる（2026-12-15 は 110）")
    args = ap.parse_args()
    # Unity を見ているあいだ Windows が省エネで遅くしないように（センターが 1 秒に 7 回まで落ちた。12-15）
    from win_fast import keep_fast
    keep_fast()
    util.no_power_throttling()  # 窓が前に出ていなくても、おそくしない
    DARK_VALUE = args.dark

    cap = open_camera(args.camera, args.width, args.height)
    door = DoorAngle(source_name(args.camera), args.open_degrees, tape=args.tape)
    server = CameraServerSender(args.server) if args.server else ScreenServer(args.port)
    limiter = SendLimiter()
    misses = MissRecorder()
    loading = MicrowaveLoading()
    detector = None
    if not args.no_carrot:
        from onnx_detect import OnnxDetector

        detector = OnnxDetector(args.model, conf=0.4)  # GPU（DirectML）があれば GPU で動く
        print("学習モデル:", detector.device)
        carrots = CarrotWorker(detector)

    front = FrontArea(source_name(args.camera), args.center_calib)
    window = f"door camera {args.camera}"
    cv2.namedWindow(window)
    clicks = []  # h・j を押したあとにクリックした点
    clicking = {"on": None}  # クリック中なら、名前のリスト（CLICK_NAMES：h、OPEN_CLICK_NAMES：j）

    def on_mouse(event, x, y, flags, _):
        names = clicking["on"]
        if event == cv2.EVENT_LBUTTONDOWN and names:
            clicks.append([int(x / DISPLAY_SCALE), int(y / DISPLAY_SCALE)])  # 窓は縮めて出しているので、元の大きさに直す
            if len(clicks) == len(names):
                if names is OPEN_CLICK_NAMES:
                    door.set_open_points(clicks[0], clicks[1])
                elif names is FRONT_CLICK_NAMES:
                    front.set_points(clicks, door)
                else:
                    door.set_points(clicks[0], clicks[1])
                clicks.clear()
                clicking["on"] = None

    cv2.setMouseCallback(window, on_mouse)
    smoothed = None
    last_follow = 0.0
    last_snapshot = 0.0
    carrot = None
    last_result_number = 0
    frame_count = 0
    lost_since = None  # カメラのずれが合わなくなった時刻

    while True:
        ok, frame = cap.read()
        if not ok:
            continue
        frame_count += 1
        if frame_count == 15 and door.auto_relocate(frame):
            print("起動したので、テープから自動で合わせ直した")  # カメラが落ち着くまで少し待ってから
        if time.time() - last_follow > FOLLOW_SECONDS:
            door.follow_camera(frame)  # カメラが動いていたら、蝶番などをずらして合わせる
            last_follow = time.time()
            # 目印が 3 秒合わなければ、カメラが大きく動いたとみなし、テープから合わせ直す（扉が閉まっているときだけ）
            lost_since = None if door.aligned_ok else (lost_since or time.time())
            if lost_since and time.time() - lost_since > 3 and door.auto_relocate(frame):
                print("カメラが大きく動いたので、テープから自動で合わせ直した")
                lost_since = None
        if door.ready and not door.measure(frame):
            misses.record(frame, door)
        if door.degrees is not None:
            smoothed = door.degrees if smoothed is None else 0.3 * smoothed + 0.7 * door.degrees  # 少しだけなめらかにする
            if limiter.should_send(smoothed):
                server.send_door(smoothed)
        if detector is not None:
            carrots.pan_region = front.points(door).tolist() if front.ready else None
            carrots.submit(frame)
            carrot, taken, result_number = carrots.result()
            if result_number != last_result_number:  # 新しい結果が出たときだけ
                loading.update(carrot, door, taken)
                front.update(carrots.all_detections(), door, frame)
                last_result_number = result_number
            front.send(server, now=time.time())
        seen, pan = (carrots.all_detections(), carrots.latest_pan()) if detector is not None else ((), None)
        view = draw(frame, door, server, carrot, loading, clicks, clicking["on"], front, seen, pan)
        cv2.imshow(window, view)
        if time.time() - last_snapshot > 1.0:  # 今の画面を 1 秒ごとに保存（窓が見えないときに、あとから確かめる用）
            SNAPSHOT_PATH.parent.mkdir(parents=True, exist_ok=True)
            cv2.imwrite(str(SNAPSHOT_PATH), view)
            last_snapshot = time.time()

        key = cv2.waitKey(1) & 0xFF
        if key in (ord("q"), 27):
            break
        if key == ord("c"):
            door.remember_closed(frame)
        if key == ord("h"):
            clicks.clear()
            clicking["on"] = CLICK_NAMES
        if key == ord("j"):
            clicks.clear()
            clicking["on"] = OPEN_CLICK_NAMES
        if key == ord("o"):
            door.remember_open(frame)
        if key == ord("f"):
            clicks.clear()
            clicking["on"] = FRONT_CLICK_NAMES
        if key == ord("t"):
            server.send_door(0.0 if server.door_angle > 5 else args.open_degrees)

    cap.release()
    cv2.destroyAllWindows()


if __name__ == "__main__":
    main()
