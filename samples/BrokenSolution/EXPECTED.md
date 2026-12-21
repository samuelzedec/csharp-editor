# BrokenSolution — erros esperados

Solução mínima com erros **conhecidos**, usada pelo teste de fidelidade (diagnostics da IDE ×
`dotnet build`). Não corrija estes arquivos.

| Código | Arquivo | Linha | Origem | Observação |
| --- | --- | --- | --- | --- |
| `CS0103` | `src/Broken.Core/Greeter.cs` | 7 | compilador | nome `nmae` não existe |
| `CS8602` | `src/Broken.Core/NameLookup.cs` | 11 | compilador | aviso de nulidade virando **erro** por `TreatWarningsAsErrors` do `Directory.Build.props` da amostra |
| `NU1010` | `src/Broken.Packages/Broken.Packages.csproj` | — | restore (NuGet) | `PackageReference` sem `PackageVersion` no `Directory.Packages.props` (CPM) |

## Como reproduzir

O `NU1010` faz o **restore** falhar, e um `dotnet build` simples para no restore sem compilar nada
(só o `NU1010` aparece). Para ver os três erros, restaure e compile em passos separados, como a IDE
faz (o servidor de linguagem pede o restore e depois avalia os projetos):

```bash
dotnet restore BrokenSolution.slnx        # falha com NU1010, mas grava os assets do Broken.Core
dotnet build BrokenSolution.slnx --no-restore
```

Saída esperada (resumida):

```
src/Broken.Core/Greeter.cs(7,26): error CS0103: The name 'nmae' does not exist in the current context
src/Broken.Core/NameLookup.cs(11,16): error CS8602: Dereference of a possibly null reference.
src/Broken.Packages/Broken.Packages.csproj : error NU1010: The following PackageReference items do not define a corresponding PackageVersion item: Newtonsoft.Json. ...
```

## Isolamento

- `Directory.Build.props`, `Directory.Packages.props` e `.editorconfig` (`root = true`) próprios,
  sem importar os do repositório do Csharp.Editor.
- `global.json` e `nuget.config` **continuam** vindo da raiz do repositório (o SDK procura subindo
  pastas). Isso fixa o SDK 11 e o nuget.org, e não muda o resultado desta amostra.
