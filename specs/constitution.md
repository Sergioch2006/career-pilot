# Constituição do CareerPilot

> Versão 1.0 — aprovada pelo Sergio em 2026-12-30, vigente.
> Princípios duráveis extraídos do `AGENTS.md` vigente (2026-12-28/29).
> Detalhe operacional volátil (IDs de modelo, orçamentos, fingerprints)
> continua no `AGENTS.md`; aqui ficam as regras que não mudam a cada ajuste.

## I. Local-first e dados do usuário

O CareerPilot é 100% local-first: backend .NET 10, frontend React/Vite,
SQLite local. Dados pessoais (perfil, currículos, vagas, telemetria) ficam na
máquina do Sergio. Nenhuma feature envia perfil, currículo ou dados pessoais
a serviço externo além das chamadas de IA já aprovadas no roteamento vigente;
fonte externa nova (MCP, API, busca) entra somente com aprovação expressa,
com escopo mínimo declarado na spec (ex.: Sólides — só termos de busca,
nunca perfil/currículo).

## II. Precisão factual estrita

Nunca inventar nem exagerar experiência, skill, certificação ou resultado do
Sergio — e nunca subestimar o que ele fez. Skill sem evidência no inventário
não entra no ATS; lacuna não confirmada é tratada como não confirmada, não
como fraqueza estabelecida; estudo é apresentado como estudo, nunca como
produção. Toda afirmação gerada por IA sobre a carreira dele precisa de
evidência rastreável no inventário-mestre, com guardas determinísticas onde
o erro é conhecido (injeção de keyword evidenciada, remoção de skill
inventada, título profissional nunca é o título da vaga, idioma e nível de
inglês conforme a vaga sem inflar fluência).

## III. Inventário-mestre × recorte ATS

O perfil é um inventário deliberadamente abrangente de tudo que é verdadeiro
na carreira do Sergio; o currículo enviado é o recorte ATS de cada vaga.
Nunca encolher o inventário para caber no recorte, e nunca economizar
conteúdo/keywords do ATS — economiza-se query de IA. O módulo de Preparação
é isolado: nada dele altera perfil, currículo-base ou ATS automaticamente; a
única ponte é a promoção explícita aprovada pelo Sergio.

## IV. IA agnóstica, roteamento aprovado, custo visível

IA passa por `Microsoft.Extensions.AI` (`IChatClient`), trocável por
configuração. O roteamento vigente por tarefa está no `AGENTS.md` e não muda
sem aprovação do Sergio; troca de modelo exige eval comparativo no mesmo
input (cobertura determinística, fidelidade ao inventário, completude,
custo, latência) antes de plugar. Toda chamada registra telemetria
(operação, provider, modelo, tokens, latência, custo estimado, fallback).
Resultado já gerado é reutilizado em vez de pagar nova chamada quando o
conteúdo não mudou. Modelo local parado num momento não significa remover
seu roteamento. Não afirmar capacidade que o código não tem (ex.: embeddings/
vector store não existem hoje).

## V. Determinístico onde dá, IA onde precisa

Regra conhecida e verificável vira código determinístico com teste, não
prompt: detecção de idioma, guardas de título/nível, cobertura de keywords,
políticas de decisão com faixa de fallback. IA entra para julgamento e
geração; decisão local tipada (Kev) é advisory, nunca bloqueia nem rejeita
sozinha, e mentoria técnica nunca conta como liderança. GPU local é recurso
sequencial exclusivo: Kev e Magnitude nunca residentes ao mesmo tempo, e o
orquestrador só para o que ele mesmo iniciou — nunca mata processo manual
do Sergio.

## VI. Testes determinísticos (CaseFlow QA Lab)

Plano de testes escrito antes do código de teste (`TEST-PLAN.md` e o
`plan.md` da feature). Testes determinísticos e revisados, asserções fortes
e específicas, locators semânticos e asserções web-first no E2E, zero
sleeps, independência de dados, caminhos infelizes cobertos, estabilidade em
execuções repetidas, lacunas registradas explicitamente. E2E roda com API
100% mockada em porta dedicada, custo zero e nenhum dado real; caminho com
IA real só em teste opt-in pulado por padrão.

## VII. Internacionalização

Todo texto visível no frontend usa `react-i18next` (nunca texto fixo no
código), com paridade PT-br/EN-us verificada. Documento gerado acompanha o
idioma da vaga conforme as regras vigentes do ATS.

## VIII. Segurança e segredos

Chaves e configuração sensível nunca aparecem em log, relatório, spec ou
commit. Arquivo de configuração com chaves só é lido/editado no campo
autorizado, com backup antes de trocar roteamento. Ferramenta externa de
fetch/browser não é oferecida ao LLM sem endurecimento e aprovação. Entrada
externa (vaga, PDF, JSON de inbox) é tratada como não confiável: validação,
idempotência e quarentena por item onde aplicável.

## IX. Verificação honesta

Afirmação sobre o app se verifica no código-fonte e ao vivo, não no README
nem de memória. Antes de concluir uma mudança: suítes backend/frontend
verdes, verificação ao vivo do fluxo real quando aplicável, e relatório
honesto do que foi e do que não foi verificado. Backend/frontend rodam
localmente com `ASPNETCORE_ENVIRONMENT=Development` nas portas vigentes
(5050/5173), conforme o `AGENTS.md`.

## X. Sergio decide

O Sergio aplica, envia e aprova: nenhum agente envia e-mail, candidatura ou
mensagem em nome dele, nem faz commit/push, sem ordem expressa. Exceção a
regra vigente é decisão dele, registrada na spec — agente não abre exceção
por conta própria. Emenda a esta constituição exige aprovação dele e bump
de versão com registro do que mudou e por quê.

## Governança

- Esta constituição prevalece sobre `plan.md`/`tasks.md` de qualquer feature;
  plano que a viola precisa de emenda aprovada ou de redesenho.
- `AGENTS.md` detalha a operação vigente sob estes princípios; em conflito,
  sinalizar ao Sergio em vez de escolher em silêncio.
- Revisão: quando uma regra do `AGENTS.md` se mostrar durável, ela sobe para
  cá; quando um princípio aqui ficar obsoleto, emenda com versão nova.
