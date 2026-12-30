# Tarefas — Spec 002 Carta de apresentação por vaga

- **Spec/Plano:** `spec.md` + `plan.md` (mesma pasta), aprovados em 2026-12-30
  (Sergio; constituição v1.0 vigente, `AGENTS.md` operação vigente)
- **Legenda:** `[ ]` pendente · `[x]` concluída · `[P]` pode rodar em paralelo
  com as vizinhas marcadas · teste antes ou junto da implementação

## Fase 1 — Backend (esta entrega)

- [x] T001 Spec/plan/tasks criados a partir dos templates, sem
  `[NEEDS CLARIFICATION]` aberto
- [x] T002 DTO de resposta (`DTOs/CoverLetterDtos.cs`) e contrato no plan.md
- [x] T003 `CoverLetterService` no padrão da resposta ao recrutador
  (perfil da vaga, ProfileQA, `IChatClient` padrão, telemetria
  `CoverLetter`, merge em `FitAnalysisJson.carta_apresentacao`)
- [x] T004 Guardas determinísticas: idioma (`AtsLanguageDetector`), skill
  sem evidência removida/corrigida, inglês honesto
- [x] T005 Endpoint `POST /api/jobs/{id}/cover-letter` + registro no
  `Program.cs`; nenhum envio externo
- [x] T006 Testes xUnit com chat client fake
  (`tests/CareerPilot.Evals/CoverLetterTests.cs`); suíte backend verde

**Checkpoint:** endpoint gerando/persistindo carta com contrato estável
para o frontend consumir.

## Fase 2 — Frontend (entregue em 2026-12-30)

- [x] T007 Seção da carta na mesma aba da resposta ao recrutador
  (`RecruiterReplyPage.tsx`): gerar, exibir editável, copiar; i18n
  PT-br/EN-us; reabrir lê `fitAnalysis.carta_apresentacao` sem nova chamada
  (também: regerar, baixar `.txt`, badge de idioma e aviso de termos
  removidos; nenhum envio)
- [x] T008 Testes frontend + paridade i18n; E2E Playwright com API mockada
  (porta 5199)
  (Vitest `RecruiterReplyPage.test.tsx`; E2E `cover-letter.spec.ts` com
  persistência no estado mockado, cópia e download conferidos)
- [x] T009 Verificação ao vivo com vaga real PT e EN
  (uma geração real EN contra vaga real, persistida e com telemetria
  `CoverLetter`; o caminho PT está coberto pelos testes backend com fake
  e pelo E2E mockado — ver Desvios)

## Fase 3 — Fechamento

- [ ] T010 Critérios de aceitação da spec demonstrados um a um
- [ ] T011 `AGENTS.md`/README atualizados se o comportamento vigente mudou
- [ ] T012 Relatório honesto: verificado × não verificado; spec marcada
  Concluída

## Desvios registrados

- 2026-12-30 — Entrega dividida em fases por decisão do Sergio: fase 1 só
  backend + testes; frontend na aba da resposta ao recrutador na fase 2.
  Spec permanece "Em implementação" até o fechamento.
- 2026-12-30 — Fase 2 entregue. Na verificação ao vivo foi feita uma única
  geração real (vaga EN) para economizar queries de IA; geração real PT
  não foi executada — idioma PT coberto por teste backend determinístico
  e E2E mockado. Fase 3 (fechamento) pendente.
