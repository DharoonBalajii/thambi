using System.Security.Cryptography;
using System.Text;

namespace Thambi.Core.Privacy;

/// <summary>
/// How a sealed file looks on the disk (SealedFile.swift): the 8 bytes "THAMBI1\n", a nonce of 12
/// bytes, the sealed text, and a tag of 16 bytes that shows whether anything was changed. AES-256-GCM,
/// with the file's name sealed in, so one file can't be put in the place of another. Pure: no disk
/// and no key store. The Mac is tested with the same files (Tests/fixtures/sealed).
/// </summary>
public static class SealedFile
{
    public const int KeyBytes = 32;
    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    private static ReadOnlySpan<byte> Opening => "THAMBI1\n"u8;

    /// <summary>A file without the opening is an old, open one.</summary>
    public static bool IsSealed(byte[] file) => file.AsSpan().StartsWith(Opening);

    /// <param name="nonce">Only given by tests. Two files must never be sealed with the same one.</param>
    public static byte[] Seal(byte[] plain, byte[] key, string name, byte[]? nonce = null)
    {
        nonce ??= RandomNumberGenerator.GetBytes(NonceBytes);
        var file = new byte[Opening.Length + NonceBytes + plain.Length + TagBytes];
        Opening.CopyTo(file);
        nonce.CopyTo(file, Opening.Length);
        using var aes = new AesGcm(key, TagBytes);
        aes.Encrypt(nonce, plain, file.AsSpan(Opening.Length + NonceBytes, plain.Length), file.AsSpan(file.Length - TagBytes), Encoding.UTF8.GetBytes(name));
        return file;
    }

    /// <summary>Null when it is damaged, sealed with another key, or put under another name. Which one can't be told apart.</summary>
    public static byte[]? Open(byte[] file, byte[] key, string name)
    {
        var length = file.Length - Opening.Length - NonceBytes - TagBytes;
        if (!IsSealed(file) || length < 0) return null;
        var plain = new byte[length];
        using var aes = new AesGcm(key, TagBytes);
        try
        {
            aes.Decrypt(file.AsSpan(Opening.Length, NonceBytes), file.AsSpan(Opening.Length + NonceBytes, length), file.AsSpan(file.Length - TagBytes), plain, Encoding.UTF8.GetBytes(name));
            return plain;
        }
        catch (CryptographicException) { return null; }
    }
}
