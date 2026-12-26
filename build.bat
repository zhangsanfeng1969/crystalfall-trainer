@echo off
setlocal
rem ---------------------------------------------------------------------------
rem  Crystalfall Trainer - Locked Edition (v1.4)
rem  Builds a single-file WinForms EXE with the csc that ships with Windows.
rem ---------------------------------------------------------------------------
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" set "CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo [x] csc.exe not found. Install .NET Framework 4.x first.
  pause
  exit /b 1
)
if not exist "out" mkdir "out"

"%CSC%" /nologo /target:winexe /optimize+ /unsafe /win32manifest:"src\app.manifest" ^
  /out:"out\CrystalfallTrainer_v1.4_locked.exe" ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  "src\Memory.cs" "src\Trainer.cs"

if errorlevel 1 (
  echo [x] Build failed.
  pause
  exit /b 1
)
echo [ok] out\CrystalfallTrainer_v1.4_locked.exe
pause
