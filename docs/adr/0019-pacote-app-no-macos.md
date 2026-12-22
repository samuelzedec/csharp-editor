# ADR-0019 — Publicar a IDE como pacote `.app` no macOS

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
O binário NativeAOT publicado solto (`publish/osx-arm64/Csharp.Editor.App`) morria com SIGKILL ao
abrir, antes de rodar qualquer código. O log do sistema (`/usr/bin/log`) mostra a causa: o
`syspolicyd` do macOS 27 trata um executável cujo nome termina em `.App` como pacote de app (o disco
não distingue maiúsculas), falha ao registrá-lo para proteção (erro 45, operação não suportada) e o
encerra por "Gatekeeper rejection". Um programa C de uma linha reproduz: roda como `probe` e morre
como `Probe.App`. Assinar de novo não muda nada. Não é bloqueio pelo nome `Csharp.Editor.App` nem
agente de segurança, como se supôs antes. O mesmo binário dentro de um pacote `.app` roda.

## Decisão
No macOS, o publish monta `Csharp Editor.app` (target `BundleMacApp` no projeto da App):
- `Contents/Info.plist` a partir de `Platforms/macOS/Info.plist`;
- o executável e as `.dylib` nativas em `Contents/MacOS`, saindo da pasta solta;
- assinatura ad-hoc do pacote com `codesign` quando o publish roda no macOS.

O executável mantém o nome `Csharp.Editor.App`. O pacote não pode se chamar `Csharp.Editor.app`,
porque colide com o executável na mesma pasta.

## Alternativas consideradas
- Executável com nome sem o sufixo `.App` — trocar o nome do assembly muda as URIs `avares://` dos
  recursos, e solto o binário continuaria fora da forma de distribuição do Mac.
- Só documentar e esperar correção da Apple — o binário AOT ficaria sem poder abrir.

## Consequências
- No macOS, abrir o binário AOT é `open "publish/osx-arm64/Csharp Editor.app"` ou executar
  `Contents/MacOS/Csharp.Editor.App` direto.
- O app acha tudo relativo ao próprio executável (`AppContext.BaseDirectory`, `Environment.ProcessPath`),
  então nada mudou no código.
- Ainda faltam ícone (`.icns`), versão no `Info.plist` e assinatura com Developer ID para
  distribuir fora desta máquina.
- Windows e Linux não mudam.
