# ADR-0019 — Servidor de dados em .NET, fora do processo, com drivers gerenciados

- **Status:** Aceita. O driver da Oracle ainda depende do gate da E0 contra o banco da empresa
  ([spike](../reports/banco-spike.md#oracle-ambiente-da-empresa)).
- **Data:** 2026-12-22

## Contexto
A IDE vai ver e consultar bancos ([spec 07](../specs/07-banco-de-dados.md)) em Oracle e PostgreSQL
primeiro, com outros depois, em Windows, macOS e Linux. O autor já tem o OraView, cliente Oracle em
Tauri/Rust. Reaproveitar o backend dele parecia o caminho natural, mas:
- o driver Oracle em Rust exige o Instant Client, que teria de ser distribuído por sistema;
- o núcleo do OraView foi desenhado para o Oracle: toda sessão exige fonte PL/SQL e plano, e os
  tipos de objeto incluem package e sinônimo;
- as senhas do OraView ficam só no Keychain do macOS;
- a IDE é escrita em C#, e o build passaria a exigir Rust.

## Decisão
- **Servidor próprio em .NET**, `Csharp.Editor.Data.Server`, num processo separado da UI (ADR-0001).
  A App é AOT e nunca carrega driver de banco. O servidor roda em JIT, framework-dependent, com o
  mesmo runtime .NET que a IDE já exige para o `roslyn-language-server`.
- **Drivers ADO.NET gerenciados:** `Oracle.ManagedDataAccess.Core` (sem Instant Client) e `Npgsql`.
- **Abstração `IDatabaseEngine`** em `Csharp.Editor.Data`: capacidades (o que o banco tem: packages,
  sinônimos, schemas, plano), dialeto (aspas, paginação, transação somente leitura), catálogo, plano
  numa árvore comum e parser de connection string. Um banco novo é um adaptador novo.
- **Protocolo:** JSON-RPC uma mensagem por linha sobre stdio, reaproveitando o `JsonRpcConnection`
  (ADR-0008, `MessageFraming.Lines`). Contrato e DTOs source-generated em `Protocol/Data`, usados pelo
  cliente da App e pelo servidor. O servidor sobe no primeiro uso e reinicia se cair.
- **Do OraView vêm portadas** as consultas de catálogo do Oracle, os limites de página e de valor, as
  três sessões por conexão e as políticas de acesso. O OraView continua um app separado.

## Alternativas consideradas
- **Backend do OraView como servidor (Rust):** reaproveita mais código, mas exige Instant Client por
  sistema, generalizar um núcleo feito para o Oracle e Rust no build.
- **Interface do OraView num WebView:** comandos e atalhos da IDE não funcionariam dentro dele, e
  ficariam dois visuais na mesma janela.
- **Drivers dentro da App:** os drivers usam reflection e não são compatíveis com AOT; além disso,
  quebraria o processo separado.

## Consequências
- Dois executáveis para distribuir: a App e o servidor de dados, que vai ao lado dela.
- A lógica de catálogo do OraView passa a existir em dois lugares; correções em um não chegam
  sozinhas ao outro.
- Testes de integração precisam de banco: PostgreSQL em container e Oracle por variável de ambiente.
