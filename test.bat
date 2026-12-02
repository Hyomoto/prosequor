@echo off
setlocal
cd /d "%~dp0"

echo Select run type:
echo   1^) static tests only
echo   2^) full test suite
echo.
set /p CHOICE=Enter 1 or 2: 

if "%CHOICE%"=="1" (
  set SUITE=static
) else if "%CHOICE%"=="2" (
  set SUITE=full
) else (
  echo Invalid choice.
  exit /b 1
)

echo.
echo Log: "%~dp0tests.log"
echo.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0test.ps1" -Suite %SUITE%
set EXIT=%ERRORLEVEL%

exit /b %EXIT%
