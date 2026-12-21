# ADR-0012 — Diagnostics por pull e erros de restore lidos do log do servidor

- **Status:** Aceita
- **Data:** 2026-12-21

## Contexto
O painel de problemas precisa mostrar os mesmos erros do `dotnet build`, inclusive de arquivos
fechados. O `roslyn-language-server` 5.13.0-1.26514.10 registra, por `client/registerCapability`,
vários providers de `textDocument/diagnostic` (`syntax`, `DocumentCompilerSemantic`,
`DocumentAnalyzerSyntax`, `DocumentAnalyzerSemantic`, `NonLocal`) e providers de workspace
(`WorkspaceDocumentsAndProject`, `enc`, `HotReloadDiagnostics`). Os erros de restore do NuGet
(`NU1010` na `BrokenSolution`) **não** viram diagnostics: só aparecem no texto de `window/logMessage`
e num toast genérico.

## Decisão
- Pull por documento para cada provider registrado (menos `enc`, `HotReloadDiagnostics`, `XamlDiagnostics`
  e os de Razor), com debounce de 300 ms e cancelamento do pull obsoleto.
- Pull de workspace contínuo com `WorkspaceDocumentsAndProject` e `previousResultIds`, respondendo
  `fullSolution` para `csharp|background_analysis.dotnet_compiler_diagnostics_scope`.
- `textDocument/publishDiagnostics` também é aceito.
- Erros e avisos `NU*` são lidos do log do restore que o próprio servidor envia, no formato canônico
  do MSBuild (`caminho : error NU1010: mensagem`), que não muda com o idioma. Um `Restored <projeto>`
  posterior limpa os do projeto. Escolha do usuário entre as alternativas abaixo.

## Alternativas consideradas
- Rodar `dotnet restore` no cliente só para coletar `NU*`: duplica o restore do servidor e atrasa a abertura.
- Deixar `NU*` fora do painel: não cumpre o critério "mesmos códigos que o `dotnet build`".

## Consequências
- Se o servidor não precisar restaurar (o `project.assets.json` já existe, mesmo de um restore que
  falhou), não há log e o `NU*` não aparece. O teste de fidelidade abre uma cópia limpa por isso.
- Mudança no formato do log do servidor quebra só os `NU*`; o teste de fidelidade detecta.
- Analyzers seguem só nos arquivos abertos (padrão do servidor), para não pesar na solução inteira.
