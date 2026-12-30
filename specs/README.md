# Spec-Driven Development (SDD) — CareerPilot

> Status: vigente — estrutura aprovada pelo Sergio em 2026-12-30.
> Este diretório é a fonte da verdade do trabalho de produto neste
> repositório, sob a hierarquia de fontes abaixo.

## Por que SDD aqui

O CareerPilot é desenvolvido com vários agentes (Muse, Claude Code, Codex,
Copilot). Sem uma spec escrita, cada agente trabalha de memória ou do README —
e memória envelhece. Com SDD, a spec é o contrato: o que foi decidido, por
quê, e como se prova que ficou pronto. Qualquer agente lê o mesmo contrato.

## Hierarquia de fontes

1. Instruções de segurança/sistema do agente e limites permanentes do Sergio
   (ex.: nunca enviar e-mail ou candidatura em nome dele).
2. Instrução direta do Sergio na conversa — se contradisser a spec, é
   proposta de emenda à spec: sinalizar o conflito, não violar nenhum dos dois
   em silêncio.
3. `specs/constitution.md` (princípios) e a spec da feature
   (`spec.md`/`plan.md`/`tasks.md`).
4. `AGENTS.md` — regras operacionais vigentes (roteamento de IA, regras do
   ATS, GPU, E2E). Detalhe volátil fica lá até ser migrado feature a feature;
   conflito spec × `AGENTS.md` é sinalizado ao Sergio, nunca resolvido
   silenciosamente.
5. `README.md` e memória do agente — referência, nunca fonte da verdade.
   Afirmação sobre o app se verifica no código e ao vivo.

## Estrutura

```
specs/
  README.md            este arquivo: fluxo e regras do SDD
  constitution.md      princípios duráveis do projeto
  templates/
    spec.md            template de especificação de feature (o quê / por quê)
    plan.md            template de plano técnico (como)
    tasks.md           template de tarefas executáveis
  NNN-nome-da-feature/
    spec.md            especificação aprovada da feature
    plan.md            plano técnico aprovado
    tasks.md           tarefas, com status atualizado durante a execução
```

- `NNN` é sequencial com três dígitos (`001-`, `002-`, ...), nunca reutilizado.
- Feature pequena e óbvia (bugfix localizado, ajuste de texto) não precisa de
  spec nova: basta registrar no commit/PR. Mudança de comportamento, de
  contrato de API, de modelo de dados, de prompt/roteamento de IA ou de regra
  de negócio precisa.

## Fluxo

1. **Specify** — copiar `templates/spec.md` para `NNN-feature/spec.md` e
   preencher: problema, comportamento esperado, critérios de aceitação
   testáveis, fora de escopo, dúvidas marcadas como `[NEEDS CLARIFICATION]`.
   Nenhuma dúvida aberta pode ir para a implementação.
2. **Clarify** — Sergio resolve as dúvidas; decisões entram na spec, não só
   na conversa.
3. **Plan** — copiar `templates/plan.md`: arquitetura, dados/migração,
   contratos, impacto em IA (roteamento, custo, eval), guardas
   determinísticas, plano de testes. O plano começa com o *constitution
   check*: cada princípio aplicável e como o plano o respeita.
4. **Tasks** — copiar `templates/tasks.md`: tarefas pequenas, ordenadas por
   dependência, teste antes ou junto da implementação, checkpoints de
   verificação.
5. **Implement** — executar as tarefas na ordem; atualizar o status em
   `tasks.md` conforme avança. Desvio do plano exige atualizar `plan.md`
   (e `spec.md`, se o comportamento mudar) antes ou junto do código — nunca
   deixar a spec descrevendo um sistema que não existe.
6. **Verify** — critérios de aceitação demonstrados (testes verdes +
   verificação ao vivo quando aplicável), relatório honesto do que foi e do
   que não foi verificado. Só então a feature é marcada como concluída.

## Regras para agentes

- Antes de qualquer mudança: ler `AGENTS.md`, `specs/constitution.md` e a
  spec/plan/tasks da feature. Implementar só o que a spec cobre; ideia nova
  vira proposta ou spec nova, não código silencioso.
- Conflito spec × código: a spec manda no comportamento desejado, mas o
  conflito é reportado — pode ser a spec que está errada.
- Precisão factual sobre a carreira do Sergio é princípio constitucional:
  spec nenhuma autoriza inventar experiência, skill ou resultado.
- Troca de modelo/roteamento de IA exige eval comparativo no mesmo input e
  aprovação do Sergio (ver `AGENTS.md`, "Roteamento de IA").
- Nada de commit/push sem revisão do Sergio, salvo ordem expressa dele.
- Se o agente não consegue ler os arquivos atuais do repo (ex.: PC
  desligado), ele diz que a spec está não verificada em vez de implementar
  de memória.

## Status de uma spec

`Rascunho` → `Aprovada` (Sergio) → `Em implementação` → `Concluída` →
`Substituída por NNN` (quando uma spec nova a aposenta; a antiga fica no repo
como histórico, marcada).
