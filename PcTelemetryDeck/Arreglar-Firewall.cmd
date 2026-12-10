@echo off
setlocal
title Arreglar firewall - PC Telemetry Deck
set "RULE=PC Telemetry Deck (8080)"

net session >nul 2>&1
if errorlevel 1 (
    echo Pidiendo permisos de administrador...
    powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo.
echo Recreando la regla para todos los perfiles de red...
netsh advfirewall firewall delete rule name="%RULE%" >nul 2>&1
netsh advfirewall firewall add rule name="%RULE%" dir=in action=allow protocol=TCP localport=8080 profile=any enable=yes

echo.
echo Resultado:
netsh advfirewall firewall show rule name="%RULE%"

echo.
echo ============================================================
echo  Si en "Perfiles" pone "Cualquiera" (o "Any"), ya funciona.
echo  Recarga la pagina en el movil:  http://192.168.1.21:8080/
echo ============================================================
echo.
pause
