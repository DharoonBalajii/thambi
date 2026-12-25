using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Thambi.Services.Storage;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Security;

/// <summary>The Windows account's own protection (CryptProtectData): only this user, on this PC, can undo it. Never asks the student anything.</summary>
public sealed class AccountProtection : IAccountProtection
{
    public byte[] Protect(byte[] open) => Run(open, isProtecting: true);

    public byte[] Unprotect(byte[] wrapped) => Run(wrapped, isProtecting: false);

    private static byte[] Run(byte[] bytes, bool isProtecting)
    {
        var given = new DATA_BLOB { cbData = (uint)bytes.Length, pbData = Marshal.AllocHGlobal(Math.Max(1, bytes.Length)) };
        var result = default(DATA_BLOB);
        try
        {
            Marshal.Copy(bytes, 0, given.pbData, bytes.Length);
            var worked = isProtecting
                ? CryptProtectData(ref given, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out result)
                : CryptUnprotectData(ref given, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out result);
            if (!worked) throw new CryptographicException(Marshal.GetLastWin32Error());
            var answer = new byte[result.cbData];
            Marshal.Copy(result.pbData, answer, 0, answer.Length);
            return answer;
        }
        finally
        {
            // Wipe the open copies this method made.
            Wipe(given);
            Marshal.FreeHGlobal(given.pbData);
            if (result.pbData != IntPtr.Zero)
            {
                Wipe(result);
                LocalFree(result.pbData);
            }
        }
    }

    private static void Wipe(DATA_BLOB blob)
    {
        for (var i = 0; i < blob.cbData; i++) Marshal.WriteByte(blob.pbData, i, 0);
    }
}
