@echo off
chcp 65001 >nul
echo Streamer Mode wird aktualisiert ...
taskkill /im StreamerMode.exe >nul 2>&1
timeout /t 2 /nobreak >nul
taskkill /f /im StreamerMode.exe >nul 2>&1
start "" "%~dp0StreamerMode.exe" --update
