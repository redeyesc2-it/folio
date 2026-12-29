using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

namespace Folio.Core.Cloud;

/// <summary>
/// DPAPI helpers used by the cloud settings stores. Secrets are encrypted for the current
/// Windows user, so the settings files alone never contain a readable credential.
/// </summary>
internal static class Dpapi
{
    private const int CryptProtectUiForbidden = 0x1;

    public static string Protect(string plain, string description)
    {
        if (string.IsNullOrEmpty(plain))
        {
            return string.Empty;
        }

        byte[] bytes = Encoding.UTF8.GetBytes(plain);
        IntPtr input = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, input, bytes.Length);
            var inBlob = new DataBlob { Size = bytes.Length, Data = input };
            if (!CryptProtectData(ref inBlob, description, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out DataBlob outBlob))
            {
                throw new InvalidOperationException(
                    $"Windows could not encrypt the {description} secret.",
                    new Win32Exception(Marshal.GetLastWin32Error()));
            }

            try
            {
                byte[] encrypted = new byte[outBlob.Size];
                Marshal.Copy(outBlob.Data, encrypted, 0, outBlob.Size);
                return Convert.ToBase64String(encrypted);
            }
            finally
            {
                LocalFree(outBlob.Data);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(input);
        }
    }

    public static string Unprotect(string? protectedText)
    {
        if (string.IsNullOrWhiteSpace(protectedText))
        {
            return string.Empty;
        }

        try
        {
            byte[] encrypted = Convert.FromBase64String(protectedText);
            IntPtr input = Marshal.AllocHGlobal(encrypted.Length);
            try
            {
                Marshal.Copy(encrypted, 0, input, encrypted.Length);
                var inBlob = new DataBlob { Size = encrypted.Length, Data = input };
                if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out DataBlob outBlob))
                {
                    return string.Empty;
                }

                try
                {
                    byte[] plain = new byte[outBlob.Size];
                    Marshal.Copy(outBlob.Data, plain, 0, outBlob.Size);
                    return Encoding.UTF8.GetString(plain);
                }
                finally
                {
                    LocalFree(outBlob.Data);
                }
            }
            finally
            {
                Marshal.FreeHGlobal(input);
            }
        }
        catch
        {
            // A blob from another user or PC simply can't be read here; ask for the secret again.
            return string.Empty;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int Size;
        public IntPtr Data;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn, string? description, IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn, IntPtr description, IntPtr optionalEntropy, IntPtr reserved, IntPtr prompt, int flags, out DataBlob dataOut);

    [DllImport("kernel32.dll")]
    private static extern IntPtr LocalFree(IntPtr memory);
}
