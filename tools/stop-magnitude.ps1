# Para o modelo ativo do Magnitude (libera a VRAM). O servico `serve`
# continua de pe sem modelo residente; para encerrar o servico que o
# orquestrador subiu, use POST /api/decisions/gpu/stop {"target":"magnitude"}
# ou feche o processo `magnitude serve`.
$cli = Join-Path $env:LOCALAPPDATA 'Programs\Magnitude CLI\magnitude.exe'
if (-not (Test-Path $cli)) { Write-Error "Magnitude CLI nao encontrado: $cli"; exit 1 }
& $cli models stop
& $cli status
if (Get-Command nvidia-smi -ErrorAction SilentlyContinue) {
    nvidia-smi --query-gpu=memory.used,memory.total --format=csv
}
