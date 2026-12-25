using System.Security.Cryptography;
using System.Text;
using Thambi.Core.Chat;

namespace Thambi.Core.Tests;

public class ChatCryptoTests
{
    private static byte[] Hex(string hex) => Convert.FromHexString(hex);

    [Fact]
    public void X25519_MatchesRfc7748()
    {
        // §5.2, first vector.
        Assert.Equal("c3da55379de9c6908e94ea4df28d084f32eccf03491c71f754b4075577a28552",
            Convert.ToHexString(X25519.ScalarMult(Hex("a546e36bf0527c9d3b16154b82465edd62144c0ac1fc5a18506a2244ba449ac4"), Hex("e6db6867583030db3594c1a424b15f7c726624ec26b3353b10a903a6d0ab1c4c"))).ToLowerInvariant());
        // §6.1, also checked against CryptoKit on the Mac.
        var alice = Hex("77076d0a7318a57d3c16c17251b26645df4c2f87ebc0992ab177fba51db92c2a");
        var bob = Hex("5dab087e624a8a4b79e17f8b83800ee66f3bb1292618b6fd1c2f8b27ff88e0eb");
        Assert.Equal("8520f0098930a754748b7ddcb43ef75a0dbf3a0d26381af4eba4a98eaa9b4e6a", Convert.ToHexString(X25519.PublicKey(alice)).ToLowerInvariant());
        Assert.Equal("de9edb7d7b7dc1b4d35b61c2ece435373f8343c85b78674dadfc7e146f882b4f", Convert.ToHexString(X25519.PublicKey(bob)).ToLowerInvariant());
        var shared = "4a5d9d5ba4ce2de1728e3bf480350f25e07e21c947d19e3376f09b3c1e161742";
        Assert.Equal(shared, Convert.ToHexString(X25519.SharedSecret(alice, X25519.PublicKey(bob))).ToLowerInvariant());
        Assert.Equal(shared, Convert.ToHexString(X25519.SharedSecret(bob, X25519.PublicKey(alice))).ToLowerInvariant());
    }

    [Fact]
    public void X25519_RefusesALowOrderKey() =>
        Assert.Throws<CryptographicException>(() => X25519.SharedSecret(X25519.NewPrivateKey(), new byte[32]));

    [Fact]
    public void Poly1305_MatchesRfc8439() =>
        Assert.Equal("a8061dc1305136c6c22b8baf0c0127a9", Convert.ToHexString(ChaChaPoly.Poly1305(
            Hex("85d6be7857556d337f4452fe42d506a80103808afb0db2fd4abff6af4149f51b"), Encoding.ASCII.GetBytes("Cryptographic Forum Research Group"))).ToLowerInvariant());

    [Fact]
    public void ChaChaPoly_MatchesRfc8439_OnBothPaths()
    {
        var key = Hex("808182838485868788898a8b8c8d8e8f909192939495969798999a9b9c9d9e9f");
        var nonce = Hex("070000004041424344454647");
        var aad = Hex("50515253c0c1c2c3c4c5c6c7");
        var plain = Encoding.ASCII.GetBytes("Ladies and Gentlemen of the class of '99: If I could offer you only one tip for the future, sunscreen would be it.");
        foreach (var managed in new[] { true, false })
        {
            var combined = ChaChaPoly.Seal(key, plain, aad, nonce, forceManaged: managed);
            Assert.StartsWith("d31a8d34648e60db7b86afbc53ef7ec2", Convert.ToHexString(combined.AsSpan(12, 16)).ToLowerInvariant());
            Assert.Equal("1ae10b594f09e26a7e902ecbd0600691", Convert.ToHexString(combined.AsSpan(combined.Length - 16)).ToLowerInvariant());
            Assert.Equal(plain, ChaChaPoly.Open(key, combined, aad, forceManaged: managed));
        }
    }

    [Fact]
    public void ChaChaPoly_ManagedAndSystemAgree_AndRefuseChanges()
    {
        for (var length = 0; length < 300; length += 37)
        {
            var key = RandomNumberGenerator.GetBytes(32);
            var nonce = RandomNumberGenerator.GetBytes(12);
            var plain = RandomNumberGenerator.GetBytes(length);
            var aad = RandomNumberGenerator.GetBytes(length % 23);
            var managed = ChaChaPoly.Seal(key, plain, aad, nonce, forceManaged: true);
            if (ChaCha20Poly1305.IsSupported) Assert.Equal(ChaChaPoly.Seal(key, plain, aad, nonce), managed);
            var changed = (byte[])managed.Clone();
            changed[^1] ^= 1;
            Assert.Throws<CryptographicException>(() => ChaChaPoly.Open(key, changed, aad, forceManaged: true));
            Assert.Throws<CryptographicException>(() => ChaChaPoly.Open(key, managed, [.. aad, 0], forceManaged: true));
        }
    }

    // A box sealed on a Mac by CryptoKit (OnlineChat.swift), with throwaway test keys.
    private const string MacSenderPublic = "CaPaLDzIAKIMAXCJe4jg796bKUQGEN6/C3IMUzIDMWM=";
    private const string MacRecipientPrivate = "GHIFIOuw1RiTpU1/Z3aSk8byZSWaibYvnlpASKI+SkI=";
    private const string MacRecipientPublic = "gj5zK022mcTNo1UaFBMARscHGihg10QCWPgEilQtwWQ=";
    private const string MacBox = "ATpJdqUlfnoIVXEVIKoYCMW+T2cgS8xgsAFOtW/iEbVlC0Qt50h5zzl3qLxMSOaXt0GKu5wR4rarZL/H8GwjhwpkU4ZYG6KFVJv0glhx2wWAQPICkAgWImO1PW9jXEZH2Y3IbcigjfKcHwunrgzWj32daWXLuWWEPNC6JpfCAZGbDkljo6rw/oeP9YqJ4b9TLmPyoAX0ah8jiqkDMbsDw2bKWS67PdMuC6q51fbo5YVrWz5rn+LB2vL0GzclknyXseHWr6rdT8LdcWptsZ+G6U6Xhef6VvD39ODMt/fgvlM/2qshuosDsLiaaFtPFZykWTu2dRv6Wrjpve+8osFoHQlZ3bhTjUSp+aAcra3q42j1IPOh/5xA/WLAXHpNRkFFjqQOUJa/ghy1hgKf9j+v2J9vb5jrXlJe3VGGcLM=";

    [Fact]
    public void OpensABoxSealedOnAMac()
    {
        var payload = OnlineChat.Open(MacBox, Convert.FromBase64String(MacRecipientPrivate), "AAAA-BBBB", Convert.FromBase64String(MacSenderPublic), "K7QM-2XPA");
        Assert.Equal("வணக்கம் from the Mac! Exam at 9 🧪 \"quotes\" and \\ slash", payload.Text);
        Assert.Equal("mac-1", payload.Id);
        Assert.Equal(1_800_000_000.25, payload.At);
        Assert.Equal("6985 8428 0386", OnlineChat.SafetyCode(MacSenderPublic, MacRecipientPublic));
        Assert.Equal("6985 8428 0386", OnlineChat.SafetyCode(MacRecipientPublic, MacSenderPublic));
    }

    [Fact]
    public void TheMacsBox_CantBeOpenedAsSomeoneElse()
    {
        var recipient = Convert.FromBase64String(MacRecipientPrivate);
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Open(MacBox, recipient, "AAAA-BBBB", X25519.PublicKey(X25519.NewPrivateKey()), "K7QM-2XPA"));
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Open(MacBox, recipient, "AAAA-BBBB", Convert.FromBase64String(MacSenderPublic), "ZZZZ-ZZZZ"));
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Open(MacBox, X25519.NewPrivateKey(), "AAAA-BBBB", Convert.FromBase64String(MacSenderPublic), "K7QM-2XPA"));
    }

    [Fact]
    public void SealAndOpen_BetweenTwoPcs()
    {
        var asha = X25519.NewPrivateKey();
        var bala = X25519.NewPrivateKey();
        var box = OnlineChat.Seal("  Physics at 6?  ", "pc-1", DateTimeOffset.FromUnixTimeSeconds(1_800_000_000), asha, "K7QM-2XPA", X25519.PublicKey(bala), "AAAA-BBBB");
        var payload = OnlineChat.Open(box, bala, "AAAA-BBBB", X25519.PublicKey(asha), "K7QM-2XPA");
        Assert.Equal("Physics at 6?", payload.Text);
        // Padded: a one-word message and a 100-character one are the same size.
        var longer = OnlineChat.Seal(new string('x', 60), "pc-2", DateTimeOffset.UtcNow, asha, "K7QM-2XPA", X25519.PublicKey(bala), "AAAA-BBBB");
        Assert.Equal(Convert.FromBase64String(box).Length, Convert.FromBase64String(longer).Length);
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Seal("   ", "x", DateTimeOffset.UtcNow, asha, "A", X25519.PublicKey(bala), "B"));
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Seal(new string('x', 2001), "x", DateTimeOffset.UtcNow, asha, "A", X25519.PublicKey(bala), "B"));
        var tamil = new string('அ', 2000);
        Assert.Equal(tamil, OnlineChat.Open(OnlineChat.Seal(tamil, "pc-3", DateTimeOffset.UtcNow, asha, "K7QM-2XPA", X25519.PublicKey(bala), "AAAA-BBBB"), bala, "AAAA-BBBB", X25519.PublicKey(asha), "K7QM-2XPA").Text);
        Assert.Throws<OnlineChat.ChatException>(() => OnlineChat.Open("not a box", bala, "AAAA-BBBB", X25519.PublicKey(asha), "K7QM-2XPA"));
    }
}
