# Sobe o Magnitude (serve, primeiro plano) - API local em 127.0.0.1:10100.
# Uso manual: powershell -NoProfile -ExecutionPolicy Bypass -File tools\start-magnitude.ps1
# Via agente/SSH: WMI Win32_Process.Create (OpenSSH mata filhos da sessao).
# Normalmente quem sobe e o orquestrador GPU do CareerPilot, sob demanda.
# VRAM: Magnitude OU Kev, nunca os dois (GPU local).
$cli = Join-Path $env:LOCALAPPDATA 'Programs\Magnitude CLI\magnitude.exe'
if (-not (Test-Path $cli)) { Write-Error "Magnitude CLI nao encontrado: $cli"; exit 1 }
& $cli status
& $cli serve
