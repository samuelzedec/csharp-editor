# ADR-0010 — Handshake e restore do roslyn-language-server

- **Status:** Aceita (Fase 1A, 2026-12-21)
- **Data:** 2026-12-20

## Contexto
A spec da Fase 0 esperava um request do servidor pedindo restore (`workspace/_roslyn_projectNeedsRestore`),
a que o cliente responderia rodando `dotnet restore`. No `roslyn-language-server`
5.13.0-1.26514.10 esse request não existe: as constantes do assembly e o `roslynProtocol.ts` do
`dotnet/vscode-csharp` só têm `workspace/_roslyn_restore` (cliente → servidor), e o trace real mostra
o **próprio servidor** rodando `dotnet restore` quando um projeto precisa, com `$/progress` ("Restaurar").

## Decisão
- O servidor roda como ferramenta local (`dotnet tool run roslyn-language-server -- --stdio
  --logLevel Information --extensionLogDirectory logs/roslyn --telemetryLevel off`), do manifesto
  `dotnet-tools.json` da raiz. `CSHARP_EDITOR_ROSLYN_SERVER` sobrescreve o executável.
- `initialize` com `initializationOptions.autoLoadProjects = 0`: a IDE abre explicitamente com
  `solution/open` (arquivo `.sln`/`.slnx`) ou `project/open` (pasta sem solução única).
- Fim de carga = notificação `workspace/projectInitializationComplete` → status `Pronto`.
- O restore fica a cargo do servidor. O cliente só mostra o progresso (`$/progress`) na status bar.
  `workspace/_roslyn_restore` fica disponível para um comando manual de restore (Fase 1).

## Alternativas consideradas
- Cliente roda `dotnet restore` antes do `solution/open` — duplica o trabalho do servidor e diverge
  do que o VS Code faz.
- Executável do servidor direto do cache do NuGet — evita um processo intermediário, mas depende de
  caminho interno do cache.

## Consequências
- `projectInitializationComplete` pode chegar **antes** de o restore de todos os projetos terminar;
  o servidor recarrega depois. Diagnostics podem mudar logo após `Pronto`.
- O `dotnet tool run` cria um processo intermediário; matar o servidor exige matar a árvore.
- Acompanhar mudanças do handshake a cada atualização do servidor (prerelease).
- **Fase 1A:** o comando Restaurar pacotes (`tools.restore`) usa `workspace/_roslyn_restore` com a
  lista de projetos vazia (todos). A resposta é só `{ "success": bool }`; a saída do `dotnet restore`
  chega pelo `window/logMessage` e os erros `NU*` são lidos dali (ADR-0012), inclusive quando o
  `project.assets.json` já existe e o servidor não restauraria sozinho.
