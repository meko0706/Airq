@echo off
title AirQ Raum-KI einrichten
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0KI-EINRICHTEN.ps1"
if errorlevel 1 echo Einrichtung nicht abgeschlossen. Bitte die Meldung oben beachten.
pause
