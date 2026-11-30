@echo off
rem Double-click to put DNS back to automatic (DHCP).
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Set-Quad9DNS.ps1" -Undo
