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
# カメラを選ぶ（2026-12-01）：番号でも、映像の URL（スマホのカメラアプリなど）でもよい。none なら、その道具は動かさない
#   .\tools\start_cameras.ps1 -Door 1 -Center 3 -Veg 2      # ふだん（書かなければこの番号）
#   .\tools\start_cameras.ps1 -Door none -Center 2 -Veg 1   # 扉を見ないとき（12-01 夕方の置き方）
#   .\tools\start_cameras.ps1 -Center 1                     # センターがないとき、扉のカメラ 1 をセンターの位置に置いて使う
#   .\tools\start_cameras.ps1 -Door none -Center 2 -Veg 1 -Side 4   # 真横のカメラ（iPhone など）も使う。振り下ろしは真横から送る
#   扉を動かさないとき（none、またはセンターと同じカメラ）は、camera\relay_server.py が Unity への仮のサーバーになる。
#   番号とカメラの対応は tools\list_cameras.py で調べる。位置合わせはカメラごとに別（camera\config\calib_cam<番号>.json）
# Mac では tools/start_cameras.sh（使い方は同じ）
#
# 順番が大事：USB の通り道が足りないと、3 台目のカメラが開けない（あとから開くカメラが、はじめに重い形式で開こうとするため）。
# この順番なら 3 台とも開けた（12-01 に確かめた）。それでも開けなかった道具は、少し待って 3 回までやり直す。
# いちばん確実なのは、カメラを別々の USB の口（パソコンの前と後ろ など）につなぐこと。
# 止めるときは、それぞれのカメラの窓で q。出力は logs\launcher\ に残る。

param(
    [string]$Door = "1",    # 扉のカメラ（none = 扉を見ない）
    [string]$Center = "3",  # センター（まな板）のカメラ
    [string]$Veg = "2",     # コンロのカメラ（none = コンロを見ない）
    [string]$Side = "none",  # 真横のカメラ（camera\side_watch.py。振り下ろしを見る。none = 使わない）
    [switch]$SharedIds   # 先に server/ で go run . を起動。仮サーバーは使わない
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
if ($SharedIds) {
    if (-not (Test-NetConnection 127.0.0.1 -Port 9000 -InformationLevel Quiet)) {
        throw "共通 ID には Go サーバーが必要です。server/ で go run . を起動してください。"
    }
    $serverStarted = $false
    if ($Door -ne "none" -and $Door -ne $Center -and $Door -ne $Veg) {
        Start-Tool "door" @("camera\door_watch.py", "--camera", "$Door", "--tape", "--server", "ws://localhost:9000/camera") 5 | Out-Null
    }
} elseif ($Door -eq "none" -or $Door -eq $Center -or $Door -eq $Veg) {
    $serverStarted = Start-Tool "relay" @("camera\relay_server.py") 3
} else {
    $serverStarted = Start-Tool "door" @("camera\door_watch.py", "--camera", "$Door", "--tape") 5
}
if ($serverStarted) {
    for ($i = 0; $i -lt 40; $i++) {
        if (netstat -ano | Select-String ":9000 .*LISTENING") { break }
        Start-Sleep -Seconds 1
    }
}
# 2. センター（学習モデルの読み込みに時間がかかる）
if ($Center -ne "none") {
    $centerArgs = @("camera\main.py", "--camera", "$Center", "--server", "ws://localhost:9000/camera", "--snapshot", "camera\captures")
    if ($SharedIds) { $centerArgs += "--shared-ids" }
    if ($Side -ne "none") { $centerArgs += "--no-swing" }  # 振り下ろしは真横のカメラだけが送る
    Start-Tool "center" $centerArgs 20 | Out-Null
}
# 3. コンロの野菜
if ($Veg -ne "none") {
    $vegArgs = @("camera\veg_watch.py", "--camera", "$Veg")
    if ($SharedIds) { $vegArgs += "--shared-ids" }
    Start-Tool "veg" $vegArgs 15 | Out-Null
}
# 4. 真横（振り下ろし）
if ($Side -ne "none") {
    Start-Tool "side" @("camera\side_watch.py", "--camera", "$Side", "--server", "ws://localhost:9000/camera", "--snapshot", "camera\captures") 15 | Out-Null
}
Write-Host "全部起動した。Unity で再生すると、つながる"
