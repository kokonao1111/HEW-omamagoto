#!/usr/bin/env python3
"""展示用 PC で、サーバー・写真のサーバー・カメラ・Unity をまとめて起動し、落ちたら起動し直す。

  Mac     : .venv/bin/python tools/launcher.py
  Windows : .venv\\Scripts\\python tools\\launcher.py

  --only server dish   … 名前を指定したものだけ起動する
  --dry-run            … 起動するコマンドを見るだけ（起動しない）
  --config 別.toml      … 設定ファイルを変える（既定 tools/launch.toml）

何を・どの順で起動するかは tools/launch.toml に書く。Mac でも Windows でも同じものが動く（Python 3.11 以上）。
API キーなど要る環境変数が無ければ、起動のときに画面に出さずに聞く（ファイルには書かない）。
止めるのは Ctrl+C。起動したものを全部止めてから終わる。
"""
import argparse
import getpass
import os
import signal
import socket
import subprocess
import sys
import time
from datetime import datetime
from pathlib import Path

try:
    import tomllib
except ModuleNotFoundError:   # Python 3.10 以前
    sys.exit("Python 3.11 以上で動かす（.venv の Python を使う）")

ROOT = Path(__file__).resolve().parent.parent
WINDOWS = os.name == "nt"
MAX_DELAY = 10          # 起動し直すまでの最長の秒数（要件定義書 7 章：10 秒以内）
STABLE_SECONDS = 60     # これだけ動き続けたら、待ち時間を最初の長さに戻す


def now():
    return datetime.now().strftime("%H:%M:%S")


def say(text):
    print(f"[{now()}] {text}", flush=True)


class Service:
    def __init__(self, conf, settings, env):
        self.name = conf["name"]
        self.cwd = ROOT / conf.get("cwd", ".")
        self.cmd = self.resolve(conf)
        self.env = env
        self.wait_port = conf.get("wait_port")
        self.delay0 = float(settings.get("restart_delay", 2))
        self.delay = self.delay0
        self.log_path = ROOT / settings.get("log_dir", "logs/launcher") / f"{self.name}.log"
        self.proc = None
        self.started = 0.0
        self.restart_at = None
        self.restarts = 0

    def resolve(self, conf):
        """OS に合ったコマンドを選び、{python} を置き換える。実行ファイルが無ければ fallback を使う"""
        cmd = list(conf.get("cmd_windows") if WINDOWS and conf.get("cmd_windows") else conf["cmd"])
        cmd = [sys.executable if c == "{python}" else c for c in cmd]
        first = cmd[0]
        looks_like_path = first.startswith(".") or "/" in first or "\\" in first
        if looks_like_path and not (self.cwd / first).exists() and not (ROOT / first).exists():
            if conf.get("fallback"):
                return [sys.executable if c == "{python}" else c for c in conf["fallback"]]
        return cmd

    def start(self):
        self.log_path.parent.mkdir(parents=True, exist_ok=True)
        log = open(self.log_path, "a", encoding="utf-8")
        log.write(f"\n===== {datetime.now():%Y-%m-%d %H:%M:%S} 起動 {' '.join(self.cmd)} =====\n")
        log.flush()
        flags = subprocess.CREATE_NEW_PROCESS_GROUP if WINDOWS else 0
        try:
            self.proc = subprocess.Popen(self.cmd, cwd=self.cwd, env=self.env, stdout=log, stderr=subprocess.STDOUT,
                                         stdin=subprocess.DEVNULL, creationflags=flags,
                                         start_new_session=not WINDOWS)
        except OSError as e:
            say(f"{self.name}：起動できない（{e}）。{self.delay:.0f} 秒後にもう一度")
            self.proc = None
            self.schedule_restart()
            return
        finally:
            log.close()
        self.started = time.time()
        self.restart_at = None
        say(f"{self.name}：起動した（pid {self.proc.pid}）。ログ {self.log_path.relative_to(ROOT)}")

    def schedule_restart(self):
        self.restart_at = time.time() + self.delay
        self.delay = min(self.delay * 2, MAX_DELAY)

    def check(self):
        """落ちていたら、少し待ってから起動し直す"""
        if self.proc is not None and self.proc.poll() is not None:
            code = self.proc.returncode
            self.proc = None
            if time.time() - self.started > STABLE_SECONDS:
                self.delay = self.delay0
            say(f"{self.name}：止まった（終了コード {code}）。{self.delay:.0f} 秒後に起動し直す。くわしくは {self.log_path.relative_to(ROOT)}")
            self.schedule_restart()
        if self.proc is None and self.restart_at is not None and time.time() >= self.restart_at:
            self.restarts += 1
            self.start()

    def stop(self):
        if self.proc is None or self.proc.poll() is not None:
            return
        try:
            if WINDOWS:
                self.proc.send_signal(signal.CTRL_BREAK_EVENT)
            else:
                os.killpg(self.proc.pid, signal.SIGINT)   # Ctrl+C と同じ（サーバーはデバイスを切ってから終わる）
            self.proc.wait(timeout=8)
        except Exception:
            self.proc.kill()
        say(f"{self.name}：止めた")


def wait_port(port, seconds=30):
    end = time.time() + seconds
    while time.time() < end:
        with socket.socket() as s:
            s.settimeout(0.5)
            if s.connect_ex(("127.0.0.1", port)) == 0:
                return True
        time.sleep(0.5)
    return False


def main():
    ap = argparse.ArgumentParser(description="展示用 PC でまとめて起動する")
    ap.add_argument("--config", default=str(ROOT / "tools" / "launch.toml"))
    ap.add_argument("--only", nargs="*", help="名前を指定したものだけ起動する")
    ap.add_argument("--dry-run", action="store_true", help="起動するコマンドを見るだけ")
    a = ap.parse_args()

    conf = tomllib.loads(Path(a.config).read_text(encoding="utf-8"))
    settings = conf.get("settings", {})
    targets = [s for s in conf.get("service", []) if (s.get("name") in a.only if a.only else s.get("enabled", True))]
    if not targets:
        sys.exit("起動するものがない（launch.toml の enabled か --only を確かめる）")

    # 要る環境変数（API キーなど）を、画面に出さずに聞く。このランチャーと、起動したものの中だけで使う
    env = dict(os.environ)
    env.setdefault("PYTHONUNBUFFERED", "1")    # ログがすぐ書かれるように
    for s in targets:
        for key in s.get("require_env", []):
            if not env.get(key) and not a.dry_run:
                value = getpass.getpass(f"{s['name']} に {key} が要る。入れて Enter（画面には出ない）: ").strip()
                if not value:
                    sys.exit(f"{key} が無いので止める")
                env[key] = value

    # Ctrl+C のほか、ターミナルを閉じたとき・止める合図が来たときも、起動したものを全部止めてから終わる
    def interrupt(*_):
        raise KeyboardInterrupt
    signal.signal(signal.SIGINT, interrupt)
    signal.signal(signal.SIGTERM, interrupt)
    if not WINDOWS:
        signal.signal(signal.SIGHUP, interrupt)

    services = [Service(s, settings, env) for s in targets]
    print("起動するもの：")
    for s in services:
        print(f"  {s.name:14s} {' '.join(s.cmd)}   （場所 {s.cwd.relative_to(ROOT) if s.cwd != ROOT else '.'}）")
    skipped = [s["name"] for s in conf.get("service", []) if s not in targets]
    if skipped:
        print("起動しないもの（enabled = false）：" + "、".join(skipped))
    if a.dry_run:
        return

    try:
        for s in services:
            s.start()
            if s.wait_port and s.proc is not None:
                if wait_port(s.wait_port):
                    say(f"{s.name}：{s.wait_port} 番が開いた")
                else:
                    say(f"{s.name}：{s.wait_port} 番が 30 秒たっても開かない。ログを見る（そのまま続ける）")
        say("全部起動した。止めるのは Ctrl+C")
        while True:
            time.sleep(1)
            for s in services:
                s.check()
    except KeyboardInterrupt:
        print()
        say("止めます")
    finally:
        for s in reversed(services):
            s.stop()


if __name__ == "__main__":
    main()
