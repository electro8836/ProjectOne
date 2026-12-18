@echo off
setlocal
REM ============================================================
REM  Backend Build and Deploy - no manual input
REM  1) backend build  : create BackendFunction\.backend\publish.zip
REM  2) GetOtp.ps1     : 6-digit code from the key saved by SetupOtp.ps1
REM  3) backend deploy : upload (--yes skips the y/n prompt)
REM  Console login (backend login) must already be done.
REM  Pass "nopause" as the first argument to skip pauses (automation).
REM  Only one deploy runs at a time on this PC (all sessions/worktrees):
REM  others wait for %USERPROFILE%\.backnd\deploy.lock, up to 10 minutes.
REM ============================================================
cd /d "%~dp0"
set PROJ=BackendFunction
set ZIP=%PROJ%\.backend\publish.zip
set LOCK=%USERPROFILE%\.backnd\deploy.lock
set WAITED=0

REM mkdir is atomic: whoever creates the folder owns the deploy
:acquire
mkdir "%LOCK%" 2>nul
if not errorlevel 1 goto :locked
if "%WAITED%"=="0" (
	echo [WAIT] another deploy is running. waiting for it to finish...
	type "%LOCK%\owner.txt" 2>nul
)

if %WAITED% geq 600 (
	echo [FAILED] waited 10 minutes. if no deploy is running, delete "%LOCK%" and retry.
	goto :failnolock
)

ping -n 6 127.0.0.1 >nul
set /a WAITED+=5
goto :acquire

:locked
echo %DATE% %TIME% %~dp0> "%LOCK%\owner.txt"

echo ============================================
echo  [1/2] Backend Build - building...
echo ============================================
echo.

call backend build --project %PROJ% --non-interactive
if errorlevel 1 (
	echo.
	echo [FAILED] build failed. deploy aborted.
	goto :fail
)

echo.
echo ============================================
echo  [2/2] Backend Deploy - uploading to server...
echo ============================================
echo.

set BACKEND_CONSOLE_OTP=
for /f %%o in ('powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0GetOtp.ps1"') do set BACKEND_CONSOLE_OTP=%%o
if "%BACKEND_CONSOLE_OTP%"=="" (
	echo [FAILED] could not make the OTP code. run SetupOtp.ps1 first.
	goto :fail
)

call backend deploy ProjectOneFunction "%ZIP%" --project %PROJ% --yes --non-interactive
set RC=%errorlevel%
set BACKEND_CONSOLE_OTP=
if not "%RC%"=="0" (
	echo.
	echo [FAILED] deploy failed. if the console login expired, run "backend login" and retry.
	goto :fail
)

echo.
echo ============================================
echo  [SUCCESS] build and deploy completed.
echo ============================================
rmdir /s /q "%LOCK%"
if /i not "%~1"=="nopause" pause
exit /b 0

:fail
rmdir /s /q "%LOCK%"

:failnolock
if /i not "%~1"=="nopause" pause
exit /b 1
