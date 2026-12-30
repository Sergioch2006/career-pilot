# SuÃ­te E2E Playwright â€” CareerPilot

Testes de navegador determinÃ­sticos, gerados com IA e revisados, seguindo
as regras do CaseFlow QA Lab (ver `TEST-PLAN.md` na raiz do repo):

- **Plano primeiro:** cobertura e lacunas estÃ£o no `TEST-PLAN.md`.
- **Locators semÃ¢nticos** (`getByRole`/`getByLabel`/texto), asserÃ§Ãµes
  web-first com auto-wait, **zero sleeps** (`waitForTimeout` proibido).
- **API mockada por interceptaÃ§Ã£o de rota** (`fixtures.ts`): toda chamada
  `/api/**` Ã© respondida por estado em memÃ³ria criado por teste. Custo
  US$ 0, nenhuma chamada de IA, nenhum dado real lido ou alterado, e o
  backend nem precisa estar no ar. Chamada sem mock falha o teste.
- **Page Objects leves** (`pages.ts`): sÃ³ navegaÃ§Ã£o repetida; asserÃ§Ãµes
  ficam nos specs.
- **Estabilidade:** suÃ­te verde em execuÃ§Ãµes repetidas; retries desligados
  para flakiness aparecer, nÃ£o se esconder.

## Como rodar

```powershell
cd src/frontend
npm run test:e2e          # suÃ­te determinÃ­stica (sobe Vite prÃ³prio na 5199)
npm run test:e2e:ui       # modo interativo do Playwright
npx playwright install chromium   # sÃ³ na primeira vez / troca de versÃ£o
```

A porta 5199 Ã© dedicada: a suÃ­te nunca reutiliza o Vite de
desenvolvimento (5173), que tem proxy para o backend e os dados reais.

## Cobertura v1

- `smoke.spec.ts` â€” carga, selo de perfil ativo, navegaÃ§Ã£o das 6 abas.
- `jobs.spec.ts` â€” card (match/origem/forÃ§as/gaps), funil persistindo
  apÃ³s reload no estado mockado, painel de telemetria
  (operaÃ§Ã£o/provedor/modelo/custo, badge de fallback).
- `ats.spec.ts` â€” preview com cobertura, omissÃ£o do inventÃ¡rio e
  advisory de evidÃªncia do Kev; download de PDF com nome e confirmaÃ§Ã£o.
- `prep.spec.ts` â€” responder e avaliar na PreparaÃ§Ã£o sem nenhuma escrita
  no perfil (a ponte continua sendo sÃ³ a promoÃ§Ã£o explÃ­cita).
- `real-ai.opt-in.spec.ts` â€” smoke de leitura contra o app real, pulado
  por padrÃ£o; roda sÃ³ com `CAREERPILOT_E2E_REAL_AI=1` e o Vite em 5173.
  NÃ£o dispara IA nem altera dado.

- `ats-checker.spec.ts` - auditoria de PDF (spec 001) com/sem vaga,
  relatorio agrupado por status, heuristica rotulada, erro traduzido
  pelo `code` e interface em ingles; multipart respondido pelo mock.
- `cover-letter.spec.ts` - carta de apresentacao (spec 002) na aba da
  resposta: persistida ao abrir sem gerar, regeracao com badge de
  idioma e termos removidos, edicao, copia e download `.txt`.
