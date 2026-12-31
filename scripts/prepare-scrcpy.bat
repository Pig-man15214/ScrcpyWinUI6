@echo off
setlocal
rem Copy official scrcpy win64 release into Runtime\scrcpy (bundled runtime, not in git)
rem Usage: scripts\prepare-scrcpy.bat "D:\path\to\scrcpy-win64-vX.Y"
set "SRC=%~1"
if "%SRC%"=="" (
  echo Usage: prepare-scrcpy.bat "<scrcpy-win64 dir>"
  exit /b 1
)
if not exist "%SRC%\scrcpy.exe" (
  echo Error: %SRC%\scrcpy.exe not found
  exit /b 1
)
set "ROOT=%~dp0.."
set "DST=%ROOT%\Runtime\scrcpy"
if exist "%DST%" rmdir /s /q "%DST%"
mkdir "%DST%"
copy /y "%SRC%\*" "%DST%\" >nul
echo Bundled scrcpy to %DST%
endlocal
