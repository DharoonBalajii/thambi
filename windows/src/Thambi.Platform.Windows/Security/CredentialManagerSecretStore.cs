using System.Runtime.InteropServices;
using System.Text;
using Thambi.Core;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Security;

/// <summary>
/// API keys in Windows Credential Manager (the Mac's ThambiKeychain): generic credentials,
/// persisted for this user on this machine only (not roamed), encrypted by Windows with the user's
/// logon secret. Values never touch the log, settings or any file.
/// </summary>
public sealed class CredentialManagerSecretStore : ISecretStore
{
    private static string Target(SecretKind kind) => kind switch
    {
        SecretKind.OpenRouter => "Thambi/OpenRouter",
        SecretKind.AssemblyAI => "Thambi/AssemblyAI",
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    public string? Read(SecretKind kind)
    {
        if (!CredRead(Target(kind), CRED_TYPE_GENERIC, 0, out var pointer)) return null;
        try
        {
            var credential = Marshal.PtrToStructure<CREDENTIAL>(pointer);
            if (credential.CredentialBlob == IntPtr.Zero || credential.CredentialBlobSize == 0) return null;
            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            var value = Encoding.UTF8.GetString(bytes);
            Array.Clear(bytes);
            return value;
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public void Write(SecretKind kind, string value)
    {
        var trimmed = value.Trim();
        if (trimmed.Length == 0)
        {
            Delete(kind);
            return;
        }
        var bytes = Encoding.UTF8.GetBytes(trimmed);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new CREDENTIAL
            {
                Type = CRED_TYPE_GENERIC,
                TargetName = Target(kind),
                CredentialBlobSize = (uint)bytes.Length,
                CredentialBlob = blob,
                Persist = CRED_PERSIST_LOCAL_MACHINE,
                UserName = "Thambi",
            };
            if (!CredWrite(ref credential, 0))
                throw new InvalidOperationException($"Could not save the key to Credential Manager ({Marshal.GetLastWin32Error()})");
        }
        finally
        {
            // Wipe the plain-text copies this method made.
            for (var i = 0; i < bytes.Length; i++) Marshal.WriteByte(blob, i, 0);
            Marshal.FreeHGlobal(blob);
            Array.Clear(bytes);
        }
    }

    public void Delete(SecretKind kind)
    {
        if (!CredDelete(Target(kind), CRED_TYPE_GENERIC, 0) && Marshal.GetLastWin32Error() != ERROR_NOT_FOUND)
            throw new InvalidOperationException($"Could not remove the key from Credential Manager ({Marshal.GetLastWin32Error()})");
    }
}
