# Plano de testes — CareerPilot

Princípios adotados a partir do CaseFlow QA Lab (prática Playwright + MCP
de prática, sessões de 18/12/2026) e aplicados a esta suíte em 27/12/2026.

## Princípios

1. **IA explora e rascunha; o teste que fica é código determinístico e
   revisado**, com asserções explícitas. Nada de "perguntar para a IA se
   passou" em CI — os "evaluation gates" aqui são regressão de pipeline
   com stubs determinísticos, não avaliação de qualidade do LLM. Eval real
   contra modelo é opt-in, com trait separada (backlog Fase 5).
2. **Pirâmide:** regras puras em unitário, contratos e fluxos de serviço em
   testes de API/integração, E2E só para fluxos críticos de usuário. Não
   inventar teste E2E para tela que não existe; cenário sem UI vira teste
   de API.
3. **Asserções fortes e específicas:** assertar o item/campo exato, não
   contagem fraca ("maior que N") nem presença genérica. Asserção positiva
   antes da negativa.
4. **Sem sleep:** nada de `Thread.Sleep`/`Task.Delay`/`waitForTimeout` para
   esperar estado. Esperar pela condição (asserção com retry/auto-waiting
   no E2E; retorno da chamada no backend).
5. **Independência de dados:** cada teste cria seu banco isolado
   (SQLite em memória ou arquivo temporário próprio), sem depender de
   ordem, seed compartilhado ou estado de teste anterior. Paralelismo só
   com isolamento real — aqui o isolamento é por teste, então a suíte pode
   rodar em paralelo.
6. **Schema igual ao de produção:** testes de banco aplicam as EF
   Migrations (`MigrateAsync`), não `EnsureCreated` — senão o teste passa
   num schema que produção nunca teve.
7. **Fixtures/builders compartilhados** (o análogo do Page Object Model
   leve): setup repetido mora num lugar só (`TestDb`, stubs), asserções
   ficam nos testes.
8. **Caminhos infelizes são cidadãos de primeira classe:** transição
   inválida, permissão negada, entrada malformada e erro do provedor têm
   teste, não só o caminho feliz.
9. **Estabilidade comprovada:** suíte verde em 3 execuções seguidas antes
   de considerar uma mudança pronta; flakiness é bug do teste ou do
   isolamento, não "rodar de novo até passar".
10. **Lacunas explícitas:** o que não está coberto fica registrado abaixo,
    com prioridade — não fingir cobertura que não existe.

## Riscos e prioridades

| Prioridade | Risco | Cobertura |
|---|---|---|
| P0 | SSRF via fetch acionado pelo LLM | `PublicUrlGuardTests` |
| P0 | Análise/ATS contra o perfil errado | `ActiveProfileTests`, `GapQuestionsTests` |
| P0 | ATS regenerando (custo) ou cache obsoleto | `AtsResumeCacheTests` |
| P0 | Funil aceita status inválido / perde histórico | `ApiContractTests`, `Phase2ModelTests` |
| P1 | Resposta ao recrutador em formato/idioma errado | `JobFitAnalyzerEvalTests` |
| P1 | Schema de produção diverge do testado | migrations em `TestDb`/`Phase2ModelTests` |
| P1 | Origem da vaga se perde entre import e listagem | `ApiContractTests` |
| P2 | Roteamento de provedor de IA troca silenciosamente | `AiProviderFactoryTests` |

## Convenções da suíte

- xUnit em `tests/CareerPilot.Evals` (nome histórico; são testes de
  regressão/contrato, não eval de LLM).
- Banco por teste via `TestDb.CreateAsync()` (SQLite em memória +
  migrations). Arquivo temporário só quando o teste é sobre o arquivo
  (ex.: migration em banco novo).
- LLM sempre stub determinístico (`IChatClient` falso com payload fixo e
  contagem de chamadas); nenhum teste chama provedor real nem rede.
- Nome do teste diz o comportamento: `Metodo_Cenario_ResultadoEsperado`.

## Lacunas conhecidas (não fingir cobertura)

- **Frontend com testes desde a Fase 5** (Vitest + Testing Library,
  `npm test` em `src/frontend`): lógica pura (`lib/jobs`), paridade i18n
  e componente da página de vagas com API mockada e locators semânticos
  (`getByRole`). E2E de navegador desde 28/12/2026 (seção abaixo), com
  API mockada — nunca contra o banco real do usuário. Ainda sem E2E:
  painel de observabilidade atualizando sem reload após ação de IA.
- Upload/importação de perfil, PDF/DOCX (conteúdo), reanálise em cascata
  e MCP real sem cobertura dedicada.
- Eval real de qualidade do LLM: opt-in contra Magnitude local
  (`CAREERPILOT_EVAL_MAGNITUDE=1`, trait `Category=EvalOptIn`); fora da
  suíte padrão, aparece como ignorado.
- Contrato do outbox travado por golden file
  (`tests/CareerPilot.Evals/Golden/outbox-analyzed.json`).


## E2E de navegador (Playwright, 28/12/2026)

Suíte determinística em `src/frontend/e2e` (`npm run test:e2e`), gerada
com IA e revisada, nas regras do CaseFlow QA Lab: locators semânticos,
asserções web-first com auto-wait, zero sleeps, Page Objects leves só
para navegação repetida, retries desligados.

- **API mockada por interceptação de rota** (`e2e/fixtures.ts`, fixture
  automática): toda chamada `/api/**` é respondida por estado em memória
  criado por teste — custo US$ 0, nenhuma IA disparada, nenhum dado real
  lido/alterado, backend não precisa estar no ar. Chamada sem mock falha
  o teste. Porta dedicada 5199; nunca reutiliza o Vite de dev (5173).
- **Cobertura v1:** smoke (carga, selo de perfil ativo, 6 abas); card da
  vaga (match/origem/forças/gaps); funil persistindo após reload no
  estado mockado; telemetria (operação/provedor/modelo/custo, fallback);
  preview ATS com cobertura, omissão do inventário e advisory do Kev;
  download de PDF; Preparação respondendo/avaliando sem escrita no
  perfil. Detalhes em `src/frontend/e2e/README.md`.
- **Cobertura fase 2 (30/12/2026, specs 001/002):** ATS Checker —
  upload multipart mockado com/sem vaga, relatório agrupado por status
  com heurística rotulada e keyword ausente, erro traduzido pelo `code`
  estável e UI em inglês; carta de apresentação — persistida ao abrir
  sem gerar, regeração com badge de idioma e termos removidos pelas
  guardas, edição, cópia e download `.txt`, reabertura sem nova chamada.
  Geração real de carta e auditoria de PDF real ficam na verificação ao
  vivo, fora da suíte determinística.
- **Opt-in real:** `real-ai.opt-in.spec.ts` é smoke de leitura contra o
  app real, pulado por padrão (`CAREERPILOT_E2E_REAL_AI=1`); não dispara
  IA nem altera dado. Eval de qualidade de modelo segue fora daqui.
