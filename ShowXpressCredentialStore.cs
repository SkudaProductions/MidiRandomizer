using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Runtime.InteropServices.ComTypes;

namespace MidiRandomizer;

public sealed class ShowXpressCredentialStore
{
    private const string ServiceName = "MIDI Randomizer"; // Keep the existing key so saved passwords remain available.
    private const string AccountName = "ShowXpress Live API";
    private const string WindowsTargetName = ServiceName + ": " + AccountName;

    public string? ReadPassword()
    {
        if (OperatingSystem.IsWindows())
            return WindowsCredentialStore.Read();
        if (OperatingSystem.IsMacOS())
            return MacKeychainStore.Read();
        throw new PlatformNotSupportedException(
            "ShowXpress password storage is supported on Windows and macOS.");
    }

    public void SavePassword(string password)
    {
        ArgumentNullException.ThrowIfNull(password);
        if (password.Length == 0)
        {
            DeletePassword();
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            WindowsCredentialStore.Write(password);
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            MacKeychainStore.Write(password);
            return;
        }
        throw new PlatformNotSupportedException(
            "ShowXpress password storage is supported on Windows and macOS.");
    }

    public void DeletePassword()
    {
        if (OperatingSystem.IsWindows())
        {
            WindowsCredentialStore.Delete();
            return;
        }
        if (OperatingSystem.IsMacOS())
        {
            MacKeychainStore.Delete();
            return;
        }
        throw new PlatformNotSupportedException(
            "ShowXpress password storage is supported on Windows and macOS.");
    }

    private static class WindowsCredentialStore
    {
        private const uint GenericCredential = 1;
        private const uint PersistLocalMachine = 2;
        private const int ErrorNotFound = 1168;

        public static string? Read()
        {
            if (!CredRead(WindowsTargetName, GenericCredential, 0, out var credentialPointer))
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ErrorNotFound)
                    return null;
                throw new Win32Exception(error, "Could not read the ShowXpress password from Windows Credential Manager.");
            }

            try
            {
                var credential = Marshal.PtrToStructure<NativeCredential>(credentialPointer);
                var password = new byte[credential.CredentialBlobSize];
                Marshal.Copy(credential.CredentialBlob, password, 0, password.Length);
                try
                {
                    return Encoding.UTF8.GetString(password);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(password);
                }
            }
            finally
            {
                CredFree(credentialPointer);
            }
        }

        public static void Write(string value)
        {
            var password = Encoding.UTF8.GetBytes(value);
            var passwordPointer = Marshal.AllocHGlobal(password.Length);
            try
            {
                Marshal.Copy(password, 0, passwordPointer, password.Length);
                var credential = new NativeCredential
                {
                    Type = GenericCredential,
                    TargetName = WindowsTargetName,
                    Comment = "ShowXpress Live API password for SX Randomizer.",
                    CredentialBlobSize = checked((uint)password.Length),
                    CredentialBlob = passwordPointer,
                    Persist = PersistLocalMachine,
                    UserName = AccountName
                };
                if (!CredWrite(ref credential, 0))
                    throw new Win32Exception(
                        Marshal.GetLastWin32Error(),
                        "Could not save the ShowXpress password in Windows Credential Manager.");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(password);
                Marshal.Copy(new byte[password.Length], 0, passwordPointer, password.Length);
                Marshal.FreeHGlobal(passwordPointer);
            }
        }

        public static void Delete()
        {
            if (CredDelete(WindowsTargetName, GenericCredential, 0))
                return;

            var error = Marshal.GetLastWin32Error();
            if (error != ErrorNotFound)
                throw new Win32Exception(error, "Could not remove the ShowXpress password from Windows Credential Manager.");
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NativeCredential
        {
            public uint Flags;
            public uint Type;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string TargetName;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? Comment;
            public FILETIME LastWritten;
            public uint CredentialBlobSize;
            public IntPtr CredentialBlob;
            public uint Persist;
            public uint AttributeCount;
            public IntPtr Attributes;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? TargetAlias;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string? UserName;
        }

        [DllImport("Advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredRead(
            string targetName,
            uint type,
            uint flags,
            out IntPtr credential);

        [DllImport("Advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredWrite(ref NativeCredential credential, uint flags);

        [DllImport("Advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool CredDelete(string targetName, uint type, uint flags);

        [DllImport("Advapi32.dll")]
        private static extern void CredFree(IntPtr buffer);
    }

    private static class MacKeychainStore
    {
        private const int ItemNotFound = -25300;
        private static readonly byte[] ServiceNameBytes = Encoding.UTF8.GetBytes(ServiceName);
        private static readonly byte[] AccountNameBytes = Encoding.UTF8.GetBytes(AccountName);

        public static string? Read()
        {
            var status = SecKeychainFindGenericPassword(
                IntPtr.Zero,
                (uint)ServiceNameBytes.Length,
                ServiceNameBytes,
                (uint)AccountNameBytes.Length,
                AccountNameBytes,
                out var passwordLength,
                out var passwordData,
                out var itemReference);
            if (status == ItemNotFound)
                return null;
            EnsureSuccess(status, "read");

            try
            {
                var password = new byte[passwordLength];
                Marshal.Copy(passwordData, password, 0, password.Length);
                try
                {
                    return Encoding.UTF8.GetString(password);
                }
                finally
                {
                    CryptographicOperations.ZeroMemory(password);
                }
            }
            finally
            {
                Release(passwordData, itemReference);
            }
        }

        public static void Write(string value)
        {
            var password = Encoding.UTF8.GetBytes(value);
            IntPtr itemReference = IntPtr.Zero;
            try
            {
                var findStatus = SecKeychainFindGenericPassword(
                    IntPtr.Zero,
                    (uint)ServiceNameBytes.Length,
                    ServiceNameBytes,
                    (uint)AccountNameBytes.Length,
                    AccountNameBytes,
                    out var previousPasswordLength,
                    out var previousPasswordData,
                    out itemReference);

                if (findStatus == 0)
                {
                    if (previousPasswordData != IntPtr.Zero)
                        SecKeychainItemFreeContent(IntPtr.Zero, previousPasswordData);
                    var updateStatus = SecKeychainItemModifyAttributesAndData(
                        itemReference,
                        IntPtr.Zero,
                        checked((uint)password.Length),
                        password);
                    EnsureSuccess(updateStatus, "update");
                    return;
                }

                if (findStatus != ItemNotFound)
                    EnsureSuccess(findStatus, "find");

                var addStatus = SecKeychainAddGenericPassword(
                    IntPtr.Zero,
                    (uint)ServiceNameBytes.Length,
                    ServiceNameBytes,
                    (uint)AccountNameBytes.Length,
                    AccountNameBytes,
                    checked((uint)password.Length),
                    password,
                    out itemReference);
                EnsureSuccess(addStatus, "save");
            }
            finally
            {
                CryptographicOperations.ZeroMemory(password);
                if (itemReference != IntPtr.Zero)
                    CFRelease(itemReference);
            }
        }

        public static void Delete()
        {
            var status = SecKeychainFindGenericPassword(
                IntPtr.Zero,
                (uint)ServiceNameBytes.Length,
                ServiceNameBytes,
                (uint)AccountNameBytes.Length,
                AccountNameBytes,
                out _,
                out var passwordData,
                out var itemReference);
            if (status == ItemNotFound)
                return;
            EnsureSuccess(status, "find");

            try
            {
                EnsureSuccess(SecKeychainItemDelete(itemReference), "delete");
            }
            finally
            {
                Release(passwordData, itemReference);
            }
        }

        private static void Release(IntPtr passwordData, IntPtr itemReference)
        {
            if (passwordData != IntPtr.Zero)
                SecKeychainItemFreeContent(IntPtr.Zero, passwordData);
            if (itemReference != IntPtr.Zero)
                CFRelease(itemReference);
        }

        private static void EnsureSuccess(int status, string operation)
        {
            if (status != 0)
                throw new InvalidOperationException(
                    $"Could not {operation} the ShowXpress password in macOS Keychain (OSStatus {status}).");
        }

        [DllImport("/System/Library/Frameworks/Security.framework/Security")]
        private static extern int SecKeychainFindGenericPassword(
            IntPtr keychainOrArray,
            uint serviceNameLength,
            byte[] serviceName,
            uint accountNameLength,
            byte[] accountName,
            out uint passwordLength,
            out IntPtr passwordData,
            out IntPtr itemReference);

        [DllImport("/System/Library/Frameworks/Security.framework/Security")]
        private static extern int SecKeychainAddGenericPassword(
            IntPtr keychain,
            uint serviceNameLength,
            byte[] serviceName,
            uint accountNameLength,
            byte[] accountName,
            uint passwordLength,
            byte[] passwordData,
            out IntPtr itemReference);

        [DllImport("/System/Library/Frameworks/Security.framework/Security")]
        private static extern int SecKeychainItemModifyAttributesAndData(
            IntPtr itemReference,
            IntPtr attributeList,
            uint passwordLength,
            byte[] passwordData);

        [DllImport("/System/Library/Frameworks/Security.framework/Security")]
        private static extern int SecKeychainItemDelete(IntPtr itemReference);

        [DllImport("/System/Library/Frameworks/Security.framework/Security")]
        private static extern int SecKeychainItemFreeContent(IntPtr attributeList, IntPtr data);

        [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
        private static extern void CFRelease(IntPtr cfObject);
    }
}
