using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Apsil.Agent.Common
{
    public static class DpapiSecretStore
    {
        public const string Prefix = "dpapi:";
        public const string PlaceholderPassphrase = "<YOUR_PASSPHRASE_FROM_SC_OPTIONS>";

        private const int CryptProtectUiForbidden = 0x1;

        private static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);
        // Non-secret static application domain-separation salt for CryptProtectData/CryptUnprotectData.
        // Actual confidentiality and integrity come from the Windows DPAPI CurrentUser master key.
        private static readonly byte[] Entropy = Utf8NoBom.GetBytes("Apsil.Agent.LocalSecret.v1");

        [StructLayout(LayoutKind.Sequential)]
        private struct DataBlob
        {
            public int cbData;
            public IntPtr pbData;
        }

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptProtectData(
            ref DataBlob pDataIn,
            string szDataDescr,
            ref DataBlob pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CryptUnprotectData(
            ref DataBlob pDataIn,
            IntPtr ppszDataDescr,
            ref DataBlob pOptionalEntropy,
            IntPtr pvReserved,
            IntPtr pPromptStruct,
            int dwFlags,
            out DataBlob pDataOut);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr LocalFree(IntPtr hMem);

        public static bool IsProtected(string value)
        {
            return !string.IsNullOrEmpty(value) &&
                   value.StartsWith(Prefix, StringComparison.Ordinal);
        }

        public static bool IsPlaceholder(string value)
        {
            return string.Equals(value, PlaceholderPassphrase, StringComparison.Ordinal);
        }

        private static bool IsValidProtectedBlob(string value)
        {
            if (!IsProtected(value)) return false;
            string b64 = value.Substring(Prefix.Length).Trim();
            if (b64.Length == 0) return false;
            try
            {
                byte[] decoded = Convert.FromBase64String(b64);
                return decoded.Length >= 32;
            }
            catch (FormatException) { return false; }
        }

        public static string Protect(string plaintext)
        {
            if (string.IsNullOrEmpty(plaintext))
            {
                return string.Empty;
            }
            if (IsPlaceholder(plaintext) || IsValidProtectedBlob(plaintext))
            {
                return plaintext;
            }

            byte[] plainBytes = Utf8NoBom.GetBytes(plaintext);
            try
            {
                byte[] cipherBytes = ProtectBytes(plainBytes, Entropy);
                return Prefix + Convert.ToBase64String(cipherBytes);
            }
            finally
            {
                Array.Clear(plainBytes, 0, plainBytes.Length);
            }
        }

        public static string Unprotect(string stored)
        {
            string plaintext;
            return TryUnprotect(stored, out plaintext) ? plaintext : string.Empty;
        }

        public static bool TryUnprotect(string stored, out string plaintext)
        {
            plaintext = string.Empty;
            if (string.IsNullOrEmpty(stored))
            {
                return true;
            }
            if (!IsProtected(stored))
            {
                // Transparent migration support for legacy plaintext values on load.
                plaintext = stored;
                return true;
            }

            string b64 = stored.Substring(Prefix.Length);
            if (string.IsNullOrWhiteSpace(b64))
            {
                return false;
            }

            try
            {
                byte[] cipherBytes = Convert.FromBase64String(b64.Trim());
                if (cipherBytes.Length == 0)
                {
                    return false;
                }
                byte[] plainBytes = UnprotectBytes(cipherBytes, Entropy);
                if (plainBytes == null)
                {
                    return false;
                }
                try
                {
                    plaintext = Utf8NoBom.GetString(plainBytes);
                    return true;
                }
                finally
                {
                    Array.Clear(plainBytes, 0, plainBytes.Length);
                }
            }
            catch (FormatException)
            {
                return false;
            }
            catch (CryptographicException)
            {
                return false;
            }
        }

        private static byte[] ProtectBytes(byte[] plainBytes, byte[] entropyBytes)
        {
            DataBlob inBlob = default(DataBlob);
            DataBlob entropyBlob = default(DataBlob);
            DataBlob outBlob = default(DataBlob);
            try
            {
                inBlob = AllocBlob(plainBytes);
                entropyBlob = AllocBlob(entropyBytes);

                bool ok = CryptProtectData(
                    ref inBlob,
                    null,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outBlob);
                if (!ok)
                {
                    throw new CryptographicException(Marshal.GetLastWin32Error());
                }

                byte[] result = new byte[outBlob.cbData];
                if (outBlob.cbData > 0 && outBlob.pbData != IntPtr.Zero)
                {
                    Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                }
                return result;
            }
            finally
            {
                FreeBlob(ref inBlob, true);
                FreeBlob(ref entropyBlob, false);
                if (outBlob.pbData != IntPtr.Zero)
                {
                    LocalFree(outBlob.pbData);
                    outBlob.pbData = IntPtr.Zero;
                }
            }
        }

        private static byte[] UnprotectBytes(byte[] cipherBytes, byte[] entropyBytes)
        {
            DataBlob inBlob = default(DataBlob);
            DataBlob entropyBlob = default(DataBlob);
            DataBlob outBlob = default(DataBlob);
            try
            {
                inBlob = AllocBlob(cipherBytes);
                entropyBlob = AllocBlob(entropyBytes);

                bool ok = CryptUnprotectData(
                    ref inBlob,
                    IntPtr.Zero,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outBlob);
                if (!ok)
                {
                    return null;
                }

                byte[] result = new byte[outBlob.cbData];
                if (outBlob.cbData > 0 && outBlob.pbData != IntPtr.Zero)
                {
                    Marshal.Copy(outBlob.pbData, result, 0, outBlob.cbData);
                }
                return result;
            }
            finally
            {
                FreeBlob(ref inBlob, false);
                FreeBlob(ref entropyBlob, false);
                if (outBlob.pbData != IntPtr.Zero)
                {
                    ZeroUnmanaged(outBlob.pbData, outBlob.cbData);
                    LocalFree(outBlob.pbData);
                    outBlob.pbData = IntPtr.Zero;
                }
            }
        }

        private static DataBlob AllocBlob(byte[] data)
        {
            DataBlob blob = new DataBlob();
            if (data != null && data.Length > 0)
            {
                blob.cbData = data.Length;
                blob.pbData = Marshal.AllocHGlobal(data.Length);
                Marshal.Copy(data, 0, blob.pbData, data.Length);
            }
            return blob;
        }

        private static void FreeBlob(ref DataBlob blob, bool zeroBeforeFree)
        {
            if (blob.pbData != IntPtr.Zero)
            {
                if (zeroBeforeFree)
                {
                    ZeroUnmanaged(blob.pbData, blob.cbData);
                }
                Marshal.FreeHGlobal(blob.pbData);
                blob.pbData = IntPtr.Zero;
            }
            blob.cbData = 0;
        }

        private static void ZeroUnmanaged(IntPtr ptr, int length)
        {
            if (ptr == IntPtr.Zero || length <= 0)
            {
                return;
            }
            for (int i = 0; i < length; i++)
            {
                Marshal.WriteByte(ptr, i, 0);
            }
        }
    }
}
