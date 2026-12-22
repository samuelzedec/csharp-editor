# ADR-0024 — O que o Claude pode ver do banco

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
A [spec 07](../specs/07-banco-de-dados.md) dá ao Claude ferramentas para conhecer o banco. O que uma
ferramenta devolve vai para a Anthropic. Os bancos dos autores têm dado pessoal e de saúde (LGPD), e
nem toda conexão é de teste.

## Decisão
- Cada conexão tem uma permissão para o Claude:
  - **Nada:** a conexão nem aparece para ele;
  - **Só estrutura (padrão):** schemas, objetos, colunas, índices, relações, DDL e plano de execução;
  - **Estrutura e dados:** também `db_query`, e cada consulta aparece no chat como cartão de
    aprovação com o SQL exato, com a opção de aprovar as próximas da mesma conversa.
- `db_query` é garantidamente só leitura no servidor de dados: a instrução precisa ser uma leitura,
  roda numa transação `READ ONLY` desfeita em seguida, com no máximo 50 linhas e valores cortados.
- `db_explain` nunca executa a instrução: usa `EXPLAIN PLAN` com rollback no Oracle e `EXPLAIN` sem
  `ANALYZE` no PostgreSQL.
- Senhas e connection strings nunca vão em resultado de ferramenta.

## Alternativas consideradas
- **Dados liberados por padrão:** mais cômodo, mas um pedido inocente poderia mandar dados de
  pacientes para fora.
- **Sem acesso a dados:** o Claude perderia exemplos reais que ajudam a escrever consultas em bases
  de teste.

## Consequências
- Conexões de produção podem ficar com "Nada" ou "Só estrutura" sem afetar o resto da IDE.
- O aviso de aprovação de consulta reaproveita os cartões do chat (ADR-0015).
- As ferramentas só usam conexões já abertas pelo usuário: o Claude nunca provoca um pedido de senha.
- "Permitir sempre nesta conversa" no cartão de `db_query` vale por conexão, não por SQL: o Claude
  costuma refinar a consulta, e um cartão a cada variação cansaria sem proteger mais.
