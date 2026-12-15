@echo off
cd /d "%~dp0.."
if not exist .venv\Scripts\python.exe (
  echo Run the setup file first.
  pause
  exit /b 1
)
set PYTHONUTF8=1
.venv\Scripts\python train\kitchen_train.py
pause
