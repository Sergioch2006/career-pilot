# Orquestrador sequencial de GPU (Kev x Magnitude)

GPU local: Kev-4B bf16 (~12 GB) e Magnitude/Muse Glimmer 30B nunca
residentes juntos. O CareerPilot orquestra sob demanda; nenhum dos dois
fica ligado fora da execuÃ§Ã£o que precisa dele.

## Quem usa o quÃª (cÃ³digo, 2026-12-28)

- Scan 09:00/15:00 (inbox/import): JobFit = DeepSeek, ATS = Qwen,
  MarketResearch = Qwen, InterviewGuide = Google. **Magnitude nÃ£o entra
  no scan.** Kev entra como decisÃ£o advisory (evidÃªncia/triagem).
- Magnitude = tarefas locais de prep sob demanda: PrepEvaluation,
  ProfileInterviewer (perguntas de prep e entrevistador de perfil).
  EvalGates estÃ¡ roteado para Magnitude mas ainda nÃ£o tem chamador.
- Roteamento inalterado: Magnitude continua primÃ¡rio local; fallback pago
  DeepSeek -> Qwen -> Google, sem Magnitude na cadeia. Tarefa local espera
  retry/backoff do ResilientChatClient antes de o pago assumir.

## SequÃªncia

1. Lote de decisÃ£o (scan/preview/endpoint) pede a GPU: orquestrador sobe
   o Kev se livre, espera a porta (medido: ~4,5 min de carga), decide,
   e o idle-stop (padrÃ£o 10 min) para o Kev e libera a VRAM.
2. Tarefa de prep pede o Magnitude: se o Kev residente foi subido pelo
   orquestrador, espera o lote terminar, para o Kev, libera a VRAM e sobe
   o Magnitude (`magnitude serve`, porta 10100). Idle-stop padrÃ£o 15 min.
3. Nunca mata processo manual do usuÃ¡rio: Magnitude ativo -> Kev cai para
   fallback advisory (`gpu_busy_magnitude`); Kev manual ativo ->
   Magnitude nÃ£o sobe por cima (`gpu_busy_kev`) e a tarefa local segue
   retry/backoff -> fallback pago. VRAM ocupada por outro processo ->
   `gpu_busy_vram`, sem contender.
4. ConcorrÃªncia: semaphore serializa subir/parar; contador de uso impede
   double-start e idle-stop no meio de um lote.

## Tempos medidos (2026-12-28, RTX 3060, sem kernels otimizados)

- Kev start -> escutando: ~4,5 min. DecisÃ£o estado ~75 tokens: ~1,7 s.
- LatÃªncia cresce ~20 ms/token: 511 tokens ~9 s; 1.460 ~29 s; 2.881 ~60 s.
  Por isso a evidÃªncia usa excerto focado do inventÃ¡rio (teto 2.000
  caracteres) e timeout de 30 s. Timeout curto Ã© armadilha: o cliente
  abandona mas o Kev continua e enfileira o prÃ³ximo pedido.

## Switches (appsettings, defaults no cÃ³digo)

- `Decision`: Enabled, AutoStart (true), IdleStopMinutes (10),
  StartScriptPath, StartupTimeoutSeconds (360), TimeoutSeconds (30),
  UncertaintyLow/High (0,35/0,65), MaxEvidenceTerms (12),
  MaxStateChars (2000), BaseUrl, Model.
- `Gpu`: MagnitudeAutoStart (true), MagnitudeIdleStopMinutes (15),
  MagnitudeCliPath, MagnitudePort (10100), MagnitudeModelId (opcional),
  VramBusyThresholdMiB (4096).

## OperaÃ§Ã£o manual

- Status: `GET /api/decisions/status` (inclui estado GPU/VRAM).
- Preparar janela: `POST /api/decisions/gpu/prepare {"target":"kev"|"magnitude"}`.
- Parar o que o orquestrador subiu: `POST /api/decisions/gpu/stop {"target":...}`.
- Scripts: `<kev-eval>\\start-kev.ps1` / `stop-kev.ps1`;
  `tools\start-magnitude.ps1` / `tools\stop-magnitude.ps1` neste repo.

## Limites honestos

- NÃ£o hÃ¡ agendador prÃ³prio: o gatilho Ã© a demanda (primeiro lote do scan
  sobe o Kev; primeira tarefa de prep sobe o Magnitude). Sem lote de
  decisÃ£o no scan, Kev nem sobe â€” que Ã© o comportamento pedido.
- Subida do Kev Ã© lenta (~4,5 min): o primeiro lote da janela paga esse
  custo; lotes seguintes na mesma janela reusam o residente.
- Carga do modelo Magnitude Ã© assÃ­ncrona e lenta (medido: minutos com
  VRAM oscilando, sem concluir no smoke de 2026-12-28). O orquestrador
  pede a carga ao preparar (MagnitudeModelId padrÃ£o = Muse Glimmer
  IQ2_XXS); se a tarefa de prep chegar com o modelo ainda carregando, o
  ResilientChatClient faz retry/backoff e o fallback pago pode assumir
  aquela chamada. Serve/preparar/evict foram verificados ao vivo; a
  inferÃªncia completa do Magnitude nÃ£o foi neste ciclo.

