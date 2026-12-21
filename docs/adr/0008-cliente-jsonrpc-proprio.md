# ADR-0008 — Cliente JSON-RPC/LSP próprio, com System.Text.Json source-generated

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
A App é publicada com NativeAOT. Bibliotecas de JSON-RPC/LSP populares dependem de reflection
ou de serializadores dinâmicos, e trazem centenas de tipos LSP que não usamos.

## Decisão
Implementar em `Csharp.Editor.Protocol` um cliente JSON-RPC mínimo (framing `Content-Length`,
`System.IO.Pipelines`) e só os tipos LSP usados, serializados com `System.Text.Json` source-generated.

## Alternativas consideradas
- StreamJsonRpc — maduro, mas compatibilidade com AOT a confirmar e mais pesado. Reavaliar se o
  cliente próprio virar fonte de bugs.

## Consequências
- Controle total sobre cancelamento, ordem de mensagens e trace.
- Cada mensagem LSP nova exige adicionar tipos ao contexto de serialização.
- Testes de protocolo são obrigatórios (framing, mensagens parciais, cancelamento).
