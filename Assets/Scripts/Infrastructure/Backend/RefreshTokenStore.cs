using System;
using System.Runtime.InteropServices;
using System.Text;
using UnityEngine;
#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.Android;
#endif

namespace VaticanDefendor.Backend
{
    // One credential per backend and client. Never persist the password or the access token.
    internal sealed class RefreshTokenStore
    {
        private readonly string _key;

        public RefreshTokenStore(string baseUrl)
        {
            _key = "VaticanDefendor.Refresh." + (Application.isEditor ? "Editor." : "Player.") + baseUrl;
        }

        public string Read()
        {
            try
            {
                return Load();
            }
            catch (Exception error)
            {
                Debug.LogWarning("Cannot read saved sign-in: " + error.GetType().Name);
                return null;
            }
        }

        public void Write(string token)
        {
            try
            {
                Save(token);
            }
            catch (Exception error)
            {
                Debug.LogWarning("Cannot update saved sign-in: " + error.GetType().Name);
            }
        }

#if UNITY_EDITOR_OSX || (UNITY_STANDALONE_OSX && !UNITY_EDITOR)
        private const string Security = "/System/Library/Frameworks/Security.framework/Security";
        private const string Service = "VaticanDefendor";
        private const int NotFound = -25300;

        [DllImport(Security)]
        private static extern int SecKeychainFindGenericPassword(IntPtr keychain, uint serviceLength, string service,
            uint accountLength, string account, out uint length, out IntPtr data, out IntPtr item);
        [DllImport(Security)]
        private static extern int SecKeychainAddGenericPassword(IntPtr keychain, uint serviceLength, string service,
            uint accountLength, string account, uint length, byte[] data, IntPtr item);
        [DllImport(Security)]
        private static extern int SecKeychainItemModifyAttributesAndData(IntPtr item, IntPtr attributes, uint length, byte[] data);
        [DllImport(Security)]
        private static extern int SecKeychainItemDelete(IntPtr item);
        [DllImport(Security)]
        private static extern int SecKeychainItemFreeContent(IntPtr attributes, IntPtr data);
        [DllImport("/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation")]
        private static extern void CFRelease(IntPtr item);

        private string Load() => Keychain(false, null);
        private void Save(string token) => Keychain(true, token);

        private string Keychain(bool write, string token)
        {
            uint size = (uint)Encoding.UTF8.GetByteCount(_key);
            int status = SecKeychainFindGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
                size, _key, out uint length, out IntPtr data, out IntPtr item);
            if (status == NotFound)
            {
                if (write && token != null)
                {
                    byte[] value = Encoding.UTF8.GetBytes(token);
                    Check(SecKeychainAddGenericPassword(IntPtr.Zero, (uint)Service.Length, Service,
                        size, _key, (uint)value.Length, value, IntPtr.Zero));
                }
                return null;
            }
            Check(status);
            try
            {
                if (!write)
                {
                    return Marshal.PtrToStringAnsi(data, (int)length);
                }
                if (token == null)
                {
                    Check(SecKeychainItemDelete(item));
                }
                else
                {
                    byte[] value = Encoding.UTF8.GetBytes(token);
                    Check(SecKeychainItemModifyAttributesAndData(item, IntPtr.Zero, (uint)value.Length, value));
                }
                return null;
            }
            finally
            {
                SecKeychainItemFreeContent(IntPtr.Zero, data);
                CFRelease(item);
            }
        }

        private static void Check(int status)
        {
            if (status != 0)
            {
                throw new ExternalException("Keychain operation failed.", status);
            }
        }
#elif UNITY_EDITOR_WIN || (UNITY_STANDALONE_WIN && !UNITY_EDITOR)
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct Credential
        {
            public uint Flags, Type;
            public string Target, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public uint Size;
            public IntPtr Data;
            public uint Persist, AttributeCount;
            public IntPtr Attributes;
            public string Alias, UserName;
        }

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredReadW(string key, uint type, uint flags, out IntPtr result);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredWriteW(ref Credential credential, uint flags);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool CredDeleteW(string key, uint type, uint flags);
        [DllImport("advapi32.dll")]
        private static extern void CredFree(IntPtr result);

        private string Load()
        {
            if (!CredReadW(_key, 1, 0, out IntPtr result))
            {
                if (Marshal.GetLastWin32Error() == 1168) return null;
                throw new ExternalException("Credential read failed.");
            }
            try
            {
                Credential value = Marshal.PtrToStructure<Credential>(result);
                return Marshal.PtrToStringUni(value.Data, (int)value.Size / 2);
            }
            finally
            {
                CredFree(result);
            }
        }

        private void Save(string token)
        {
            if (token == null)
            {
                if (!CredDeleteW(_key, 1, 0) && Marshal.GetLastWin32Error() != 1168)
                {
                    throw new ExternalException("Credential delete failed.");
                }
                return;
            }
            var value = new Credential
            {
                Type = 1, Target = _key, Persist = 2, UserName = "VaticanDefendor",
                Size = (uint)token.Length * 2, Data = Marshal.StringToCoTaskMemUni(token)
            };
            try
            {
                if (!CredWriteW(ref value, 0))
                {
                    throw new ExternalException("Credential write failed.");
                }
            }
            finally
            {
                Marshal.ZeroFreeCoTaskMemUnicode(value.Data);
            }
        }
#elif UNITY_ANDROID && !UNITY_EDITOR
        private string Load()
        {
            using var storage = new AndroidJavaClass("com.local.activecombat.RefreshTokens");
            return storage.CallStatic<string>("read", AndroidApplication.currentActivity, _key);
        }

        private void Save(string token)
        {
            using var storage = new AndroidJavaClass("com.local.activecombat.RefreshTokens");
            storage.CallStatic("write", AndroidApplication.currentActivity, _key, token ?? "");
        }
#elif UNITY_IOS && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int VDReadRefresh(string key, byte[] data, int capacity);
        [DllImport("__Internal")]
        private static extern int VDWriteRefresh(string key, string token);

        private string Load()
        {
            byte[] data = new byte[256];
            int length = VDReadRefresh(_key, data, data.Length);
            if (length < 0) throw new ExternalException("Keychain read failed.");
            return length == 0 ? null : Encoding.UTF8.GetString(data, 0, length);
        }

        private void Save(string token)
        {
            if (VDWriteRefresh(_key, token) != 0) throw new ExternalException("Keychain write failed.");
        }
#else
        private string Load() => null;
        private void Save(string token) => throw new PlatformNotSupportedException();
#endif
    }
}
