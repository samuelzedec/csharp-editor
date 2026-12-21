---
name: adr
description: >
  Use esta skill quando uma decisão de arquitetura, tecnologia ou pacote for tomada, alterada ou
  revertida — inclusive quando algo da spec não funcionar como descrito e o usuário aprovar uma
  alternativa. Triggers: "registra essa decisão", "cria um ADR", troca de biblioteca, mudança de
  protocolo, mudança de estrutura de projetos.
---

# ADR (Architecture Decision Record)

## Quando criar

- Escolha ou troca de biblioteca/framework relevante
- Mudança de protocolo, de processos ou de estrutura de projetos
- Desvio aprovado em relação a uma spec
- Reversão de ADR existente (o antigo vira `Substituída por ADR-XXXX`, nunca é apagado)

Não criar ADR para detalhes de implementação reversíveis em minutos.

## Como

1. Copiar `docs/adr/0000-template.md` para `docs/adr/NNNN-titulo-em-kebab-case.md`, com o próximo
   número livre (4 dígitos).
2. Preencher em pt-br, curto: contexto (3–5 frases), decisão direta, alternativas com o "por que
   não", consequências.
3. Status `Proposta` até o usuário aprovar; depois `Aceita`.
4. Se a decisão muda uma regra do `CLAUDE.md` ou de uma spec, atualizar esses arquivos no mesmo commit.
5. Commit: `docs(docs): registra ADR-NNNN sobre <assunto>`.
