using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Manda arquivos e pastas para a Lixeira do sistema, de onde dá para recuperar.</summary>
internal interface IFileTrash
{
    Task<Result> MoveToTrashAsync(string path, CancellationToken cancellationToken);
}

/// <summary>
/// Lixeira nativa: <c>NSFileManager</c> no macOS, a Lixeira do Windows e o <c>gio trash</c> no Linux.
/// Nunca apaga de vez: se a Lixeira não estiver disponível, devolve erro e o item fica onde está.
/// </summary>
internal sealed class SystemFileTrash : IFileTrash
{
    private const string Unavailable = "trash_unavailable";

    public Task<Result> MoveToTrashAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!File.Exists(path) && !Directory.Exists(path))
                return Result.Fail(Error.NotFound($"{Path.GetFileName(path)} não existe mais.", "trash_not_found"));

            if (OperatingSystem.IsMacOS())
                return MacTrash.Move(path);

            if (OperatingSystem.IsWindows())
                return WindowsTrash(path);

            return LinuxTrash(path);
        }, cancellationToken);

    private static Result WindowsTrash(string path)
    {
        if (!OperatingSystem.IsWindows())
            return Result.Fail(Error.Unavailable("Lixeira indisponível neste sistema.", Unavailable));

        try
        {
            if (Directory.Exists(path))
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
            else
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(path, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);

            return Result.Success();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            return Result.Fail(Error.Unavailable($"Não foi possível mover {Path.GetFileName(path)} para a Lixeira: {exception.Message}", Unavailable));
        }
    }

    private static Result LinuxTrash(string path)
    {
        var start = new ProcessStartInfo("gio") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var argument in (string[])["trash", "--", path])
            start.ArgumentList.Add(argument);

        try
        {
            using var process = Process.Start(start);
            if (process is null)
                return Result.Fail(Error.Unavailable("Lixeira indisponível: o comando gio não abriu.", Unavailable));

            var error = process.StandardError.ReadToEnd();
            process.WaitForExit();
            return process.ExitCode == 0
                ? Result.Success()
                : Result.Fail(Error.Unavailable($"Não foi possível mover {Path.GetFileName(path)} para a Lixeira: {error.Trim()}", Unavailable));
        }
        catch (Win32Exception)
        {
            return Result.Fail(Error.Unavailable("Lixeira indisponível: instale o gio (pacote glib) para usar a Lixeira.", Unavailable));
        }
    }

    /// <summary>
    /// <c>[[NSFileManager defaultManager] trashItemAtURL:resultingItemURL:error:]</c> pelo runtime do Objective-C.
    /// Só tipos blitáveis na fronteira, então não há marshalling em tempo de execução (NativeAOT).
    /// </summary>
    private static class MacTrash
    {
        private const string ObjC = "/usr/lib/libobjc.A.dylib";

        public static Result Move(string path)
        {
            var pool = objc_autoreleasePoolPush();
            try
            {
                var manager = SendIntPtr(Class("NSFileManager"), Selector("defaultManager"));
                var nsPath = Utf8String(path);
                var url = SendIntPtr(Class("NSURL"), Selector("fileURLWithPath:"), nsPath);
                var moved = SendTrash(manager, Selector("trashItemAtURL:resultingItemURL:error:"), url, IntPtr.Zero, out var error);
                if (moved != 0)
                    return Result.Success();

                var reason = error == IntPtr.Zero ? "erro desconhecido" : ToManaged(SendIntPtr(error, Selector("localizedDescription")));
                return Result.Fail(Error.Unavailable($"Não foi possível mover {Path.GetFileName(path)} para a Lixeira: {reason}", Unavailable));
            }
            finally
            {
                objc_autoreleasePoolPop(pool);
            }
        }

        private static IntPtr Class(string name) => WithUtf8(name, objc_getClass);

        private static IntPtr Selector(string name) => WithUtf8(name, sel_registerName);

        private static IntPtr Utf8String(string text) =>
            WithUtf8(text, utf8 => SendIntPtr(Class("NSString"), Selector("stringWithUTF8String:"), utf8));

        private static string ToManaged(IntPtr nsString) =>
            nsString == IntPtr.Zero ? "erro desconhecido" : Marshal.PtrToStringUTF8(SendIntPtr(nsString, Selector("UTF8String"))) ?? "erro desconhecido";

        private static IntPtr WithUtf8(string text, Func<IntPtr, IntPtr> use)
        {
            var utf8 = Marshal.StringToCoTaskMemUTF8(text);
            try
            {
                return use(utf8);
            }
            finally
            {
                Marshal.FreeCoTaskMem(utf8);
            }
        }

        [DllImport(ObjC)]
        private static extern IntPtr objc_getClass(IntPtr name);

        [DllImport(ObjC)]
        private static extern IntPtr sel_registerName(IntPtr name);

        [DllImport(ObjC)]
        private static extern IntPtr objc_autoreleasePoolPush();

        [DllImport(ObjC)]
        private static extern void objc_autoreleasePoolPop(IntPtr pool);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendIntPtr(IntPtr receiver, IntPtr selector);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern IntPtr SendIntPtr(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(ObjC, EntryPoint = "objc_msgSend")]
        private static extern byte SendTrash(IntPtr receiver, IntPtr selector, IntPtr url, IntPtr resultingUrl, out IntPtr error);
    }
}