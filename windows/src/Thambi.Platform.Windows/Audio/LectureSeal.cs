using System.ComponentModel;
using System.Runtime.InteropServices;
using Thambi.Services.Lecture;
using static Thambi.Platform.Windows.Interop.NativeMethods;

namespace Thambi.Platform.Windows.Audio;

/// <summary>
/// Closes the sound that waits on the disk with Windows' data protection (DPAPI): only programs of the
/// Windows user who recorded it can open it, on this PC. There is no key of Thambi's own to look after.
/// </summary>
public sealed class LectureSeal : ILectureSeal
{
    public byte[] Close(byte[] sound) => Changed(sound, isOpening: false);

    public byte[] Open(byte[] closed) => Changed(closed, isOpening: true);

    private static byte[] Changed(byte[] bytes, bool isOpening)
    {
        // The call only reads these, but Windows needs them to stay where they are meanwhile.
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            var input = new DATA_BLOB { cbData = (uint)bytes.Length, pbData = pin.AddrOfPinnedObject() };
            DATA_BLOB output;
            // Never a window that asks something: this runs behind a lecture.
            var isDone = isOpening
                ? CryptUnprotectData(ref input, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out output)
                : CryptProtectData(ref input, null, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CRYPTPROTECT_UI_FORBIDDEN, out output);
            if (!isDone) throw new Win32Exception(Marshal.GetLastWin32Error());
            try
            {
                var result = new byte[output.cbData];
                Marshal.Copy(output.pbData, result, 0, result.Length);
                return result;
            }
            finally { LocalFree(output.pbData); }
        }
        finally { pin.Free(); }
    }
}
