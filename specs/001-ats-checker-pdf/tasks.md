# Tarefas — Spec 001 ATS Checker: auditoria de PDF externo

- **Spec/Plano:** `spec.md` + `plan.md` (mesma pasta), aprovados em 2026-12-30
  (Sergio; constituição v1.0 vigente, `AGENTS.md` operação vigente)
- **Legenda:** `[ ]` pendente · `[x]` concluída · `[P]` pode rodar em paralelo
  com as vizinhas marcadas · teste antes ou junto da implementação

## Fase 1 — Backend (esta entrega)

- [x] T001 Spec/plan/tasks criados a partir dos templates, sem
  `[NEEDS CLARIFICATION]` aberto
- [x] T002 DTOs do relatório (`DTOs/AtsCheckerDtos.cs`) e contrato no plan.md
- [x] T003 Núcleo determinístico `AtsPdfAuditor` (PdfPig: texto, palavras,
  fontes, imagens, layout heurístico) + validações (magic bytes, tamanho)
- [x] T004 Checks de conteúdo PT/EN (contato, seções, verbos, quantificação,
  clichês, repetição, dados pessoais, datas) e `keywords` vs. vaga
  reusando `AtsCoverageCalculator`
- [x] T005 Serviço + controller multipart (`POST /api/ats-checker`) +
  registro no `Program.cs`; PDF nunca persistido
- [x] T006 Testes xUnit determinísticos com PDF sintético
  (`tests/CareerPilot.Evals/AtsCheckerTests.cs`), incluindo caminhos
  infelizes; suíte backend verde

**Checkpoint:** endpoint auditando PDF válido/inválido com contrato estável
para o frontend consumir.

## Fase 2 — Frontend (entregue em 2026-12-30)

- [x] T007 Tela/aba de upload + relatório com `react-i18next` (PT-br/EN-us),
  seletor opcional de vaga, estados de erro por `code`
  (aba "Auditar PDF", `AtsCheckerPage.tsx`: drag-and-drop + seletor de
  arquivo, relatório agrupado por status, heurística rotulada, evidência/
  itens, keywords ausentes, aviso de não persistência)
- [x] T008 Testes frontend + paridade i18n; E2E Playwright com API mockada
  (porta 5199)
  (Vitest `AtsCheckerPage.test.tsx` incl. erro por `code` e render EN;
  E2E `ats-checker.spec.ts` com/sem vaga, erro traduzido e UI em inglês)
- [x] T009 Verificação ao vivo com PDF real nos dois idiomas
  (PDF real em inglês auditado contra vaga real e sem vaga no backend
  Development; UI PT-br/EN-us coberta por Vitest + E2E)

## Fase 3 — Fechamento

- [ ] T010 Critérios de aceitação da spec demonstrados um a um
- [ ] T011 `AGENTS.md`/README atualizados se o comportamento vigente mudou
- [ ] T012 Relatório honesto: verificado × não verificado; spec marcada
  Concluída

## Desvios registrados

- 2026-12-30 — Entrega dividida em fases por decisão do Sergio: fase 1 só
  backend + testes; frontend/i18n/E2E na fase 2. Spec permanece
  "Em implementação" até o fechamento.
- 2026-12-30 — Fase 2 entregue: aba própria "Auditar PDF" ao lado de
  "Vagas & ATS" (não dentro dela), para a auditoria de PDF externo não se
  confundir com a geração do ATS. Fase 3 (fechamento) pendente.
