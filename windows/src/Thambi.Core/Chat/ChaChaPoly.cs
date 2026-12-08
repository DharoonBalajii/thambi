using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Thambi.Core.Chat;

/// <summary>
/// ChaCha20-Poly1305 (RFC 8439), in CryptoKit's "combined" layout: 12-byte nonce, ciphertext,
/// 16-byte tag. Uses the system's implementation where there is one (Windows 11, macOS, Linux).
/// Windows 10 has none, so there the managed version below is used: a direct reading of RFC 8439
/// with the 26-bit Poly1305 of poly1305-donna (public domain), no branches on secret data.
/// Both are checked against RFC 8439's test vectors and against each other.
/// </summary>
public static class ChaChaPoly
{
    public const int KeySize = 32, NonceSize = 12, TagSize = 16;

    public static byte[] Seal(byte[] key, byte[] plaintext, byte[] associatedData, byte[]? nonce = null, bool forceManaged = false)
    {
        nonce ??= RandomNumberGenerator.GetBytes(NonceSize);
        var combined = new byte[NonceSize + plaintext.Length + TagSize];
        nonce.CopyTo(combined, 0);
        var ciphertext = combined.AsSpan(NonceSize, plaintext.Length);
        var tag = combined.AsSpan(NonceSize + plaintext.Length, TagSize);
        if (!forceManaged && ChaCha20Poly1305.IsSupported)
        {
            using var aead = new ChaCha20Poly1305(key);
            aead.Encrypt(nonce, plaintext, ciphertext, tag, associatedData);
        }
        else
        {
            ChaCha20Xor(key, nonce, 1, plaintext, ciphertext);
            Tag(key, nonce, associatedData, ciphertext).CopyTo(tag);
        }
        return combined;
    }

    /// <summary>Opens a combined box. Throws <see cref="CryptographicException"/> if it was changed or the key is wrong.</summary>
    public static byte[] Open(byte[] key, ReadOnlySpan<byte> combined, byte[] associatedData, bool forceManaged = false)
    {
        if (combined.Length < NonceSize + TagSize) throw new CryptographicException("Too short.");
        var nonce = combined[..NonceSize].ToArray();
        var ciphertext = combined[NonceSize..^TagSize];
        var tag = combined[^TagSize..];
        var plaintext = new byte[ciphertext.Length];
        if (!forceManaged && ChaCha20Poly1305.IsSupported)
        {
            using var aead = new ChaCha20Poly1305(key);
            aead.Decrypt(nonce, ciphertext, tag, plaintext, associatedData);
            return plaintext;
        }
        if (!CryptographicOperations.FixedTimeEquals(Tag(key, nonce, associatedData, ciphertext), tag))
            throw new CryptographicException("The message was changed or is not for this key.");
        ChaCha20Xor(key, nonce, 1, ciphertext, plaintext);
        return plaintext;
    }

    // ---- ChaCha20 (RFC 8439 §2.3, §2.4) ----

    private static void QuarterRound(Span<uint> s, int a, int b, int c, int d)
    {
        s[a] += s[b]; s[d] ^= s[a]; s[d] = uint.RotateLeft(s[d], 16);
        s[c] += s[d]; s[b] ^= s[c]; s[b] = uint.RotateLeft(s[b], 12);
        s[a] += s[b]; s[d] ^= s[a]; s[d] = uint.RotateLeft(s[d], 8);
        s[c] += s[d]; s[b] ^= s[c]; s[b] = uint.RotateLeft(s[b], 7);
    }

    public static void Block(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter, Span<byte> output)
    {
        Span<uint> state = stackalloc uint[16];
        state[0] = 0x61707865; state[1] = 0x3320646e; state[2] = 0x79622d32; state[3] = 0x6b206574;
        for (var i = 0; i < 8; i++) state[4 + i] = BinaryPrimitives.ReadUInt32LittleEndian(key[(4 * i)..]);
        state[12] = counter;
        for (var i = 0; i < 3; i++) state[13 + i] = BinaryPrimitives.ReadUInt32LittleEndian(nonce[(4 * i)..]);
        Span<uint> working = stackalloc uint[16];
        state.CopyTo(working);
        for (var i = 0; i < 10; i++)
        {
            QuarterRound(working, 0, 4, 8, 12); QuarterRound(working, 1, 5, 9, 13);
            QuarterRound(working, 2, 6, 10, 14); QuarterRound(working, 3, 7, 11, 15);
            QuarterRound(working, 0, 5, 10, 15); QuarterRound(working, 1, 6, 11, 12);
            QuarterRound(working, 2, 7, 8, 13); QuarterRound(working, 3, 4, 9, 14);
        }
        for (var i = 0; i < 16; i++) BinaryPrimitives.WriteUInt32LittleEndian(output[(4 * i)..], working[i] + state[i]);
        working.Clear();
        state.Clear();
    }

    private static void ChaCha20Xor(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, uint counter, ReadOnlySpan<byte> input, Span<byte> output)
    {
        Span<byte> stream = stackalloc byte[64];
        for (var offset = 0; offset < input.Length; offset += 64, counter++)
        {
            Block(key, nonce, counter, stream);
            var length = Math.Min(64, input.Length - offset);
            for (var i = 0; i < length; i++) output[offset + i] = (byte)(input[offset + i] ^ stream[i]);
        }
        stream.Clear();
    }

    // ---- Poly1305 (RFC 8439 §2.5, §2.8) ----

    private static byte[] Tag(ReadOnlySpan<byte> key, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> associatedData, ReadOnlySpan<byte> ciphertext)
    {
        Span<byte> block0 = stackalloc byte[64];
        Block(key, nonce, 0, block0);
        static int Padded(int n) => (n + 15) / 16 * 16;
        var data = new byte[Padded(associatedData.Length) + Padded(ciphertext.Length) + 16];
        associatedData.CopyTo(data);
        ciphertext.CopyTo(data.AsSpan(Padded(associatedData.Length)));
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(data.Length - 16), (ulong)associatedData.Length);
        BinaryPrimitives.WriteUInt64LittleEndian(data.AsSpan(data.Length - 8), (ulong)ciphertext.Length);
        var tag = Poly1305(block0[..32], data);
        block0.Clear();
        return tag;
    }

    public static byte[] Poly1305(ReadOnlySpan<byte> key, ReadOnlySpan<byte> message)
    {
        const uint Mask = 0x3ffffff;
        static uint U32(ReadOnlySpan<byte> b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b[at..]);
        uint r0 = U32(key, 0) & 0x3ffffff, r1 = (U32(key, 3) >> 2) & 0x3ffff03, r2 = (U32(key, 6) >> 4) & 0x3ffc0ff,
             r3 = (U32(key, 9) >> 6) & 0x3f03fff, r4 = (U32(key, 12) >> 8) & 0x00fffff;
        uint s1 = r1 * 5, s2 = r2 * 5, s3 = r3 * 5, s4 = r4 * 5;
        uint h0 = 0, h1 = 0, h2 = 0, h3 = 0, h4 = 0;
        var last = new byte[16];

        for (var offset = 0; offset < message.Length; offset += 16)
        {
            ReadOnlySpan<byte> m;
            uint hibit;
            if (message.Length - offset >= 16) { m = message.Slice(offset, 16); hibit = 1u << 24; }
            else
            {
                Array.Clear(last);
                message[offset..].CopyTo(last);
                last[message.Length - offset] = 1;
                m = last;
                hibit = 0;
            }
            h0 += U32(m, 0) & Mask;
            h1 += (U32(m, 3) >> 2) & Mask;
            h2 += (U32(m, 6) >> 4) & Mask;
            h3 += (U32(m, 9) >> 6) & Mask;
            h4 += (U32(m, 12) >> 8) | hibit;

            ulong d0 = (ulong)h0 * r0 + (ulong)h1 * s4 + (ulong)h2 * s3 + (ulong)h3 * s2 + (ulong)h4 * s1;
            ulong d1 = (ulong)h0 * r1 + (ulong)h1 * r0 + (ulong)h2 * s4 + (ulong)h3 * s3 + (ulong)h4 * s2;
            ulong d2 = (ulong)h0 * r2 + (ulong)h1 * r1 + (ulong)h2 * r0 + (ulong)h3 * s4 + (ulong)h4 * s3;
            ulong d3 = (ulong)h0 * r3 + (ulong)h1 * r2 + (ulong)h2 * r1 + (ulong)h3 * r0 + (ulong)h4 * s4;
            ulong d4 = (ulong)h0 * r4 + (ulong)h1 * r3 + (ulong)h2 * r2 + (ulong)h3 * r1 + (ulong)h4 * r0;
            ulong c = d0 >> 26; h0 = (uint)d0 & Mask;
            d1 += c; c = d1 >> 26; h1 = (uint)d1 & Mask;
            d2 += c; c = d2 >> 26; h2 = (uint)d2 & Mask;
            d3 += c; c = d3 >> 26; h3 = (uint)d3 & Mask;
            d4 += c; c = d4 >> 26; h4 = (uint)d4 & Mask;
            h0 += (uint)c * 5; c = h0 >> 26; h0 &= Mask;
            h1 += (uint)c;
        }

        uint carry = h1 >> 26; h1 &= Mask;
        h2 += carry; carry = h2 >> 26; h2 &= Mask;
        h3 += carry; carry = h3 >> 26; h3 &= Mask;
        h4 += carry; carry = h4 >> 26; h4 &= Mask;
        h0 += carry * 5; carry = h0 >> 26; h0 &= Mask;
        h1 += carry;

        uint g0 = h0 + 5; carry = g0 >> 26; g0 &= Mask;
        uint g1 = h1 + carry; carry = g1 >> 26; g1 &= Mask;
        uint g2 = h2 + carry; carry = g2 >> 26; g2 &= Mask;
        uint g3 = h3 + carry; carry = g3 >> 26; g3 &= Mask;
        uint g4 = h4 + carry - (1u << 26);

        uint select = (g4 >> 31) - 1;          // all ones when h >= p: use g = h - p
        g0 &= select; g1 &= select; g2 &= select; g3 &= select; g4 &= select;
        select = ~select;
        h0 = (h0 & select) | g0; h1 = (h1 & select) | g1; h2 = (h2 & select) | g2; h3 = (h3 & select) | g3; h4 = (h4 & select) | g4;

        h0 = h0 | (h1 << 26);
        h1 = (h1 >> 6) | (h2 << 20);
        h2 = (h2 >> 12) | (h3 << 14);
        h3 = (h3 >> 18) | (h4 << 8);

        ulong f = (ulong)h0 + U32(key, 16); h0 = (uint)f;
        f = (ulong)h1 + U32(key, 20) + (f >> 32); h1 = (uint)f;
        f = (ulong)h2 + U32(key, 24) + (f >> 32); h2 = (uint)f;
        f = (ulong)h3 + U32(key, 28) + (f >> 32); h3 = (uint)f;

        var tag = new byte[16];
        BinaryPrimitives.WriteUInt32LittleEndian(tag, h0);
        BinaryPrimitives.WriteUInt32LittleEndian(tag.AsSpan(4), h1);
        BinaryPrimitives.WriteUInt32LittleEndian(tag.AsSpan(8), h2);
        BinaryPrimitives.WriteUInt32LittleEndian(tag.AsSpan(12), h3);
        return tag;
    }
}
