using System.IO.Compression;
using System.Xml.Linq;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>De onde importar: uma IDE encontrada na máquina ou um arquivo escolhido.</summary>
internal sealed record KeymapSource(string Title, string Path)
{
    public override string ToString() => $"{Title} — {Path}";
}

/// <summary>Acha os keymaps de outras IDEs instaladas e lê um arquivo pelo tipo. Só leitura.</summary>
internal static class KeymapSources
{
    private const long MaxEntryBytes = 4 * 1024 * 1024;

    /// <summary>Pastas de configuração por sistema: <c>~/Library/Application Support</c>, <c>%APPDATA%</c> ou <c>~/.config</c>.</summary>
    public static string ConfigRoot() =>
        OperatingSystem.IsMacOS() ? System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support")
        : OperatingSystem.IsWindows() ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData)
        : Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } xdg ? xdg
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");

    public static IReadOnlyList<KeymapSource> Detect(string configRoot)
    {
        var found = new List<KeymapSource>();
        var vscode = System.IO.Path.Combine(configRoot, "Code", "User", "keybindings.json");
        if (File.Exists(vscode))
            found.Add(new KeymapSource("VS Code", vscode));

        var jetbrains = System.IO.Path.Combine(configRoot, "JetBrains");
        if (Directory.Exists(jetbrains))
        {
            foreach (var product in Directory.EnumerateDirectories(jetbrains).OrderByDescending(directory => directory, StringComparer.Ordinal))
            {
                var keymaps = System.IO.Path.Combine(product, "keymaps");
                if (Directory.Exists(keymaps) && Directory.EnumerateFiles(keymaps, "*.xml").Any())
                    found.Add(new KeymapSource(ProductTitle(System.IO.Path.GetFileName(product)), product));
            }
        }

        return found;
    }

    /// <summary><c>Rider2025.3</c> → <c>Rider 2025.3</c>.</summary>
    internal static string ProductTitle(string folder)
    {
        var digit = folder.AsSpan().IndexOfAnyInRange('0', '9');
        return digit > 0 ? $"{folder[..digit]} {folder[digit..]}" : folder;
    }

    /// <summary>Lê pelo tipo: <c>.json</c> do VS Code, <c>.vssettings</c>, keymap <c>.xml</c>, <c>.zip</c> do Export Settings ou a pasta de configuração da JetBrains.</summary>
    public static Result<ExternalKeymap> Read(string path)
    {
        var name = System.IO.Path.GetFileName(path);
        try
        {
            if (Directory.Exists(path))
                return ReadJetBrainsFolder(path);

            return System.IO.Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".json" => VsCodeKeymapReader.Read(File.ReadAllText(path), $"VS Code ({name})"),
                ".vssettings" => VsSettingsKeymapReader.Read(File.ReadAllText(path), $"Visual Studio ({name})"),
                ".xml" => ReadJetBrainsXml(path),
                ".zip" => ReadJetBrainsZip(path),
                _ => Error.Validation($"Formato não reconhecido: {name}. Use keybindings.json, keymap .xml, .zip do Export Settings ou .vssettings.", "keymap_import_format"),
            };
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Error.Validation($"Não foi possível ler {name}: {exception.Message}", "keymap_import_read");
        }
    }

    private static Result<ExternalKeymap> ReadJetBrainsXml(string path)
    {
        var folder = System.IO.Path.GetDirectoryName(path)!;
        var files = Directory.EnumerateFiles(folder, "*.xml").Select(file => (System.IO.Path.GetFileName(file), File.ReadAllText(file))).ToList();
        var chosen = XmlFiles.Parse(File.ReadAllText(path), System.IO.Path.GetFileName(path));
        if (chosen.IsFailure)
            return chosen.Error;

        return JetBrainsKeymapReader.Read(files, (string?)chosen.Value.Root?.Attribute("name"), $"Rider/IntelliJ ({System.IO.Path.GetFileName(path)})");
    }

    private static Result<ExternalKeymap> ReadJetBrainsFolder(string product)
    {
        var files = Directory.EnumerateFiles(System.IO.Path.Combine(product, "keymaps"), "*.xml").Select(file => (System.IO.Path.GetFileName(file), File.ReadAllText(file))).ToList();
        string? active = null;
        foreach (var options in (string[])[System.IO.Path.Combine(product, "options", "mac", "keymap.xml"), System.IO.Path.Combine(product, "options", "keymap.xml")])
        {
            if (active is null && File.Exists(options))
                active = ActiveKeymap(File.ReadAllText(options));
        }

        return JetBrainsKeymapReader.Read(files, active, ProductTitle(System.IO.Path.GetFileName(product)));
    }

    private static Result<ExternalKeymap> ReadJetBrainsZip(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        var files = new List<(string, string)>();
        string? active = null;
        foreach (var entry in zip.Entries)
        {
            var entryName = entry.FullName.Replace('\\', '/');
            var isKeymap = entryName.StartsWith("keymaps/", StringComparison.Ordinal) && entryName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
            var isOptions = entryName is "options/keymap.xml" or "options/mac/keymap.xml";
            if (!isKeymap && !isOptions)
                continue;

            if (entry.Length > MaxEntryBytes)
                return Error.Validation($"{entryName} é grande demais para um keymap.", "keymap_import_read");

            using var reader = new StreamReader(entry.Open());
            var text = reader.ReadToEnd();
            if (isKeymap)
                files.Add((entry.Name, text));
            else
                active ??= ActiveKeymap(text);
        }

        if (files.Count == 0)
            return Error.Validation("O .zip não tem keymaps (pasta keymaps/).", "keymap_import_empty");

        return JetBrainsKeymapReader.Read(files, active, $"Rider/IntelliJ ({System.IO.Path.GetFileName(path)})");
    }

    /// <summary>Nome do keymap ativo em <c>options/keymap.xml</c> (<c>&lt;active_keymap name&gt;</c>).</summary>
    internal static string? ActiveKeymap(string xml)
    {
        var document = XmlFiles.Parse(xml, "keymap.xml");
        return document.IsSuccess
            ? document.Value.Descendants().FirstOrDefault(element => element.Name.LocalName == "active_keymap")?.Attribute("name")?.Value
            : null;
    }
}