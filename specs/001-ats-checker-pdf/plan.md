# Plano técnico — Spec 001 ATS Checker: auditoria de PDF externo

- **Spec:** `spec.md` (mesma pasta) — status na data do plano: Em implementação
  (aprovada pelo Sergio em 2026-12-30; constituição v1.0 vigente)
- **Criado em:** 2026-12-30

## Constitution check

Constituição v1.0 aprovada pelo Sergio em 2026-12-30 e vigente; o check
abaixo usa os princípios dela e o `AGENTS.md` (operação vigente).

| Princípio | Como este plano respeita |
|---|---|
| I. Local-first e dados | PDF auditado em memória, nunca persistido nem enviado para fora |
| II. Precisão factual | Heurísticas rotuladas (`heuristic: true`); evidência contável, sem afirmação sem base |
| III. Inventário × recorte | Não toca perfil/inventário/ATS gerado; audita arquivo externo |
| IV. IA/custo | Nenhuma chamada de IA; roteamento intocado |
| V. Determinístico × IA | Auditoria 100% determinística com testes; sem LLM |
| VI. Testes CaseFlow | xUnit determinístico, PDF sintético gerado no teste, caminhos infelizes |
| VII. i18n | Códigos neutros no backend; PT-br/EN-us no frontend (fase 2) |
| VIII. Segurança/segredos | Entrada não confiável: magic bytes, limite de tamanho/páginas, sem log de conteúdo |
| IX. Verificação honesta | Suíte backend + relatório do verificado × não verificado (frontend pendente) |
| X. Sergio decide | Nada é enviado/aplicado; sem commit/push sem ordem dele |

Violação necessária? Nenhuma.

## Arquitetura

- `Services/AtsCheckerService.cs`: `IAtsCheckerService.AuditAsync(byte[] pdf,
  int? jobId, ct)` resolve a vaga (se houver) e delega ao núcleo puro
  `AtsPdfAuditor.Audit(byte[], keywords?)`, testável sem banco.
- `Controllers/AtsCheckerController.cs`: multipart, limites de tamanho,
  mapeia validações para 400/404 com `{ error, code }`.
- `DTOs/AtsCheckerDtos.cs`: relatório/check/resumo de keywords.
- Reuso: PdfPig (leitura, já referenciado), `AtsCoverageCalculator`
  (extração de keywords da stack + semântica de presença),
  `ProfileQaSelector.Normalize`, equivalentes PT↔EN de `AtsLanguage.cs`.
- Layout (colunas/tabelas/ícones/cabeçalho-rodapé): heurísticas sobre
  palavras/letras/imagens do PdfPig (posições, fontes), rotuladas.

## Modelo de dados e migração

- Nenhum. Sem tabela, sem coluna, sem arquivo gravado.

## Contratos

`POST /api/ats-checker` — `multipart/form-data`:

- `file` (obrigatório): PDF ≤ 10 MB (10.485.760 bytes).
- `jobId` (opcional, inteiro): vaga para o check `keywords`.

200 OK (JSON camelCase):

```json
{
  "score": 82,
  "pageCount": 2,
  "wordCount": 913,
  "fileSizeBytes": 184320,
  "jobId": 42,
  "keywords": { "total": 12, "present": 9, "missing": ["Kafka"] },
  "checks": [
    { "code": "extractable_text", "status": "pass", "heuristic": false,
      "evidence": { "words": 913, "characters": 6120, "pagesWithText": 2 },
      "items": [] }
  ],
  "generatedAt": "2026-12-30T14:51:50Z"
}
```

- `keywords` é `null` sem `jobId` (e o check `keywords` não aparece).
- `status` ∈ `pass` | `warn` | `fail`; `evidence` é mapa código→contagem;
  `items` tem teto de 30 entradas.
- Erros: 400 `{ "error": "...", "code": "file_required" | "file_too_large" |
  "not_a_pdf" | "invalid_pdf" }`; 404 `{ "error": "...", "code":
  "job_not_found" }`.

Códigos de check (ordem fixa): `extractable_text`, `contact_email`,
`contact_phone`, `contact_link`, `section_headings`, `page_count`,
`word_count`, `file_size`, `action_verbs`, `quantification`, `cliches`,
`word_repetition`, `personal_data`, `date_consistency`, `layout_columns`,
`layout_tables`, `layout_icons_images`, `fonts`, `headers_footers`,
`keywords` (só com vaga).

## IA (quando aplicável)

- **Tarefas afetadas:** nenhuma. **Roteamento:** intocado. **Custo:** zero.

## Plano de testes

- **Backend (xUnit):** `tests/CareerPilot.Evals/AtsCheckerTests.cs` com PDF
  sintético mínimo gerado no próprio teste (sem fixture binária, sem IA):
  currículo bom (checks principais `pass`, score alto), PDF sem texto,
  dados pessoais/clichês/repetição, keywords ausentes vs. vaga, colunas e
  cabeçalho repetido (heurísticas), fonte não padrão, validações
  (magic bytes/tamanho/corrompido), serviço com `jobId` inexistente.
- **Frontend (Vitest/RTL):** fase 2.
- **E2E Playwright:** fase 2 (API mockada, porta 5199).
- **Lacunas aceitas:** heurísticas de layout validadas em PDF sintético;
  PDFs reais de ferramentas diversas só na verificação ao vivo da fase 2.

## Riscos e alternativas

- Heurística de coluna/tabela com falso positivo → status máximo `warn`,
  rótulo `heuristic: true`, evidência contável para o usuário julgar.
- PdfPig em PDF patológico → tetos de tamanho/páginas/palavras e exceção
  tratada como `invalid_pdf`.
- Alternativa descartada: LLM para "avaliar" o currículo — custo, não
  determinístico e desnecessário para regra verificável.

## Implantação e rollback

- Backend: registrar serviço no `Program.cs` e subir com
  `ASPNETCORE_ENVIRONMENT=Development` (127.0.0.1:5050). Rollback = remover
  controller/serviço/DTOs; nenhum dado gerado para desfazer.

## Verificação ao vivo

- Fase 1: suíte backend verde. Fase 2: subir backend+frontend, enviar um
  PDF real (ex.: ATS gerado pelo próprio app) e conferir o relatório em
  PT-br/EN-us.
