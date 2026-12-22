# 10 — Fase 1G: Git básico

> **Status:** aprovada pelo autor em 2026-12-22. Separada da 1E na revisão de 2026-12-22:
> não depende do debugger e pode andar em paralelo a ela.

## Objetivo

Fazer o básico de git sem sair da IDE: ver o que mudou, commitar, trocar de branch e sincronizar.

ADRs que valem para esta fase: 0001, 0009, 0014, 0020 (o git roda com o ambiente do shell de login).

## Entregas

Pelo `git` do sistema (linha de comando, saída `--porcelain`), sem biblioteca nova:

- branch atual na status bar; trocar e criar branch;
- arquivos alterados, novos e removidos coloridos no explorer;
- marcas de linha adicionada, alterada e removida na margem do editor, com a versão anterior ao
  passar o mouse;
- painel **Commit**: lista de alterações com stage/unstage por arquivo, diff do arquivo (reaproveita
  o diff do Claude integrado), mensagem e commit;
- fetch, pull e push com progresso; credenciais ficam com o próprio git (credential helper), nunca em
  arquivo da IDE.
- Comandos com id e atalho no keymap (ex.: `git.commit`, `git.push`, `git.pull`, `git.switchBranch`).
- Toda operação fora da UI thread, cancelável quando o git permitir, com a saída do git disponível
  para diagnóstico.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT.
- [ ] Alterar um arquivo mostra a marca na margem e a cor no explorer.
- [ ] Stage de um arquivo, commit com mensagem e push pela IDE; o resultado confere com `git log`.
- [ ] Trocar de branch atualiza explorer, editor e status bar; arquivos não salvos bloqueiam a troca
      com aviso.
- [ ] Repositório sem remoto, sem upstream ou com push rejeitado mostra mensagem clara.
- [ ] A UI não trava durante nenhuma operação de git.

## Fora de escopo

Resolução visual de conflitos de merge, rebase, stash, blame, histórico em grafo, GitHub/PRs,
submódulos, assinar commits pela IDE (fica com a configuração do próprio git).

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Leitura de estado** (`git status --porcelain=v2`, branch, ahead/behind), com testes contra um
   repositório git temporário.
2. **Explorer e status bar.**
3. **Margem do editor** (diff da linha contra o `HEAD`).
4. **Painel Commit** (stage/unstage, diff, commit).
5. **Branches** e **fetch/pull/push**.
6. **Relatório** em `docs/reports/fase-1g.md`.
