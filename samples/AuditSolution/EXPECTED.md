# AuditSolution — resultados esperados

Amostra para a auditoria do NuGet na fonte "Build" do painel Problemas (Fase 1E, E2,
[spec 08](../../docs/specs/08-fase-1e-executar-depurar.md)). Não atualize o pacote.

| Código | Arquivo | Linha | Origem | Observação |
| --- | --- | --- | --- | --- |
| `NU1903` | `src/Audit.Lib/Audit.Lib.csproj` | — | restore (auditoria do NuGet) | `System.Text.Json` 8.0.4 tem vulnerabilidade alta conhecida (GHSA-8g4q-xg66-9fp4, CVE-2024-43485, corrigida na 8.0.5) |

O build **passa**: o `NU1903` é aviso (sem `TreatWarningsAsErrors`). A auditoria consulta os dados
de vulnerabilidade do nuget.org no restore, então precisa de rede.

O `NU1510` (pacote que já vem no framework) está em `NoWarn`, para sobrar só o `NU1903`.

## Como reproduzir

```bash
cd samples/AuditSolution
dotnet build AuditSolution.slnx -v:minimal
```

## Isolamento

`Directory.Build.props`, `Directory.Packages.props` e `global.json` próprios; o `nuget.config` vem
da raiz do repositório (nuget.org).
