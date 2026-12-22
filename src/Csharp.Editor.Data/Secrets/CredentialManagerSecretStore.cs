using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Data.Secrets;

/// <summary>Windows: Credential Manager (<c>CredWriteW</c>, <c>CredReadW</c>, <c>CredDeleteW</c>), credencial genérica.</summary>
[SupportedOSPlatform("windows")]
internal sealed class CredentialManagerSecretStore : ISecretStore
{
    private const int GenericType = 1;
    private const int PersistLocalMachine = 2;
    private const int NotFound = 1168;

    public bool IsAvailable => true;

    public Result<string?> Read(string key)
    {
        if (!CredRead(Target(key), GenericType, 0, out var pointer))
        {
            var error = Marshal.GetLastPInvokeError();
            return error == NotFound ? (string?)null : Failure("ler", error);
        }

        try
        {
            var credential = Marshal.PtrToStructure<Credential>(pointer);
            if (credential.CredentialBlobSize == 0 || credential.CredentialBlob == IntPtr.Zero)
                return string.Empty;

            var bytes = new byte[credential.CredentialBlobSize];
            Marshal.Copy(credential.CredentialBlob, bytes, 0, bytes.Length);
            return Encoding.Unicode.GetString(bytes);
        }
        finally
        {
            CredFree(pointer);
        }
    }

    public Result Write(string key, string secret)
    {
        var bytes = Encoding.Unicode.GetBytes(secret);
        var blob = Marshal.AllocHGlobal(Math.Max(1, bytes.Length));
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = GenericType,
                TargetName = Target(key),
                CredentialBlobSize = bytes.Length,
                CredentialBlob = blob,
                Persist = PersistLocalMachine,
                UserName = key,
            };
            return CredWrite(ref credential, 0) ? Result.Success() : Failure("guardar", Marshal.GetLastPInvokeError());
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length);
            Marshal.FreeHGlobal(blob);
            Array.Clear(bytes);
        }
    }

    public Result Delete(string key)
    {
        if (CredDelete(Target(key), GenericType, 0))
            return Result.Success();

        var error = Marshal.GetLastPInvokeError();
        return error == NotFound ? Result.Success() : Failure("apagar", error);
    }

    private static string Target(string key) => $"{SecretStores.Service}:{key}";

    private static Error Failure(string action, int error) =>
        Error.Failure($"O Credential Manager não conseguiu {action} a senha (erro {error}).", SecretStores.Unavailable);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32", SetLastError = true)]
    private static extern void CredFree(IntPtr buffer);
}