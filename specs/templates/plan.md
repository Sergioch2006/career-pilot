# Plano técnico — Spec NNN [Nome da feature]

- **Spec:** `spec.md` (mesma pasta) — status na data do plano: [...]
- **Criado em:** AAAA-MM-DD

## Constitution check

| Princípio | Como este plano respeita |
|---|---|
| I. Local-first e dados | [...] |
| II. Precisão factual | [...] |
| III. Inventário × recorte | [...] |
| IV. IA/custo | [...] |
| V. Determinístico × IA | [...] |
| VI. Testes CaseFlow | [...] |
| VII. i18n | [...] |
| VIII. Segurança/segredos | [...] |
| IX. Verificação honesta | [...] |
| X. Sergio decide | [...] |

Violação necessária? Registrar aqui, com justificativa e aprovação do Sergio
antes de implementar — ou redesenhar.

## Arquitetura

[Componentes tocados (backend/frontend/testes), fluxo de dados, onde a regra
nova mora e por quê. Diagrama em texto se ajudar.]

## Modelo de dados e migração

- [Entidades/colunas novas ou alteradas; migração EF; compatibilidade com o
  banco atual; backup necessário; idempotência]

## Contratos

- [Endpoints/DTOs/arquivos inbox-outbox: método, rota, payload, erros,
  versionamento. Contrato que outro agente consome fica registrado aqui e no
  lugar vigente (skill/AGENTS.md).]

## IA (quando aplicável)

- **Tarefas afetadas:** [JobFit/ATS/Preparação/...]
- **Roteamento:** [mantém o vigente ou propõe troca — troca exige eval no
  mesmo input + aprovação; registrar resultado do eval aqui]
- **Prompt/fingerprint:** [mudança de prompt/formato exige bump de
  fingerprint para invalidar cache]
- **Guardas determinísticas:** [validações fora do LLM]
- **Custo:** [chamadas novas por uso, estimativa, estratégia de reuso/cache]

## Plano de testes

- **Backend (xUnit):** [casos, fixture, dados]
- **Frontend (Vitest/RTL):** [componentes/helpers, i18n parity]
- **E2E Playwright:** [cenários, API mockada, porta 5199; opt-in real se houver]
- **Eval de IA:** [golden files, critérios, quando rodar]
- **Lacunas aceitas:** [o que fica sem teste e por quê]

## Riscos e alternativas

- [Risco → mitigação; alternativa descartada → motivo]

## Implantação e rollback

- [Ordem de subida, restart necessário, como voltar atrás, o que acontece com
  dados gerados pela versão nova]

## Verificação ao vivo

- [Passo a passo do fluxo real a demonstrar, ambiente
  `ASPNETCORE_ENVIRONMENT=Development`, portas 5050/5173]
