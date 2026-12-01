# カメラ 3 台の試しの道具を、決まった順番で起動する（Windows・PowerShell）。2026-12-01
#
#   .\tools\start_cameras.ps1
#
# 起動するもの（上から順に）：
#   1. 電子レンジの扉   camera\door_watch.py  --camera 1 --tape   （Unity への仮のサーバー 9000 番も兼ねる）
#   2. センター（まな板）camera\main.py       --camera 3          （包丁・にんじん・ピーマン・レタス・ブロッコリー〔models/kitchen.onnx〕・フライパン）
#   3. コンロの野菜     camera\veg_watch.py   --camera 2          （にんじん・ピーマン・レタス・ブロッコリー・フライパン）
# そのあと Unity で再生すると、自動でつながる。
#
# センターのカメラがないとき（2026-12-01）：
#   .\tools\start_cameras.ps1 -Center 1
#   カメラ 1（扉のカメラ）をセンターの位置に置いて、センターの道具（main.py）を --camera 1 で動かす。
#   扉の道具は動かさず、代わりに camera\relay_server.py が Unity への仮のサーバーになる。
#   位置合わせはカメラごとに別（camera\config\calib_cam1.json）。はじめてのときは、センターの窓で c を押して 4 隅をクリックする
#
# 順番が大事：USB の通り道が足りないと、3 台目のカメラが開けない（あとから開くカメラが、はじめに重い形式で開こうとするため）。
# この順番なら 3 台とも開けた（12-01 に確かめた）。それでも開けなかった道具は、少し待って 3 回までやり直す。
# いちばん確実なのは、カメラを別々の USB の口（パソコンの前と後ろ など）につなぐこと。
# 止めるときは、それぞれのカメラの窓で q。出力は logs\launcher\ に残る。

param(
    [int]$Center = 3  # センターの道具に使うカメラの番号（3 = ふだん。1 = 扉のカメラを代わりに使う）
)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root
$python = Join-Path $root ".venv\Scripts\python.exe"
$logs = Join-Path $root "logs\launcher"
New-Item -ItemType Directory -Force $logs | Out-Null

$env:PYTHONIOENCODING = "utf-8"   # ログを UTF-8 で書く
$env:YOLO_AUTOINSTALL = "false"   # ultralytics が勝手に onnxruntime を入れ直して、GPU 版をこわさないように

function Start-Tool($name, $arguments, $waitSeconds) {
    for ($try = 1; $try -le 3; $try++) {
        $process = Start-Process -FilePath $python -ArgumentList (@("-u") + $arguments) -WorkingDirectory $root `
            -RedirectStandardOutput (Join-Path $logs "$name.out.log") -RedirectStandardError (Join-Path $logs "$name.err.log") -PassThru
        Start-Sleep -Seconds $waitSeconds
        if (-not $process.HasExited) {
            Write-Host "起動した: $name"
            return $true
        }
        Write-Host "$name がすぐに止まった（カメラが開けなかった など）。$try 回目。少し待ってやり直す"
        Start-Sleep -Seconds 3
    }
    Write-Host "$name を起動できなかった。logs\launcher\$name.err.log を見る"
    return $false
}

# 1. 扉（サーバーを兼ねる）。9000 番が開くまで待つ。
#    カメラ 1 をセンターに使うときは、扉の道具は動かさず、サーバーだけの道具を動かす
if ($Center -eq 1) {
    $serverStarted = Start-Tool "relay" @("camera\relay_server.py") 3
} else {
    $serverStarted = Start-Tool "door" @("camera\door_watch.py", "--camera", "1", "--tape") 5
}
if ($serverStarted) {
    for ($i = 0; $i -lt 40; $i++) {
        if (netstat -ano | Select-String ":9000 .*LISTENING") { break }
        Start-Sleep -Seconds 1
    }
}
# 2. センター（学習モデルの読み込みに時間がかかる）
Start-Tool "center" @("camera\main.py", "--camera", "$Center", "--server", "ws://localhost:9000/camera", "--snapshot", "camera\captures") 20 | Out-Null
# 3. コンロの野菜
Start-Tool "veg" @("camera\veg_watch.py", "--camera", "2") 15 | Out-Null
Write-Host "全部起動した。Unity で再生すると、つながる"
