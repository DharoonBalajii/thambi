using Thambi.Core;

namespace Thambi.Services.Security;

/// <summary>
/// The one way keys arrive without being typed into a window: a git-ignored .env file
/// (OPENROUTER_API_KEY=..., ASSEMBLYAI_API_KEY=...) dropped next to Thambi.exe or in
/// %LOCALAPPDATA%\Thambi\thambi-keys.env. Its keys move into the secret store (Credential
/// Manager) and the file is deleted, as the Mac does with thambi-keys.env in its data folder. Values are
/// never logged or returned; only which kinds were imported.
/// </summary>
public static class EnvKeyImporter
{
    private static readonly Dictionary<string, SecretKind> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["OPENROUTER_API_KEY"] = SecretKind.OpenRouter,
        ["OPENROUTER_KEY"] = SecretKind.OpenRouter,
        ["ASSEMBLYAI_API_KEY"] = SecretKind.AssemblyAI,
        ["ASSEMBLY_AI_API_KEY"] = SecretKind.AssemblyAI,
        ["ASSEMBLYAI_KEY"] = SecretKind.AssemblyAI,
    };

    /// <summary>KEY=value lines; comments, blanks, "export " and surrounding quotes allowed. Unknown names are ignored.</summary>
    public static IReadOnlyDictionary<SecretKind, string> Parse(string contents)
    {
        var found = new Dictionary<SecretKind, string>();
        foreach (var rawLine in contents.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('#')) continue;
            if (line.StartsWith("export ", StringComparison.Ordinal)) line = line[7..].TrimStart();
            var equals = line.IndexOf('=');
            if (equals <= 0) continue;
            var name = line[..equals].Trim();
            var value = line[(equals + 1)..].Trim();
            if (value.Length >= 2 && (value[0] == '"' && value[^1] == '"' || value[0] == '\'' && value[^1] == '\'')) value = value[1..^1];
            if (value.Length == 0 || !Names.TryGetValue(name, out var kind)) continue;
            found[kind] = value;
        }
        return found;
    }

    /// <summary>Imports from the first file that exists, then deletes it. Returns the kinds imported.</summary>
    public static IReadOnlyList<SecretKind> ImportAndDelete(ISecretStore store, IEnumerable<string> candidatePaths, IThambiLog? log = null)
    {
        foreach (var path in candidatePaths)
        {
            if (!File.Exists(path)) continue;
            var keys = Parse(File.ReadAllText(path));
            foreach (var (kind, value) in keys) store.Write(kind, value);
            try
            {
                if (keys.Count > 0) File.Delete(path);
            }
            catch (IOException) { log?.Warn("Imported keys but could not delete the key file; delete it by hand"); }
            catch (UnauthorizedAccessException) { log?.Warn("Imported keys but could not delete the key file; delete it by hand"); }
            log?.Info($"Imported {keys.Count} key(s) into the secret store");
            return keys.Keys.ToList();
        }
        return [];
    }
}
