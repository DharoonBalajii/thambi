using System.Security.Cryptography;

namespace Thambi.Core.Chat;

/// <summary>
/// X25519 key agreement (RFC 7748), the same as CryptoKit's Curve25519.KeyAgreement on the Mac.
/// .NET has no X25519, so this is a port of TweetNaCl's crypto_scalarmult (public domain, by
/// Bernstein, van Gastel, Janssen, Lange, Schwabe and Smetsers): 16 limbs of 16 bits, no branches
/// or table look-ups that depend on the secret. Checked against RFC 7748's test vectors and against
/// CryptoKit (see the tests).
/// </summary>
public static class X25519
{
    public const int KeySize = 32;
    private static readonly long[] A24 = Gf(0xDB41, 1);   // 121665

    private static long[] Gf(params long[] init)
    {
        var r = new long[16];
        Array.Copy(init, r, init.Length);
        return r;
    }

    private static void Car25519(long[] o)
    {
        for (var i = 0; i < 16; i++)
        {
            o[i] += 1L << 16;
            var c = o[i] >> 16;
            if (i < 15) o[i + 1] += c - 1; else o[0] += 38 * (c - 1);
            o[i] -= c << 16;
        }
    }

    private static void Sel25519(long[] p, long[] q, long b)
    {
        var c = ~(b - 1);
        for (var i = 0; i < 16; i++)
        {
            var t = c & (p[i] ^ q[i]);
            p[i] ^= t;
            q[i] ^= t;
        }
    }

    private static void Pack25519(byte[] o, long[] n)
    {
        var m = new long[16];
        var t = (long[])n.Clone();
        Car25519(t); Car25519(t); Car25519(t);
        for (var j = 0; j < 2; j++)
        {
            m[0] = t[0] - 0xffed;
            for (var i = 1; i < 15; i++)
            {
                m[i] = t[i] - 0xffff - ((m[i - 1] >> 16) & 1);
                m[i - 1] &= 0xffff;
            }
            m[15] = t[15] - 0x7fff - ((m[14] >> 16) & 1);
            var b = (m[15] >> 16) & 1;
            m[14] &= 0xffff;
            Sel25519(t, m, 1 - b);
        }
        for (var i = 0; i < 16; i++)
        {
            o[2 * i] = (byte)(t[i] & 0xff);
            o[2 * i + 1] = (byte)(t[i] >> 8);
        }
    }

    private static void Unpack25519(long[] o, ReadOnlySpan<byte> n)
    {
        for (var i = 0; i < 16; i++) o[i] = n[2 * i] + ((long)n[2 * i + 1] << 8);
        o[15] &= 0x7fff;
    }

    private static void Add(long[] o, long[] a, long[] b) { for (var i = 0; i < 16; i++) o[i] = a[i] + b[i]; }
    private static void Sub(long[] o, long[] a, long[] b) { for (var i = 0; i < 16; i++) o[i] = a[i] - b[i]; }

    private static void Mul(long[] o, long[] a, long[] b)
    {
        var t = new long[31];
        for (var i = 0; i < 16; i++)
            for (var j = 0; j < 16; j++)
                t[i + j] += a[i] * b[j];
        for (var i = 0; i < 15; i++) t[i] += 38 * t[i + 16];
        for (var i = 0; i < 16; i++) o[i] = t[i];
        Car25519(o);
        Car25519(o);
    }

    private static void Square(long[] o, long[] a) => Mul(o, a, a);

    private static void Inv25519(long[] o, long[] i)
    {
        var c = (long[])i.Clone();
        for (var a = 253; a >= 0; a--)
        {
            Square(c, c);
            if (a != 2 && a != 4) Mul(c, c, i);
        }
        Array.Copy(c, o, 16);
    }

    /// <summary>scalar · point. Both 32 bytes; the scalar is clamped as RFC 7748 says.</summary>
    public static byte[] ScalarMult(ReadOnlySpan<byte> scalar, ReadOnlySpan<byte> point)
    {
        if (scalar.Length != KeySize || point.Length != KeySize) throw new ArgumentException("X25519 keys are 32 bytes.");
        var z = scalar.ToArray();
        z[31] = (byte)((z[31] & 127) | 64);
        z[0] &= 248;
        var x = new long[16];
        Unpack25519(x, point);
        var a = Gf(1); var b = (long[])x.Clone(); var c = Gf(); var d = Gf(1);
        var e = new long[16]; var f = new long[16];
        for (var i = 254; i >= 0; --i)
        {
            long r = (z[i >> 3] >> (i & 7)) & 1;
            Sel25519(a, b, r);
            Sel25519(c, d, r);
            Add(e, a, c);
            Sub(a, a, c);
            Add(c, b, d);
            Sub(b, b, d);
            Square(d, e);
            Square(f, a);
            Mul(a, c, a);
            Mul(c, b, e);
            Add(e, a, c);
            Sub(a, a, c);
            Square(b, a);
            Sub(c, d, f);
            Mul(a, c, A24);
            Add(a, a, d);
            Mul(c, c, a);
            Mul(a, d, f);
            Mul(d, b, x);
            Square(b, e);
            Sel25519(a, b, r);
            Sel25519(c, d, r);
        }
        Inv25519(c, c);
        Mul(a, a, c);
        var result = new byte[KeySize];
        Pack25519(result, a);
        CryptographicOperations.ZeroMemory(z);
        return result;
    }

    private static readonly byte[] BasePoint = [9, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0];

    public static byte[] PublicKey(ReadOnlySpan<byte> privateKey) => ScalarMult(privateKey, BasePoint);

    public static byte[] NewPrivateKey() => RandomNumberGenerator.GetBytes(KeySize);

    /// <summary>The shared secret. Throws for a key that gives all zeros (a low-order point), as CryptoKit does.</summary>
    public static byte[] SharedSecret(ReadOnlySpan<byte> privateKey, ReadOnlySpan<byte> peerPublicKey)
    {
        var shared = ScalarMult(privateKey, peerPublicKey);
        var any = 0;
        foreach (var value in shared) any |= value;
        if (any == 0) throw new CryptographicException("That key can't be used.");
        return shared;
    }
}
