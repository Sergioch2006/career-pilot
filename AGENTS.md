# Time de Multiagentes - CareerPilot Local

## Regras Gerais
- Projeto 100% local-first.
- Backend: .NET 10 (ASP.NET Core Web API) na pasta `/src/backend`.
- Frontend: React + Vite + TypeScript + Tailwind na pasta `/src/frontend`.
- Banco de Dados: SQLite local (arquivo `careerpilot.db`).
- IA Agnóstica: Usar `Microsoft.Extensions.AI` (`IChatClient`) para permitir troca entre provedores (DeepSeek, Qwen/DashScope, Google Gemini, Magnitude local) via configuração. Não há uso de embeddings no código atual (sem `IEmbeddingGenerator`, sem vector store); não afirmar o contrário. O roteamento vigente por tarefa está na seção "Roteamento de IA" abaixo; não alterá-lo sem aprovação do usuário. (O pacote `OllamaSharp` ainda é referenciado como legado; o runtime local vigente é o Magnitude.)
- Engenharia de Plataforma: Chamadas de IA passam pelo decorador de resiliência (Polly: retry, circuit breaker, fallback) e registram telemetria de tokens/latência/custo (OpenTelemetry + `AiExecutionLogs`), com validação por testes automatizados (Evaluation Gates em `tests/CareerPilot.Evals`). MCP existe apenas como configuração/opções; ferramentas externas de fetch/browser via MCP não são oferecidas ao LLM (endurecimento de 2026-12-27).
- Internacionalização (i18n): Todo texto visível no Frontend deve usar `react-i18next` (nunca textos fixos no código), com suporte completo a `PT-br` e `EN-us` via seletor persistente no cabeçalho.

## Spec-Driven Development (SDD)
- Estrutura em `specs/` (aprovada pelo usuário em 2026-12-30, vigente): `specs/README.md` (fluxo e hierarquia de fontes), `specs/constitution.md` (princípios duráveis) e `specs/templates/` (`spec.md`, `plan.md`, `tasks.md`).
- Antes de qualquer mudança de comportamento, contrato de API, modelo de dados, prompt/roteamento de IA ou regra de negócio, ler `specs/constitution.md` e a spec/plan/tasks da feature (`specs/NNN-feature/`); implementar só o que a spec cobre, atualizar `tasks.md` durante a execução e atualizar spec/plan em caso de desvio — nunca deixar a spec descrevendo um sistema que não existe.
- Hierarquia: segurança/limites permanentes do usuário > instrução direta do usuário (contradição com a spec = proposta de emenda, sinalizar) > constituição + spec da feature > este `AGENTS.md` (operação vigente) > README/memória do agente. Conflito entre fontes é sinalizado ao usuário, nunca resolvido em silêncio.
- Bugfix localizado e ajuste de texto não precisam de spec nova; o restante segue o fluxo specify → clarify → plan → tasks → implement → verify de `specs/README.md`. Nenhuma dúvida `[NEEDS CLARIFICATION]` aberta vai para a implementação.

## Papéis dos Agentes
Papéis de trabalho para agentes de código neste repositório (não são serviços nem agentes em execução no app; skills relacionadas em `.agent/skills/`):
1. **@Architect**: Define estrutura de pastas, tabelas do banco e contratos da API.
2. **@Backend**: Escreve código C#, endpoints REST, leitura de PDF/DOCX, conexão com SQLite/MCP, Polly e OpenTelemetry.
3. **@Frontend**: Cria as telas em React, formulários de upload/paste, checklist de aprendizados e visualização de PDFs.
4. **@PDF_Specialist**: Cria templates HTML/CSS (Guia de Entrevista e Currículo ATS) e gera os arquivos finais.
5. **@QA_Platform**: Cria testes de Evaluation Gates (`xUnit`) para validar qualidade, schema JSON e consistência das respostas da IA.

---

## Especificações vigentes (atualizado em 2026-12-28)

### Princípios de conteúdo e perfil
- O perfil do CareerPilot é um **inventário-mestre** deliberadamente abrangente de tudo que é verdadeiro na carreira do usuário; o currículo enviado em cada candidatura é o **recorte ATS** adaptado àquela vaga. Nunca encolher o inventário para caber no recorte.
- **Precisão factual estrita**: nunca inventar nem exagerar experiência, e nunca subestimar o que ele fez. Skill sem evidência no inventário não entra no ATS; lacuna não confirmada é tratada como não confirmada, não como fraqueza estabelecida. Estudo é apresentado como estudo, nunca como produção.
- Respostas do módulo de Preparação só chegam ao perfil por **promoção explícita** aprovada pelo usuário (com opção de salvar também como aprendizado para o ATS). Nenhum fluxo automático altera perfil, currículo-base ou ATS a partir da preparação.
- **Plano de Estudos** (card na aba Preparação, 2026-12-29): tópicos de gap semeados de forma idempotente por slug (`StudyPlanSeed`, preserva o status editado pelo usuário: NaoIniciado/Estudando/Atestado), com links e progresso das perguntas vinculadas por `PrepQuestion.Topic`. Mudar status não escreve em perfil/currículo/ATS; a única ponte segue sendo a promoção explícita.

### Currículo ATS (ats-rich-v4 / ats-qwen4-nothink-v5 / ats-lang-v7)
- Regra do usuário (2026-12-28): **não economizar conteúdo nem keywords do ATS; economizar queries de IA.**
- Alvo: **2 páginas cheias** (até 3; nunca 1 página enxuta). Todas as experiências profissionais em ordem cronológica reversa, desde 2008.
- Orçamento: **24–32 skills**, bullets 6/3 (experiências relevantes/demais), 4 experiências relevantes em destaque.
- Usar a **terminologia exata da vaga** (requisitos + desejáveis + stack) somente quando houver evidência no inventário, incluindo forma por extenso + sigla. Sem evidência, sem termo.
- **Idioma do ATS** (regra do usuário, 2026-12-29, correção 15:08; `AtsLanguageDetector`, determinístico, sem LLM): vaga em inglês **ou** exigindo inglês fluente **ou avançado** ("inglês fluente", "fluência em inglês", "fluent English", "inglês avançado", "advanced English", "advanced proficiency in English" etc. no título/descrição/requisitos) gera ATS **em inglês**; nos demais casos, em português. O usuário tem **inglês avançado** (6+ anos em multinacionais, comunicação diária em inglês) — inglês básico/intermediário sozinho não muda o idioma. Nível afirmado segue o exigido/comprovado: vaga que exige só avançado afirma **"Advanced English"** e nunca fluência (guarda determinística rebaixa "Fluent English" do payload para "Advanced English"); vaga que exige fluente afirma "Fluent English". Descrição em inglês é detectada por stopwords PT×EN. Termo técnico mantém a grafia exata da vaga; frase em linguagem natural segue o idioma do currículo ("Inglês fluente" ↔ "Fluent English", "Inglês avançado" ↔ "Advanced English") na geração, na injeção de keyword e na cobertura (equivalência conta como presença nos dois sentidos). Headings, `lang` do HTML, nome do arquivo e `target_title` acompanham o idioma.
- Guardas determinísticas obrigatórias: **injeção de keyword** (termo da stack evidenciado no inventário e omitido pelo modelo é injetado com a grafia exata da vaga) e **remoção de skill inventada** (ex.: AKS, Datadog, SAP S/4HANA quando a evidência é SAP HANA — corrigir para a variante evidenciada).
- Relatório de cobertura separa termo **ausente** de termo **ausente mas presente no inventário (omissão do recorte)**, com destaque visual para a omissão.
- `target_title` é sempre o **título profissional do usuário**, nunca o título da vaga nem o nome da empresa; guarda com fallback para o headline do perfil.
- **Sem seção "Projetos Relevantes"** no ATS; experiências profissionais no lugar.
- Fingerprint de cache vigente: `ats-rich-v4` + `ats-qwen4-nothink-v5` + `ats-lang-v7` (+ idioma detectado); mudança de formato/modelo/idioma exige bump para regenerar caches antigos na próxima abertura.
- Geração do PDF: HTML → Playwright/Chromium (A4). PdfPig é só para leitura/extração de PDF, não geração.

### Roteamento de IA (não alterar sem aprovação do usuário)
IDs de modelo podem viver na configuração local (`appsettings.Development.json`, ignorado pelo git) e não apenas nos defaults do código; conferir os dois antes de afirmar o roteamento.
- **JobFit**: DeepSeek `deepseek-flash`.
- **ATS**: primário **Qwen `qwen4-35b-a3b` com raciocínio desligado** (`enable_thinking: false`) → primeiro fallback **Gemini Helium `gemini-helium` nível `minimal`** → `qwen-plus` → DeepSeek. Sem provider Google genérico no fim da cadeia do ATS.
- **MarketResearch**: `qwen-plus`.
- **Guia de entrevista**: Google `gemini-3.8-flash`.
- **PrepEvaluation / ProfileInterviewer**: local, **Magnitude** com Muse Glimmer 1.5 30B. Magnitude não faz parte do fallback pago; tarefas locais aguardam retry/backoff antes de o fallback pago assumir. Não remover o Magnitude nem seu roteamento sem ordem expressa.
- **Fallback pago geral**: DeepSeek → Qwen → Google.
- Toda chamada de IA registra telemetria (operação, provider, modelo, tokens, latência, custo estimado, uso de fallback) em `AiExecutionLogs`; taxas de custo por modelo mantidas atualizadas junto ao roteamento. Reutilizar resultado já gerado em vez de pagar nova chamada quando o conteúdo não mudou.
- Troca de modelo só após eval comparativo no mesmo input (cobertura determinística, fidelidade ao inventário, completude, custo/ATS, latência), como nos evals de 2026-12-28 (Qwen, thinking-off, Helium).

### Kev — provider de decisão local
- `IDecisionProvider` / `KevDecisionProvider`: decisões tipadas locais (noul/choice/score) com probabilidades calibradas; não gera texto.
- Uso vigente: **pré-check de evidência** na cobertura do ATS, apenas **advisory** — nunca bloqueia download, nunca rejeita vaga, nunca substitui a cobertura determinística.
- Política (`DecisionPolicy`): evidência direta; elegibilidade só fora da faixa **[0.35, 0.65]** (dentro = fallback para o julgamento principal); **guarda de mentoria** determinística — menção a mentoria técnica nunca conta como liderança e sempre cai para fallback; relevância apenas para ranking relativo.
- Elegibilidade/relevância estão implementadas e testadas, mas **ainda não ligadas a um fluxo real**; ligar exige aprovação do usuário.
- Logs de decisão sem texto pessoal.

### Orquestrador de GPU (Kev × Magnitude)
- GPU é recurso sequencial exclusivo: Kev e Magnitude **nunca rodam ao mesmo tempo** (VRAM da GPU local não comporta os dois).
- `GpuOrchestrator`: semáforo + contagem de uso; **só para o que ele mesmo iniciou**; nunca mata processo manual do usuário; nunca disputa a GPU — conflito vira fallback com motivo registrado (`gpu_busy_magnitude` / `gpu_busy_kev` / `gpu_busy_vram`).
- Ciclo de vida sob demanda: lazy-start no primeiro uso e idle-stop (Kev ~10 min, Magnitude ~15 min), liberando a VRAM. Scan das 09:00/15:00 não usa Magnitude.
- Detalhes e scripts manuais em `docs/gpu-orchestrator.md`.

### ATS Checker e carta de apresentação (specs 001/002, 2026-12-30)
- **ATS Checker** (aba "Auditar PDF"): auditoria determinística, sem IA, de PDF externo (`POST /api/ats-checker`, multipart ≤ 10 MB, `jobId` opcional para keywords). O PDF é auditado em memória e **nunca persistido**; checks com códigos neutros traduzidos no frontend (PT-br/EN-us), heurísticas de layout rotuladas como heurísticas, erros por `code` estável.
- **Carta de apresentação** (mesma aba da resposta ao recrutador): `POST /api/jobs/{id}/cover-letter`, idioma pela regra vigente do ATS, guardas determinísticas (skill sem evidência removida e reportada, inglês honesto), persistida em `FitAnalysisJson.carta_apresentacao` para reuso sem nova chamada. Texto editável, copiar/baixar `.txt`; **nada é enviado** — quem envia é o usuário.

### Testes E2E Playwright (regras CaseFlow QA Lab)
- Plano de testes escrito antes do código (`TEST-PLAN.md`, seção E2E); suíte gerada com IA e revisada.
- **Locators semânticos** (role/label/texto), **asserções web-first** com auto-wait, **zero sleeps**/esperas fixas, Page Objects leves só onde há repetição, retries desligados para flakiness aparecer.
- **API 100% mockada** por interceptação de rota (`src/frontend/e2e/fixtures.ts`, fixture automática): suíte determinística, custo US$ 0, nenhuma IA disparada, nenhum dado real lido ou alterado, backend não precisa estar no ar. Chamada sem mock falha o teste com diagnóstico.
- Porta dedicada **5199**; nunca reutilizar o Vite de dev (5173).
- Rodar: `npm run test:e2e` em `src/frontend` (`npm run test:e2e:ui` para modo interativo).
- Caminho com IA real somente em teste **opt-in** pulado por padrão (`real-ai.opt-in.spec.ts`, `CAREERPILOT_E2E_REAL_AI=1`).
- Mudança de comportamento visível exige teste E2E correspondente ou lacuna registrada no plano.

### Regras de desenvolvimento e operação
- Backend roda em `127.0.0.1:5050` e frontend em `127.0.0.1:5173`, sempre com **`ASPNETCORE_ENVIRONMENT=Development`**; sem isso o backend cai para configuração local incorreta.
- Não ler nem editar arquivos de configuração com chaves além do campo de modelo/roteamento autorizado; nunca expor chaves em logs, relatórios ou commits. Backup da configuração antes de trocar roteamento.
- Verificar afirmações sobre o app no código-fonte e ao vivo, não no README ou de memória.
- Antes de concluir uma mudança: suítes backend/frontend verdes, verificação ao vivo do fluxo real quando aplicável, e relatório honesto do que foi e do que não foi verificado.
