@echo off
cd /d "%~dp0"
if not exist "aTrustAutoLogin.exe" (
    powershell -ExecutionPolicy Bypass -File "%~dp0build.ps1"
)
start "" "%~dp0aTrustAutoLogin.exe"
