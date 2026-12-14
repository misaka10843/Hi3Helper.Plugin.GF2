@echo off
setlocal
pwsh -NoProfile -File "%~dp0.github\scripts\Build-Plugin.ps1" %*
exit /b %errorlevel%
