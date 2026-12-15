"""Windows で、カメラの道具が遅くならないようにする（12-15）。

Unity などほかの窓を見ているあいだ、Windows は うしろの窓のプログラムを「省エネ」（EcoQoS）にして、
遅い CPU（i7-13620H の E コア）に回したり、速さをおさえたりする。
カメラの道具はみんなうしろの窓なので、センターが 1 秒に 27 回 → 7 回まで落ち、Unity の動きが遅くなった。
起動したときにこれを呼ぶと、このプログラムだけ省エネを切る（センターが 1 秒に 20〜28 回にもどった）。
Windows 以外では何もしない。
"""
import sys

PROCESS_POWER_THROTTLING = 4          # SetProcessInformation の種類（ProcessPowerThrottling）
THROTTLE_EXECUTION_SPEED = 0x1        # 省エネで遅くする
THROTTLE_IGNORE_TIMER = 0x4           # タイマーをまとめて遅らせる
ABOVE_NORMAL = 0x8000                 # 優先度「通常以上」


def keep_fast(above_normal=False):
    """このプログラムの省エネを切る。above_normal なら優先度も少し上げる。できたら True"""
    if sys.platform != "win32":
        return False
    try:
        import ctypes
        from ctypes import wintypes

        class Throttling(ctypes.Structure):
            _fields_ = [("Version", wintypes.ULONG), ("ControlMask", wintypes.ULONG), ("StateMask", wintypes.ULONG)]

        kernel32 = ctypes.WinDLL("kernel32", use_last_error=True)
        kernel32.GetCurrentProcess.restype = wintypes.HANDLE
        kernel32.SetProcessInformation.argtypes = [wintypes.HANDLE, ctypes.c_int, ctypes.c_void_p, wintypes.DWORD]
        kernel32.SetPriorityClass.argtypes = [wintypes.HANDLE, wintypes.DWORD]
        me = kernel32.GetCurrentProcess()
        # ControlMask で選んだ物を、StateMask 0 ＝「省エネにしない」にする
        info = Throttling(1, THROTTLE_EXECUTION_SPEED | THROTTLE_IGNORE_TIMER, 0)
        ok = bool(kernel32.SetProcessInformation(me, PROCESS_POWER_THROTTLING, ctypes.byref(info), ctypes.sizeof(info)))
        if above_normal:
            kernel32.SetPriorityClass(me, ABOVE_NORMAL)
        return ok
    except (OSError, AttributeError):
        return False
