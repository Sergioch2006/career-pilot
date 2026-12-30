# Plano técnico — Spec 002 Carta de apresentação por vaga

- **Spec:** `spec.md` (mesma pasta) — status na data do plano: Em implementação
  (aprovada pelo Sergio em 2026-12-30; constituição v1.0 vigente)
- **Criado em:** 2026-12-30

## Constitution check

Constituição v1.0 aprovada pelo Sergio em 2026-12-30 e vigente; o check
abaixo usa os princípios dela e o `AGENTS.md` (operação vigente).

| Princípio | Como este plano respeita |
|---|---|
| I. Local-first e dados | Carta gravada localmente; única saída é a chamada de IA já aprovada |
| II. Precisão factual | Evidência do inventário + guardas determinísticas (skill sem evidência, inglês honesto) |
| III. Inventário × recorte | Carta é recorte por vaga; inventário não é alterado |
| IV. IA/custo | Mesma rota do JobFit/resposta ao recrutador, sem troca de modelo; telemetria `CoverLetter`; persistida para reuso |
| V. Determinístico × IA | Idioma e guardas determinísticos; IA só redige |
| VI. Testes CaseFlow | xUnit com chat client fake (padrão existente), sem IA real |
| VII. i18n | Carta no idioma da vaga; UI PT-br/EN-us na fase 2 |
| VIII. Segurança/segredos | Sem leitura de config com chaves; sem envio externo |
| IX. Verificação honesta | Suíte backend + relatório do verificado × não verificado |
| X. Sergio decide | Nada é enviado em nome dele; texto editável antes de qualquer uso |

Violação necessária? Nenhuma.

## Arquitetura

- `Services/CoverLetterService.cs`: `ICoverLetterService.GenerateAsync(jobId,
  ct)` seguindo o padrão de `JobFitAnalyzerService.GenerateRecruiterReplyAsync`
  (perfil que analisou a vaga via `ActiveProfileResolver.ResolveAsync(
  job.UserProfileId)`, ProfileQA respondidas, `IChatClient` padrão =
  tarefa `JobFitAndCascade`, JSON de saída, telemetria, merge em
  `FitAnalysisJson`). Serviço separado para não mexer no fluxo vigente da
  resposta ao recrutador.
- Guardas em `CoverLetterGuard` (mesmo arquivo, estático e testável):
  idioma via `AtsLanguageDetector`; remoção de frase com skill técnica da
  stack sem evidência (conceito de `AtsUnevidencedSkillStripper`, presença
  via `AtsCoverageCalculator.HasInventoryEvidence`); correção para variante
  evidenciada (ex.: SAP S/4HANA → SAP HANA); rebaixamento de fluência
  quando a vaga não exige fluente.
- `Controllers/JobsController.cs`: `POST {id}/cover-letter` ao lado de
  `POST {id}/reply`.
- `DTOs/CoverLetterDtos.cs`: resposta da geração.

## Modelo de dados e migração

- Nenhuma migração: `FitAnalysisJson.carta_apresentacao` (string), merge
  preservando as demais chaves (inclusive `resposta_recrutador`). A leitura
  atual da vaga (`GET /api/jobs/{id}` → `fitAnalysis`) já expõe a carta
  para o frontend reabrir sem nova chamada.

## Contratos

`POST /api/jobs/{id}/cover-letter` — sem corpo.

200 OK (JSON camelCase):

```json
{
  "jobId": 42,
  "language": "en",
  "coverLetter": "Dear Hiring Team,\n\n...",
  "removedUnevidencedTerms": ["AKS"],
  "generatedAt": "2026-12-30T14:51:50Z"
}
```

- `language` ∈ `en` | `pt` (regra `AtsLanguageDetector`).
- `coverLetter` é o texto final já com guardas, editável no frontend;
  o mesmo texto fica em `fitAnalysis.carta_apresentacao` da vaga.
- Erros: 404 `{ "error": "Vaga {id} não encontrada." }`; 400 `{ "error":
  "..." }` quando não há perfil resolvível ou a IA devolve texto vazio.

## IA (quando aplicável)

- **Tarefas afetadas:** nenhuma nova; reusa o cliente padrão
  (`JobFitAndCascade`, o mesmo da resposta ao recrutador).
- **Roteamento:** mantido o vigente, sem eval/troca (decisão registrada).
- **Prompt/fingerprint:** prompt novo da carta (JSON
  `{"carta_apresentacao": "..."}`), instruindo evidência-only, idioma
  forçado e nível de inglês honesto; sem cache de fingerprint — regenerar
  é ação explícita do usuário e sobrescreve a carta persistida.
- **Guardas determinísticas:** ver Arquitetura.
- **Custo:** 1 chamada por geração, telemetria `CoverLetter`; reabrir a
  aba lê a carta persistida sem pagar nova chamada.

## Plano de testes

- **Backend (xUnit):** `tests/CareerPilot.Evals/CoverLetterTests.cs` com
  chat client fake capturando o prompt (padrão `StubAtsChatClient`):
  vaga EN/avançado gera carta `en` com fluência rebaixada e skill sem
  evidência removida; vaga PT gera carta `pt`; persistência preserva
  `resposta_recrutador`; telemetria `CoverLetter`; vaga inexistente;
  guardas unitárias (variante evidenciada, frase removida).
- **Frontend (Vitest/RTL):** fase 2, na aba `RecruiterReplyPage.tsx`.
- **E2E Playwright:** fase 2 (API mockada, porta 5199).
- **Eval de IA:** não aplicável (sem troca de modelo); qualidade real só na
  verificação ao vivo com o Sergio.
- **Lacunas aceitas:** redação real do modelo não é testada (fake
  determinístico); guardas cobrem os erros conhecidos.

## Riscos e alternativas

- Modelo inventa fora da stack da vaga (não detectável deterministicamente)
  → prompt evidência-only + texto editável + Sergio revisa antes de usar.
- Remover frase inteira pode deixar carta curta → termos removidos são
  devolvidos e o usuário pode regenerar/editar.
- Alternativa descartada: estender `GenerateRecruiterReplyAsync` — serviço
  separado evita regressão no fluxo vigente.

## Implantação e rollback

- Registrar serviço no `Program.cs`; subir backend com
  `ASPNETCORE_ENVIRONMENT=Development`. Rollback = remover
  serviço/endpoint/DTO; cartas já gravadas em `FitAnalysisJson` são chave
  extra ignorada pelo código antigo.

## Verificação ao vivo

- Fase 1: suíte backend verde. Fase 2: gerar carta de vaga real PT e EN
  na aba da resposta ao recrutador e conferir idioma/evidência com o Sergio.
