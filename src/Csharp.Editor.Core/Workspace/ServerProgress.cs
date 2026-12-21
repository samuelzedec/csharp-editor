namespace Csharp.Editor.Core.Workspace;

/// <summary>Operação longa em andamento no servidor (carregar solução, restaurar pacotes).</summary>
public sealed record ServerProgress(string Title, string? Message, int? Percentage);
