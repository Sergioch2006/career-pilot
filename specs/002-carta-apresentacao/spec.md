# Spec 002 — Carta de apresentação por vaga

- **Status:** Em implementação
- **Criada em:** 2026-12-30
- **Aprovada por:** Sergio em 2026-12-30 (feature aprovada; constituição
  `specs/constitution.md` v1.0 aprovada pelo Sergio em 2026-12-30 e
  vigente, com o `AGENTS.md` como operação vigente)
- **Relacionada a:** `AGENTS.md` (idioma do ATS, precisão factual,
  roteamento de IA), `specs/constitution.md` (II, IV, V, VII, X),
  spec 001 (ATS Checker), aba existente `RecruiterReplyPage.tsx`

## Problema

Algumas candidaturas pedem carta de apresentação (cover letter) além do
currículo. Hoje o CareerPilot gera análise, ATS e resposta ao recrutador,
mas não a carta; escrever uma por vaga à mão repete o trabalho de recorte
(evidência do inventário × requisitos) e arrisca os erros conhecidos:
skill inventada copiada da vaga, nível de inglês inflado, idioma errado.

## Objetivo

Gerar, por vaga, uma carta de apresentação editável a partir somente da
evidência do perfil que analisou a vaga, no idioma da vaga (mesma regra
determinística do ATS), persistida junto à análise para reuso sem nova
chamada. Fase 1 (esta entrega): backend + testes. Fase 2: frontend na
mesma aba da resposta ao recrutador (`RecruiterReplyPage.tsx`), i18n
PT-br/EN-us.

## Fora de escopo

- Enviar a carta para qualquer lugar (e-mail, plataforma, recrutador) —
  quem envia é o Sergio.
- Alterar roteamento/modelo de IA vigente ou criar tarefa nova de IA.
- Edição assistida/regeração parcial, múltiplas versões/histórico.
- Frontend (fase 2).

## Comportamento esperado

### Cenário 1 — Gerar carta de uma vaga analisada

- **Dado** uma vaga com perfil vinculado (o que a analisou)
- **Quando** o usuário pede a carta
- **Então** recebe texto editável no idioma da vaga, gerado só com
  evidência do perfil/ProfileQA, persistido em
  `FitAnalysisJson.carta_apresentacao` (preservando `resposta_recrutador`
  e demais chaves), com telemetria na operação `CoverLetter`.

### Cenário 2 — Guardas determinísticas sobre a saída do modelo

- **Dado** o modelo incluindo skill técnica da vaga sem evidência no
  inventário, ou afirmando fluência quando a vaga exige só avançado
- **Quando** a carta é montada
- **Então** a frase com a skill sem evidência é removida (ou corrigida
  para a variante evidenciada) e a fluência é rebaixada para avançado;
  os termos removidos são devolvidos para transparência.

### Cenário 3 — Vaga/perfil ausente (caminho infeliz)

- **Dado** `jobId` inexistente ou vaga sem perfil resolvível
- **Quando** o usuário pede a carta
- **Então** a API responde 404/400 com `{ error }`, sem chamada de IA
  desnecessária e sem persistir nada.

## Requisitos funcionais

- **RF-01:** `POST /api/jobs/{id}/cover-letter` gera e retorna a carta
  (texto editável, idioma, termos removidos pelas guardas).
- **RF-02:** Mesma rota de IA da resposta ao recrutador/JobFit (cliente
  `IChatClient` padrão, tarefa `JobFitAndCascade`); roteamento intocado;
  telemetria com operação `CoverLetter` (sucesso e falha).
- **RF-03:** Idioma pela regra vigente do ATS (`AtsLanguageDetector`:
  vaga em inglês ou exigindo inglês fluente/avançado → inglês; senão
  português), decidido deterministicamente, não pelo modelo.
- **RF-04:** Evidência somente do perfil que analisou a vaga
  (`job.UserProfileId`) + ProfileQA respondidas dele.
- **RF-05:** Guardas determinísticas: remoção de skill técnica sem
  evidência (mesmo conceito de `AtsUnevidencedSkillStripper`), correção
  para variante evidenciada quando houver, nível de inglês honesto
  (fluência só quando a vaga exige fluente).
- **RF-06:** Persistência por merge em `FitAnalysisJson` na chave
  `carta_apresentacao`, como `resposta_recrutador`; regenerar sobrescreve
  a carta e preserva o restante da análise.
- **RF-07:** Nenhum envio externo; a carta é só texto retornado/gravado
  localmente.

## Requisitos não funcionais

- **Dados/privacidade:** perfil/vaga locais; única saída é a chamada de IA
  já aprovada no roteamento vigente, com o mesmo escopo da resposta ao
  recrutador.
- **IA/custo:** uma chamada por geração pedida pelo usuário (mesma tarefa
  do JobFit); carta persistida é reutilizável sem nova chamada.
- **Performance:** síncrona, como a resposta ao recrutador.
- **i18n:** carta no idioma da vaga; textos de UI PT-br/EN-us na fase 2.
- **Acessibilidade:** fase 2 (frontend).

## Precisão factual (quando gera texto sobre o Sergio)

- Só afirma experiência/skill/resultado com evidência no inventário
  (perfil + ProfileQA); skill da vaga sem evidência não entra (guarda
  determinística remove a frase).
- Inglês: avançado é o nível comprovado; fluência só afirmada quando a
  vaga exige fluente (regra vigente do ATS, 2026-12-29).
- Estudo nunca vira produção; título profissional nunca é o cargo da vaga.

## Critérios de aceitação

- [ ] Endpoint gera, persiste e retorna a carta no idioma da vaga (teste
  com chat client fake, sem IA real).
- [ ] Guardas removem skill sem evidência e rebaixam fluência indevida
  (teste).
- [ ] `resposta_recrutador` e demais chaves da análise são preservadas
  (teste).
- [ ] Telemetria registra operação `CoverLetter` (teste).
- [ ] Suíte backend verde; frontend/i18n/E2E na fase 2 (lacuna registrada).

## Dúvidas abertas

- Nenhuma. (Sem `[NEEDS CLARIFICATION]` aberto — decisão do Sergio em
  2026-12-30: backend primeiro, frontend depois na aba da resposta ao
  recrutador.)

## Decisões registradas

- 2026-12-30 — Sergio aprovou a feature, a ordem backend → frontend e o
  lugar no frontend: mesma aba da resposta ao recrutador
  (`RecruiterReplyPage.tsx`).
- 2026-12-30 — Reusar a rota de IA do JobFit/resposta ao recrutador sem
  alterar roteamento; telemetria própria (`CoverLetter`) para custo visível.
- 2026-12-30 — Persistir em `FitAnalysisJson.carta_apresentacao` (merge,
  como `resposta_recrutador`), sem migração de banco.
- 2026-12-30 — Constituição v1.0 aprovada e vigente desde 2026-12-30 (aprovada durante
  esta entrega; specs atualizadas em consequência).
