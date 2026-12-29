using System.Text;

namespace Csharp.Editor.Core.Common;

/// <summary>
/// Divide uma linha de comando em argumentos (o <c>commandLineArgs</c> de um perfil, o test host do
/// VSTest), como o <c>dotnet run</c> faz: espaços separam, aspas duplas agrupam e <c>\"</c> é uma aspa
/// literal.
/// </summary>
public static class CommandLineArguments
{
    public static IReadOnlyList<string> Split(string? commandLine)
    {
        if (string.IsNullOrWhiteSpace(commandLine))
            return [];

        List<string> arguments = [];
        var current = new StringBuilder();
        var quoted = false;
        var started = false;
        for (var index = 0; index < commandLine.Length; index++)
        {
            var character = commandLine[index];
            if (character == '\\' && index + 1 < commandLine.Length && commandLine[index + 1] == '"')
            {
                current.Append('"');
                started = true;
                index++;
            }
            else if (character == '"')
            {
                quoted = !quoted;
                started = true;
            }
            else if (char.IsWhiteSpace(character) && !quoted)
            {
                if (started)
                    arguments.Add(current.ToString());

                current.Clear();
                started = false;
            }
            else
            {
                current.Append(character);
                started = true;
            }
        }

        if (started)
            arguments.Add(current.ToString());

        return arguments;
    }
}