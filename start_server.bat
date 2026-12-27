@echo off
chcp 65001 >nul
setlocal

title Z-City Dedicated Server

rem === Server Configuration (edit these or override via environment/CLI args) ===
if "%SERVER_NAME%"=="" set "SERVER_NAME=Z-City Server"
if "%MAX_PLAYERS%"=="" set "MAX_PLAYERS=32"
if "%START_MAP%"=="" set "START_MAP=3819060209"
if "%OWNERS%"=="" set "OWNERS="
if "%AUTO_BOTS%"=="" set "AUTO_BOTS=6"
if "%PRIVACY%"=="" set "PRIVACY=public"
if "%BROADCAST_MSG%"=="" set "BROADCAST_MSG="
if "%BROADCAST_INTERVAL%"=="" set "BROADCAST_INTERVAL=300"

set "SBOX_DIR=%FACEPUNCH_ENGINE%"
if "%SBOX_DIR%"=="" set "SBOX_DIR=C:\Program Files (x86)\Steam\steamapps\common\sbox"
set "SBOX_SERVER=%SBOX_DIR%\sbox-server.exe"
set "PROJECT_PATH=%~dp0z_city.sbproj"

if not exist "%SBOX_SERVER%" (
    echo [ERROR] sbox-server.exe not found at "%SBOX_SERVER%"
    echo Set FACEPUNCH_ENGINE or install s^&box Dedicated Server.
    pause
    exit /b 1
)

echo Launching Z-City Dedicated Server:
echo   Project : %PROJECT_PATH%
echo   Name    : %SERVER_NAME%
echo   Players : %MAX_PLAYERS%
echo   Map     : %START_MAP%
echo   Privacy : %PRIVACY%
echo   Bots    : %AUTO_BOTS%
if not "%OWNERS%"=="" echo   Owners  : %OWNERS%
echo.

"%SBOX_SERVER%" +game "%PROJECT_PATH%" +hostname "%SERVER_NAME%" +maxplayers %MAX_PLAYERS% +map %START_MAP% +zcity_owners "%OWNERS%" +zb_auto_bots %AUTO_BOTS% +zcity_privacy "%PRIVACY%" +zcity_broadcast_msg "%BROADCAST_MSG%" +zcity_broadcast_interval %BROADCAST_INTERVAL% %*
