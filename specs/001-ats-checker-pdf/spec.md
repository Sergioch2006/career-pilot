# Spec 001 — ATS Checker: auditoria de PDF externo

- **Status:** Em implementação
- **Criada em:** 2026-12-30
- **Aprovada por:** Sergio em 2026-12-30 (feature aprovada; constituição
  `specs/constitution.md` v1.0 aprovada pelo Sergio em 2026-12-30 e
  vigente, com o `AGENTS.md` como operação vigente)
- **Relacionada a:** `AGENTS.md` (Currículo ATS, i18n), `specs/constitution.md`
  (I, V, VII, VIII), spec 002 (carta de apresentação)

## Problema

O CareerPilot gera o recorte ATS de cada vaga, mas não audita um PDF de
currículo já existente (gerado fora, editado à mão ou recebido de outra
ferramenta). Problemas clássicos de triagem automatizada — texto não
extraível (PDF-imagem), colunas/tabelas, ícones, fonte exótica, ausência de
contato, clichês, falta de quantificação, dados pessoais desnecessários,
keywords da vaga ausentes — só aparecem como rejeição silenciosa.

## Objetivo

Auditoria determinística (sem LLM, custo de IA zero) de um PDF enviado pelo
usuário, com relatório de checks `pass`/`warn`/`fail`, evidência contável e
score 0–100; opcionalmente comparando keywords com uma vaga cadastrada.
Fase 1 (esta entrega): backend + testes. Fase 2: frontend (upload + relatório
i18n PT-br/EN-us).

## Fora de escopo

- Qualquer chamada de IA/LLM na auditoria; julgamento semântico de qualidade.
- Persistir o PDF enviado, o texto extraído ou dados pessoais nele contidos.
- Editar/corrigir o PDF; gerar currículo (isso é o ATS existente).
- DOCX ou outros formatos (só PDF nesta spec).
- Frontend (fase 2, spec própria de tarefas nesta mesma pasta).

## Comportamento esperado

### Cenário 1 — Auditoria sem vaga

- **Dado** um PDF de currículo válido (≤ 10 MB)
- **Quando** o usuário envia o arquivo para auditoria
- **Então** recebe score, contagens (páginas, palavras, tamanho) e a lista
  de checks determinísticos com status e evidência; nada é gravado em disco
  ou banco.

### Cenário 2 — Auditoria comparada a uma vaga

- **Dado** um PDF válido e o `jobId` de uma vaga com requisitos extraídos
- **Quando** o usuário envia arquivo + `jobId`
- **Então** o relatório inclui o check `keywords` (presentes/total/ausentes)
  usando a mesma semântica de presença da cobertura ATS vigente
  (`AtsCoverage`: termo exato, equivalente PT↔EN ou todos os tokens).

### Cenário 3 — Entrada inválida (caminho infeliz)

- **Dado** arquivo ausente, acima de 10 MB, sem magic bytes `%PDF-`, PDF
  corrompido/ilegível ou `jobId` inexistente
- **Quando** o usuário envia
- **Então** a API responde 400 (ou 404 para a vaga) com `{ error, code }`
  estável para o frontend traduzir; nenhum dado parcial é persistido e
  nenhuma exceção crua vaza.

### Cenário 4 — PDF-imagem (texto não extraível)

- **Dado** um PDF sem camada de texto (scan/foto)
- **Quando** auditado
- **Então** `extractable_text` falha e os checks dependentes de texto
  refletem a ausência (contagens zeradas), sem erro 500.

## Requisitos funcionais

- **RF-01:** `POST /api/ats-checker` (multipart: `file` obrigatório,
  `jobId` opcional) retorna o relatório da auditoria.
- **RF-02:** Checks determinísticos, códigos neutros PT/EN (frontend traduz):
  `extractable_text`, `contact_email`, `contact_phone`, `contact_link`,
  `section_headings`, `page_count`, `word_count`, `file_size`,
  `action_verbs`, `quantification`, `cliches`, `word_repetition`,
  `personal_data`, `date_consistency`, `layout_columns`, `layout_tables`,
  `layout_icons_images`, `fonts`, `headers_footers` e, com vaga,
  `keywords`.
- **RF-03:** Cada check traz `status` (`pass`/`warn`/`fail`), `heuristic`
  (true quando é inferência de layout, rotulada honestamente), `evidence`
  (contagens) e `items` (termos/ausências, com teto; nunca valores de dados
  pessoais — só categorias).
- **RF-04:** Score 0–100 = média dos checks presentes (pass=1, warn=0,5,
  fail=0), arredondado.
- **RF-05:** Validação de entrada não confiável: magic bytes `%PDF-`,
  limite de 10 MB, limite de páginas auditadas; parse via PdfPig (já
  referenciado para leitura) em memória.
- **RF-06:** Verbos de ação e clichês cobrem PT e EN; repetição considera
  palavras de conteúdo; quantificação conta números/percentuais/moedas.
- **RF-07:** `personal_data` sinaliza categorias (estado civil,
  nacionalidade, data de nascimento, CPF/RG) sem devolver os valores.
- **RF-08:** `date_consistency` detecta intervalos invertidos, datas
  futuras implausíveis, mistura excessiva de formatos e ausência de datas.

## Requisitos não funcionais

- **Dados/privacidade:** PDF e texto extraído vivem só em memória durante a
  requisição; nada é persistido nem enviado para fora; log sem conteúdo.
- **IA/custo:** nenhuma chamada de IA; custo zero.
- **Performance:** auditoria síncrona de PDF ≤ 10 MB em segundos; tetos de
  páginas/palavras analisadas protegem contra PDF patológico.
- **i18n:** backend devolve códigos neutros; textos PT-br/EN-us são do
  frontend (fase 2) via `react-i18next`.
- **Acessibilidade:** fase 2 (frontend).

## Precisão factual (quando gera texto sobre o Sergio)

- Não gera texto sobre o Sergio; heurísticas de layout são rotuladas como
  heurísticas (`heuristic: true`), nunca afirmadas como fato.

## Critérios de aceitação

- [ ] Endpoint responde o contrato do `plan.md` para PDF válido, com e sem
  `jobId` (teste automatizado).
- [ ] Entradas inválidas retornam 400/404 com `code` estável (teste).
- [ ] PDF sem texto falha em `extractable_text` sem erro 500 (teste).
- [ ] Nenhum arquivo/banco é gravado pela auditoria (revisão de código +
  teste de serviço sem dependência de escrita).
- [ ] Suíte backend verde; frontend/i18n ficam para a fase 2 (lacuna
  registrada, não escondida).

## Dúvidas abertas

- Nenhuma. (Sem `[NEEDS CLARIFICATION]` aberto — decisão do Sergio em
  2026-12-30 de implementar backend primeiro, frontend depois.)

## Decisões registradas

- 2026-12-30 — Sergio aprovou a feature e a ordem backend → frontend.
  Constituição v1.0 aprovada e vigente desde 2026-12-30 (aprovada durante
  esta entrega; specs atualizadas em consequência).
- 2026-12-30 — Auditoria 100% determinística, sem LLM: regra conhecida e
  verificável vira código com teste (princípio V da constituição).
- 2026-12-30 — PDF enviado nunca é persistido (privacidade/local-first).
- 2026-12-30 — Códigos de check neutros de idioma; tradução é do frontend.
