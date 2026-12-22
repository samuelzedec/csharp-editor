---
name: git-commits
description: >
  Use esta skill sempre que for criar, organizar ou revisar commits neste repositório, inclusive
  ao final de cada etapa de uma spec. Triggers: "cria commits", "organiza em commits", "commita isso",
  "faz os commits", ou o fim de uma etapa com build e testes verdes.
---

# Git Commits

## Formato obrigatório

```
tipo(escopo): descrição em português, imperativo, sem ponto final
```

Nunca adicionar `Co-Authored-By` ou qualquer trailer à mensagem.

## Tipos

| Tipo | Quando usar |
|---|---|
| `feat` | nova funcionalidade |
| `fix` | correção de bug |
| `refactor` | mudança de estrutura sem alterar comportamento |
| `perf` | melhoria de desempenho medida |
| `test` | testes sem mudar código de produção |
| `docs` | specs, ADRs, relatórios, padrões |
| `chore` | configuração, pacotes, ferramentas, build |

## Escopos

| Escopo | Pasta |
|---|---|
| `core` | `src/Csharp.Editor.Core/` |
| `protocol` | `src/Csharp.Editor.Protocol/` |
| `terminal` | `src/Csharp.Editor.Terminal/` |
| `testing` | `src/Csharp.Editor.Testing/` |
| `data` | `src/Csharp.Editor.Data/`, `src/Csharp.Editor.Data.Server/` |
| `app` | `src/Csharp.Editor.App/` |
| `tests` | `tests/` |
| `samples` | `samples/` |
| `docs` | `docs/`, `CLAUDE.md` |

`chore` sem escopo para arquivos da raiz (`Directory.*.props`, `global.json`, `.editorconfig`, `.slnx`).

## Antes de qualquer commit ou push

```bash
dotnet format
dotnet format --verify-no-changes
dotnet build
dotnet test
```

Se `--verify-no-changes` falhar, corrija o que o format não resolveu sozinho. Mudanças feitas pelo
format entram no commit da mesma intenção; formatação de arquivos que não tinham relação com a
tarefa vai num commit separado `chore: aplica dotnet format`.

## Como organizar

1. `git status` e `git diff HEAD --stat`.
2. Agrupar por **intenção + escopo**, não por pasta.
3. Ordem: `core` → `protocol` → `terminal` → `testing` → `data` → `app` → `tests` → `samples` → `docs` → `chore`.
4. Nunca misturar escopos no mesmo commit. Nunca `git add .`.
5. Testes que acompanham uma feature podem ir num commit `test(tests)` logo após o da feature.

```bash
git reset HEAD
git add src/Csharp.Editor.Protocol/JsonRpc/
git commit -m "feat(protocol): adiciona framing Content-Length e correlação de requests"
git add tests/Csharp.Editor.UnitTests/Protocol/
git commit -m "test(tests): cobre framing, mensagens parciais e cancelamento do JSON-RPC"
```

## Exemplos

```
chore: adiciona projetos da solução e Central Package Management
feat(core): adiciona Result, Error e modelos de texto
feat(protocol): implementa handshake do roslyn-language-server
feat(app): adiciona shell com explorer, abas e painel de problemas
test(tests): compara diagnostics da IDE com dotnet build na BrokenSolution
docs(docs): registra ADR sobre cliente JSON-RPC próprio
```

## Regras

- Descrição em português, imperativo presente ("adiciona", "remove", "corrige")
- Sem ponto final, sem trailers, sem `--no-verify`
- Nunca commitar nem fazer push sem `dotnet format` e `dotnet format --verify-no-changes` passando
- Hook falhou → corrigir, re-stagear e criar novo commit; nunca `--amend` em commit publicado
