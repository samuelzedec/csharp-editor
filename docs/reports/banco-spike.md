# Spike do banco de dados (E0 da spec 07)

Protótipo fora do repositório, em console `net11.0`, com `Npgsql` 11.0.0 e
`Oracle.ManagedDataAccess.Core` 23.26.401. Só leitura no Oracle; no PostgreSQL local, também a escrita
recusada.

## PostgreSQL 17.10 (container local)

| Item | Resultado |
|---|---|
| Conectar | 130 a 263 ms; 406 a 556 ms do início do processo (JIT) até a primeira conexão |
| Catálogo | `information_schema.tables` em 33 ms |
| Cancelar | `DbCommand.Cancel` interrompe `pg_sleep(20)` em 1,5 s; a conexão continua usável |
| Somente leitura | `SET TRANSACTION READ ONLY` recusa o `INSERT` com `25006` |
| Plano | `EXPLAIN (FORMAT JSON)` em 13 a 22 ms |
| Plano com parâmetros | ver abaixo |
| Valor grande | `CommandBehavior.SequentialAccess` + `GetChars` lê só os 1.000 primeiros caracteres |

Achados que mudam o desenho:
- **O Npgsql avisa o cancelamento com `OperationCanceledException`**, não com `DbException`. O
  servidor de dados trata as duas como "cancelado".
- **`EXPLAIN (GENERIC_PLAN)` não serve pelo Npgsql.** O driver usa o protocolo estendido: sem valores,
  o servidor recusa o `$1` (`08P01`) e a conexão fecha; com valores nulos, o plano usa os nulos e
  vira um `Result` vazio. O que funciona, e desde o PostgreSQL 12: numa transação, `SET LOCAL
  plan_cache_mode = force_generic_plan`, `PREPARE` da instrução, `EXPLAIN (FORMAT JSON) EXECUTE` com
  `NULL` em cada parâmetro, `DEALLOCATE` e rollback. O plano sai genérico, com `$1` nas condições.

## Oracle (ambiente da empresa)

Pendente: precisa da conexão do autor, rodada por ele fora da conversa para a senha não aparecer.
O gate da E0 é este: se o driver gerenciado não conectar (wallet, Kerberos, criptografia de rede),
a fase para.

## Distribuição do servidor

O servidor de dados roda em JIT e sobe em cerca de 0,4 s até a primeira conexão, aceitável para
subir no primeiro uso do painel.
