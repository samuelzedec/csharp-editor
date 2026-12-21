namespace Csharp.Editor.Core.Language;

/// <summary>Símbolo encontrado por nome na solução. <paramref name="Kind"/> é o tipo em C# (<c>class</c>, <c>method</c>…).</summary>
public sealed record SymbolMatch(string Name, string Kind, string? Container, DefinitionLocation Location);