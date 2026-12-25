using System.Security.Cryptography;
using Thambi.Core;
using Thambi.Core.Privacy;

namespace Thambi.Services.Storage;

/// <summary>What the key store said about the key of the sealed files.</summary>
public abstract record SealingKey
{
    public sealed record Found(byte[] Bytes) : SealingKey;
    /// <summary>The store answered: there is no key.</summary>
    public sealed record Missing : SealingKey;
    /// <summary>It could not be asked, or it refused. There may well be a key.</summary>
    public sealed record Unavailable : SealingKey;
}

/// <summary>Where the key is kept. The tests bring their own.</summary>
public interface ISealingKeyStore
{
    SealingKey Look();
    /// <summary>Keeps a new key. Never replaces one that is there. Whether it worked is asked with <see cref="Look"/>.</summary>
    void Add(byte[] key);
    /// <summary>Puts a key that can't be opened out of the way, so that a new one can be made. It is kept beside it.</summary>
    void SetAside();
    void Delete();
}

/// <summary>Wraps a few bytes so that only this Windows account on this PC can read them. Throws <see cref="CryptographicException"/>.</summary>
public interface IAccountProtection
{
    byte[] Protect(byte[] open);
    byte[] Unprotect(byte[] wrapped);
}

/// <summary>
/// The key of the saved conversations and friends' messages: one small file beside them, wrapped by
/// the Windows account. A copy of the folder on another PC, or a disk taken out of this one, opens
/// nothing. (On the Mac it is an item in the Keychain.)
/// </summary>
public sealed class ConversationKeyFile(string path, IAccountProtection account, IThambiLog? log = null) : ISealingKeyStore
{
    private readonly IThambiLog _log = log ?? NullLog.Instance;

    public SealingKey Look()
    {
        byte[] wrapped;
        try { wrapped = File.ReadAllBytes(path); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return new SealingKey.Missing(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return Refused(error); }
        try
        {
            var open = account.Unprotect(wrapped);
            // Windows may hand back something damaged without saying so. A wrong key would make every
            // file look damaged, so the key brings its own check.
            if (open.Length == SealedFile.KeyBytes + SHA256.HashSizeInBytes
                && SHA256.HashData(open.AsSpan(0, SealedFile.KeyBytes)).AsSpan().SequenceEqual(open.AsSpan(SealedFile.KeyBytes)))
                return new SealingKey.Found(open[..SealedFile.KeyBytes]);
            return Refused(null);
        }
        catch (CryptographicException error) { return Refused(error); }
    }

    private SealingKey.Unavailable Refused(Exception? error)
    {
        _log.Warn($"The key of the saved conversations can't be read right now: {error?.GetType().Name ?? "it is damaged"}");
        return new SealingKey.Unavailable();
    }

    public void Add(byte[] key)
    {
        try
        {
            if (File.Exists(path)) return;
            SealedFiles.WriteWhole(path, account.Protect([.. key, .. SHA256.HashData(key)]), replaces: false);
        }
        catch (Exception error) when (error is CryptographicException or IOException or UnauthorizedAccessException)
        {
            _log.Warn($"A key for the saved conversations could not be kept: {error.GetType().Name}");
        }
    }

    public void SetAside() => DataFiles.MoveAside(path, "The key of the saved conversations", _log);

    public void Delete()
    {
        try
        {
            if (Path.GetDirectoryName(path) is not { } folder || !Directory.Exists(folder)) return;
            // With one that was set aside.
            foreach (var file in Directory.GetFiles(folder, Path.GetFileName(path) + "*")) File.Delete(file);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The key of the saved conversations could not be deleted: {error.GetType().Name}");
        }
    }
}
