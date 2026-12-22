using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Data.Secrets;

/// <summary>macOS: Keychain pela API C do Security.framework (<c>SecItem*</c>), itens de senha genérica.</summary>
[SupportedOSPlatform("macos")]
internal sealed class KeychainSecretStore : ISecretStore
{
    private const string SecurityPath = "/System/Library/Frameworks/Security.framework/Security";
    private const string CoreFoundationPath = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const uint Utf8 = 0x08000100;
    private const int Success = 0;
    private const int ItemNotFound = -25300;
    private const int DuplicateItem = -25299;

    private static readonly Lazy<Constants> Names = new(Constants.Load);

    public bool IsAvailable => true;

    public Result<string?> Read(string key)
    {
        var names = Names.Value;
        using var query = Query(names, key, (names.ReturnData, names.True), (names.MatchLimit, names.MatchLimitOne));
        var status = SecItemCopyMatching(query.Handle, out var data);
        if (status == ItemNotFound)
            return (string?)null;
        if (status != Success)
            return Failure("ler", status);

        try
        {
            var length = (int)CFDataGetLength(data);
            var bytes = new byte[length];
            Marshal.Copy(CFDataGetBytePtr(data), bytes, 0, length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally
        {
            CFRelease(data);
        }
    }

    public Result Write(string key, string secret)
    {
        var names = Names.Value;
        using var value = CfObject.Data(Encoding.UTF8.GetBytes(secret));
        using var label = CfObject.String($"Csharp.Editor: {key}");
        using var add = Query(names, key, (names.ValueData, value.Handle), (names.Label, label.Handle));
        var status = SecItemAdd(add.Handle, IntPtr.Zero);
        if (status == DuplicateItem)
        {
            using var match = Query(names, key);
            using var changes = CfObject.Dictionary(names, (names.ValueData, value.Handle));
            status = SecItemUpdate(match.Handle, changes.Handle);
        }

        return status == Success ? Result.Success() : Failure("guardar", status);
    }

    public Result Delete(string key)
    {
        var names = Names.Value;
        using var query = Query(names, key);
        var status = SecItemDelete(query.Handle);
        return status is Success or ItemNotFound ? Result.Success() : Failure("apagar", status);
    }

    /// <summary>Dicionário de busca do item; o dicionário retém as chaves, que podem ser liberadas logo depois.</summary>
    private static CfObject Query(Constants names, string key, params (IntPtr Key, IntPtr Value)[] extra)
    {
        using var service = CfObject.String(SecretStores.Service);
        using var account = CfObject.String(key);
        return CfObject.Dictionary(names, [(names.Class, names.GenericPassword), (names.Service, service.Handle), (names.Account, account.Handle), .. extra]);
    }

    private static Error Failure(string action, int status) =>
        Error.Failure($"O Keychain não conseguiu {action} a senha (OSStatus {status}).", SecretStores.Unavailable);

    /// <summary>Referência do CoreFoundation, liberada no <see cref="Dispose"/>.</summary>
    private sealed class CfObject(IntPtr handle) : IDisposable
    {
        public IntPtr Handle => handle;

        public static CfObject String(string text) => new(CFStringCreateWithCString(IntPtr.Zero, Encoding.UTF8.GetBytes(text + '\0'), Utf8));

        public static CfObject Data(byte[] bytes) => new(CFDataCreate(IntPtr.Zero, bytes, bytes.Length));

        public static CfObject Dictionary(Constants names, params (IntPtr Key, IntPtr Value)[] pairs) =>
            new(CFDictionaryCreate(IntPtr.Zero, [.. pairs.Select(pair => pair.Key)], [.. pairs.Select(pair => pair.Value)], pairs.Length, names.KeyCallBacks, names.ValueCallBacks));

        public void Dispose()
        {
            if (handle != IntPtr.Zero)
                CFRelease(handle);
        }
    }

    private sealed record Constants(
        IntPtr Class,
        IntPtr GenericPassword,
        IntPtr Service,
        IntPtr Account,
        IntPtr Label,
        IntPtr ValueData,
        IntPtr ReturnData,
        IntPtr MatchLimit,
        IntPtr MatchLimitOne,
        IntPtr True,
        IntPtr KeyCallBacks,
        IntPtr ValueCallBacks)
    {
        public static Constants Load()
        {
            var security = NativeLibrary.Load(SecurityPath);
            var foundation = NativeLibrary.Load(CoreFoundationPath);
            static IntPtr Read(IntPtr library, string name) => Marshal.ReadIntPtr(NativeLibrary.GetExport(library, name));

            return new Constants(
                Read(security, "kSecClass"),
                Read(security, "kSecClassGenericPassword"),
                Read(security, "kSecAttrService"),
                Read(security, "kSecAttrAccount"),
                Read(security, "kSecAttrLabel"),
                Read(security, "kSecValueData"),
                Read(security, "kSecReturnData"),
                Read(security, "kSecMatchLimit"),
                Read(security, "kSecMatchLimitOne"),
                Read(foundation, "kCFBooleanTrue"),
                NativeLibrary.GetExport(foundation, "kCFTypeDictionaryKeyCallBacks"),
                NativeLibrary.GetExport(foundation, "kCFTypeDictionaryValueCallBacks"));
        }
    }

    [DllImport(SecurityPath)]
    private static extern int SecItemAdd(IntPtr attributes, IntPtr result);

    [DllImport(SecurityPath)]
    private static extern int SecItemCopyMatching(IntPtr query, out IntPtr result);

    [DllImport(SecurityPath)]
    private static extern int SecItemUpdate(IntPtr query, IntPtr attributesToUpdate);

    [DllImport(SecurityPath)]
    private static extern int SecItemDelete(IntPtr query);

    [DllImport(CoreFoundationPath)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, byte[] text, uint encoding);

    [DllImport(CoreFoundationPath)]
    private static extern IntPtr CFDataCreate(IntPtr allocator, byte[] bytes, nint length);

    [DllImport(CoreFoundationPath)]
    private static extern nint CFDataGetLength(IntPtr data);

    [DllImport(CoreFoundationPath)]
    private static extern IntPtr CFDataGetBytePtr(IntPtr data);

    [DllImport(CoreFoundationPath)]
    private static extern IntPtr CFDictionaryCreate(IntPtr allocator, IntPtr[] keys, IntPtr[] values, nint count, IntPtr keyCallBacks, IntPtr valueCallBacks);

    [DllImport(CoreFoundationPath)]
    private static extern void CFRelease(IntPtr handle);
}