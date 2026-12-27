@echo off
chcp 65001 >nul
setlocal
title Z-City Dedicated Server

set "SBOX_DIR=%FACEPUNCH_ENGINE%"
if "%SBOX_DIR%"=="" set "SBOX_DIR=C:\Program Files (x86)\Steam\steamapps\common\sbox"
set "SBOX_SERVER=%SBOX_DIR%\sbox-server.exe"
set "PROJECT_PATH=%~dp0z_city.sbproj"

if not exist "%SBOX_SERVER%" (
    echo [ERROR] sbox-server.exe not found at "%SBOX_SERVER%"
    echo Set FACEPUNCH_ENGINE or install s&box Dedicated Server.
    pause
    exit /b 1
)

echo Launching Z-City Dedicated Server:
echo   %PROJECT_PATH%
echo.
"%SBOX_SERVER%" +game "%PROJECT_PATH%" +hostname "Z-City" +maxplayers 32 %*
