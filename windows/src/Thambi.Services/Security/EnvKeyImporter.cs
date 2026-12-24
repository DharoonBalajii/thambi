using Thambi.Core;

namespace Thambi.Services.Security;

/// <summary>
/// The one way keys arrive without being typed into a window: a git-ignored .env file
/// (ASSEMBLYAI_API_KEY=..., THAMBI_CLOUD_TOKEN=...) dropped next to Thambi.exe or in
/// %LOCALAPPDATA%\Thambi\thambi-keys.env. Its keys move into the secret store (Credential
/// Manager) and the file is deleted, as the Mac does with thambi-keys.env in its data folder. Values are
/// never logged or returned; only which kinds were imported.
///
/// Only the names below are taken. The switch "Thambi can see my screen" is in the same secret store and
/// is not one of them: a file must not be able to turn it on.
/// </summary>
public static class EnvKeyImporter
{
    private static readonly Dictionary<string, SecretKind> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["ASSEMBLYAI_API_KEY"] = SecretKind.AssemblyAI,
        ["ASSEMBLY_AI_API_KEY"] = SecretKind.AssemblyAI,
        ["ASSEMBLYAI_KEY"] = SecretKind.AssemblyAI,
        ["THAMBI_CLOUD_TOKEN"] = SecretKind.ThambiCloud,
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

    /// <summary>
    /// Imports from the first file that exists, then deletes it. Returns the kinds imported.
    /// Never throws: it runs while the app starts, and a locked file (antivirus) or a Credential
    /// Manager failure must not stop Thambi from opening. The file is kept unless every key was saved.
    /// </summary>
    public static IReadOnlyList<SecretKind> ImportAndDelete(ISecretStore store, IEnumerable<string> candidatePaths, IThambiLog? log = null)
    {
        foreach (var path in candidatePaths)
        {
            if (!File.Exists(path)) continue;
            IReadOnlyDictionary<SecretKind, string> keys;
            try { keys = Parse(File.ReadAllText(path)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                log?.Warn($"Key file could not be read: {error.GetType().Name}");
                continue;
            }
            try
            {
                foreach (var (kind, value) in keys) store.Write(kind, value);
            }
            catch (Exception error)
            {
                log?.Warn($"Keys could not be saved to the secret store: {error.GetType().Name}; the key file is kept");
                return [];
            }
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
