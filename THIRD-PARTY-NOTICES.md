# Avisos de terceiros

## Symbols (ícones de arquivo)

Os SVGs e o manifesto em `src/Csharp.Editor.App/Assets/Icons/Symbols/` são do tema
[Symbols](https://github.com/miguelsolorio/vscode-symbols), copiados sem alteração (licença em
`Assets/Icons/Symbols/LICENSE`). `src/Csharp.Editor.App/Theme/SymbolsIcons.axaml` é gerado a partir
deles por `tools/SymbolsIcons/generate.cs`, convertendo cada SVG em geometria Avalonia.

Os ícones `net-*` em `src/Csharp.Editor.App/Assets/Icons/Custom/` são próprios do Csharp.Editor,
desenhados no mesmo estilo para arquivos .NET que o Symbols não cobre.

```
MIT License

Copyright (c) 2020-22 Miguel Solorio

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Paleta Fleet Dark (tema de código)

As cores de `src/Csharp.Editor.App/Theme/csharp-editor-dark.json` vêm do port para VS Code do tema Fleet Dark
(https://github.com/StudioLambda/VSCodeThemes). O mapeamento de escopos para C# é deste projeto.

```
MIT License

Copyright (c) 2023 Erik C. Forés

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Gramáticas TextMate de HCL e Terraform

- Origem: `hashicorp/syntax` (https://github.com/hashicorp/syntax), commit
  `956f4991da9046c48ad0c97ecbf1422d4552d6ab`
- Arquivos: `src/Csharp.Editor.App/Theme/Grammars/hcl.tmGrammar.json` e
  `src/Csharp.Editor.App/Theme/Grammars/terraform.tmGrammar.json`, incluídos sem modificação
- Copyright (c) HashiCorp, Inc.
- Licença: Mozilla Public License 2.0 (MPL-2.0). Os dois arquivos continuam sob a MPL-2.0; o código-fonte
  deles está disponível no repositório de origem acima. Texto da licença:
  https://www.mozilla.org/MPL/2.0/

## JetBrains Mono (fonte de código)

Os arquivos `JetBrainsMono-Regular.ttf`, `-Bold.ttf`, `-Italic.ttf` e `-BoldItalic.ttf` em
`src/Csharp.Editor.App/Assets/Fonts/JetBrainsMono/` são da versão 2.304 da
[JetBrains Mono](https://github.com/JetBrains/JetBrainsMono), copiados sem alteração do pacote
`JetBrainsMono-2.304.zip` da release oficial. A fonte é distribuída sob a SIL Open Font License 1.1;
o texto completo está em `Assets/Fonts/JetBrainsMono/OFL.txt`.

```
Copyright 2020 The JetBrains Mono Project Authors (https://github.com/JetBrains/JetBrainsMono)

This Font Software is licensed under the SIL Open Font License, Version 1.1.
```

## Markdig

Leitura do Markdown do visualizador e das respostas do Claude: pacote NuGet `Markdig` 1.8.0
(https://github.com/xoofx/markdig), sem modificação. Licença BSD-2-Clause.

```
Copyright (c) 2016-2026, Alexandre Mutel
All rights reserved.

Redistribution and use in source and binary forms, with or without modification
, are permitted provided that the following conditions are met:

1. Redistributions of source code must retain the above copyright notice, this
   list of conditions and the following disclaimer.

2. Redistributions in binary form must reproduce the above copyright notice,
   this list of conditions and the following disclaimer in the documentation
   and/or other materials provided with the distribution.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS" AND
ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

## SharpDbg (debugger)

Adaptador de debug (DAP) do executar e depurar: pacote NuGet `SharpDbg.Cli` 0.1.22
(https://github.com/MattParkerDev/sharpdbg), sem modificação, distribuído em `sharpdbg/` ao lado da
IDE (no macOS, `Contents/Resources/sharpdbg`). Roda como outro processo, com o `dotnet` do usuário
(ADR-0025). Autor: MattParkerDev. Licença MIT.

O pacote traz as próprias dependências, também sob a licença MIT: Roslyn (`Microsoft.CodeAnalysis*`,
incluindo o avaliador de expressões), `ICSharpCode.Decompiler`, `Microsoft.Diagnostics.NETCore.Client`,
`Microsoft.DiaSymReader`, `ZLinq`, `AsyncLock` e `Ardalis.GuardClauses`. O aviso de terceiros do próprio
SharpDbg (`THIRD-PARTY-NOTICES.txt`, sobre o esquema do Debug Adapter Protocol, da Microsoft, MIT) vai
junto dos arquivos.

```
MIT License

Permission is hereby granted, free of charge, to any person obtaining a copy of this software and
associated documentation files (the "Software"), to deal in the Software without restriction,
including without limitation the rights to use, copy, modify, merge, publish, distribute,
sublicense, and/or sell copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all copies or
substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT
NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND
NONINFRINGEMENT. IN NO EVENT SHALL THE AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM,
DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT
OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE SOFTWARE.
```
