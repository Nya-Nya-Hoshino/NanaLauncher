using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using FufuLauncher.Helpers;

namespace FufuLauncher.Services;

public sealed record PluginInjectionLaunchResult(
    bool Success,
    int ProcessId,
    string ErrorMessage,
    IReadOnlyList<string> InjectedDlls);

/// <summary>
/// Managed fallback injector. It starts the target suspended, loads every planned DLL with
/// CreateRemoteThread(LoadLibraryW), verifies the remote module list and only then resumes the game.
/// It is used when the optional Fufu Launcher.dll helper is absent or rejected.
/// </summary>
public static class PluginInjectionRuntime
{
    private const uint CreateSuspended = 0x00000004;
    private const uint MemCommit = 0x00001000;
    private const uint MemReserve = 0x00002000;
    private const uint MemRelease = 0x00008000;
    private const uint PageReadWrite = 0x04;
    private const uint WaitObject0 = 0;
    private const uint WaitTimeout = 0x102;
    private const uint LoadTimeoutMilliseconds = 15000;
    private const uint SnapshotModules = 0x00000008 | 0x00000010;

    public static PluginInjectionLaunchResult LaunchAndInject(
        string gameExePath,
        string arguments,
        string pluginsDirectory,
        string? gameVersion = null,
        bool ignoreVersionRestriction = false)
    {
        if (!PortableExecutableInspector.IsX64Executable(gameExePath, out var exeError))
        {
            return Fail($"游戏可执行文件无效：{exeError}");
        }

        var plan = PluginInjectionPlanService.Build(pluginsDirectory, gameVersion, ignoreVersionRestriction);
        if (!plan.IsValid)
        {
            return Fail("插件注入计划无效：" + string.Join("；", plan.Errors));
        }

        if (!plan.HasEntries)
        {
            return Fail("没有可注入的已启用插件。");
        }

        try
        {
            var machine = Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE") ?? "AMD64";
            if (!machine.Equals("AMD64", StringComparison.OrdinalIgnoreCase))
            {
                return Fail("当前启动器进程必须是 x64，才能注入 x64 游戏。");
            }

            return Launch(gameExePath, arguments, plan);
        }
        catch (Exception ex)
        {
            return Fail("注入失败：" + ex.Message);
        }
    }

    private static PluginInjectionLaunchResult Launch(string gameExePath, string arguments,
        PluginInjectionPlan plan)
    {
        var startup = new StartupInfo { cb = (uint)Marshal.SizeOf<StartupInfo>() };
        var commandLine = new StringBuilder(gameExePath.Length + arguments.Length + 4);
        commandLine.Append(GameLauncherService.QuoteArgument(gameExePath, forceQuotes: true));
        if (!string.IsNullOrWhiteSpace(arguments)) commandLine.Append(' ').Append(arguments);

        var currentDirectory = Path.GetDirectoryName(gameExePath) ??
                               throw new InvalidOperationException("无法确定游戏目录。");
        if (!CreateProcessW(gameExePath, commandLine, IntPtr.Zero, IntPtr.Zero, false, CreateSuspended,
                IntPtr.Zero, currentDirectory, ref startup, out var process))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "CreateProcessW 失败");
        }

        var injected = new List<string>(plan.Entries.Count);
        var resumed = false;
        try
        {
            uint pid = process.dwProcessId;
            foreach (var entry in plan.Entries)
            {
                var dllPath = Path.GetFullPath(entry.DllPath);
                InjectOne(process.hProcess, pid, dllPath);
                injected.Add(Path.GetFileName(dllPath));
            }

            var resumeResult = ResumeThread(process.hThread);
            if (resumeResult == uint.MaxValue)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "ResumeThread 失败");
            }

            resumed = true;
            return new PluginInjectionLaunchResult(true, unchecked((int)pid), string.Empty, injected);
        }
        catch
        {
            if (!resumed)
            {
                try
                {
                    TerminateProcess(process.hProcess, 1);
                }
                catch (Exception)
                {
                }
            }

            throw;
        }
        finally
        {
            CloseHandle(process.hThread);
            CloseHandle(process.hProcess);
        }
    }

    private static void InjectOne(IntPtr processHandle, uint processId, string dllPath)
    {
        var bytes = Encoding.Unicode.GetBytes(dllPath + "\0");
        var remotePath = VirtualAllocEx(processHandle, IntPtr.Zero, (UIntPtr)bytes.Length,
            MemCommit | MemReserve, PageReadWrite);
        if (remotePath == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "VirtualAllocEx 失败");
        }

        var thread = IntPtr.Zero;
        try
        {
            if (!WriteProcessMemory(processHandle, remotePath, bytes, (UIntPtr)bytes.Length, out var written) ||
                written != (UIntPtr)bytes.Length)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "WriteProcessMemory 失败");
            }

            var kernel32 = GetModuleHandleW("kernel32.dll");
            var loadLibrary = kernel32 == IntPtr.Zero
                ? IntPtr.Zero
                : GetProcAddress(kernel32, "LoadLibraryW");
            if (loadLibrary == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "无法解析 LoadLibraryW");
            }

            thread = CreateRemoteThread(processHandle, IntPtr.Zero, UIntPtr.Zero, loadLibrary, remotePath,
                0, out _);
            if (thread == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), $"CreateRemoteThread 失败：{dllPath}");
            }

            var wait = WaitForSingleObject(thread, LoadTimeoutMilliseconds);
            if (wait == WaitTimeout)
            {
                throw new TimeoutException($"LoadLibraryW 超时：{Path.GetFileName(dllPath)}");
            }

            if (wait != WaitObject0)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "等待注入线程失败");
            }

            if (!GetExitCodeThread(thread, out var exitCode) || exitCode == 0)
            {
                throw new InvalidOperationException(
                    $"LoadLibraryW 返回失败：{Path.GetFileName(dllPath)}，Win32={Marshal.GetLastWin32Error()}");
            }

            var loaded = IsModuleLoaded(processId, Path.GetFileName(dllPath));
            if (loaded == false)
            {
                throw new InvalidOperationException(
                    $"注入线程已结束但目标进程未加载模块：{Path.GetFileName(dllPath)}");
            }
        }
        finally
        {
            if (thread != IntPtr.Zero) CloseHandle(thread);
            VirtualFreeEx(processHandle, remotePath, UIntPtr.Zero, MemRelease);
        }
    }

    private static bool? IsModuleLoaded(uint processId, string moduleName)
    {
        var snapshot = CreateToolhelp32Snapshot(SnapshotModules, processId);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1))
        {
            return null;
        }

        try
        {
            var entry = new ModuleEntry32
            {
                dwSize = (uint)Marshal.SizeOf<ModuleEntry32>()
            };
            if (!Module32FirstW(snapshot, ref entry)) return false;
            do
            {
                if (string.Equals(entry.szModule, moduleName, StringComparison.OrdinalIgnoreCase)) return true;
            } while (Module32NextW(snapshot, ref entry));

            return false;
        }
        finally
        {
            CloseHandle(snapshot);
        }
    }

    private static PluginInjectionLaunchResult Fail(string message) =>
        new(false, 0, message, Array.Empty<string>());

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct StartupInfo
    {
        public uint cb;
        public IntPtr lpReserved;
        public IntPtr lpDesktop;
        public IntPtr lpTitle;
        public int dwX;
        public int dwY;
        public int dwXSize;
        public int dwYSize;
        public int dwXCountChars;
        public int dwYCountChars;
        public int dwFillAttribute;
        public uint dwFlags;
        public short wShowWindow;
        public short cbReserved2;
        public IntPtr lpReserved2;
        public IntPtr hStdInput;
        public IntPtr hStdOutput;
        public IntPtr hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInformation
    {
        public IntPtr hProcess;
        public IntPtr hThread;
        public uint dwProcessId;
        public uint dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ModuleEntry32
    {
        public uint dwSize;
        public uint th32ModuleID;
        public uint th32ProcessID;
        public uint GlblcntUsage;
        public uint ProccntUsage;
        public IntPtr modBaseAddr;
        public uint modBaseSize;
        public IntPtr hModule;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szModule;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szExePath;
    }

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateProcessW(string? lpApplicationName, StringBuilder lpCommandLine,
        IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, [MarshalAs(UnmanagedType.Bool)] bool inheritHandles,
        uint creationFlags, IntPtr environment, string currentDirectory, ref StartupInfo startupInfo,
        out ProcessInformation processInformation);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, UIntPtr size,
        uint allocationType, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, UIntPtr size, uint freeType);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WriteProcessMemory(IntPtr process, IntPtr baseAddress, byte[] buffer,
        UIntPtr size, out UIntPtr bytesWritten);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern IntPtr GetModuleHandleW(string moduleName);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Ansi, ExactSpelling = true,
        BestFitMapping = false, ThrowOnUnmappableChar = true)]
    private static extern IntPtr GetProcAddress(IntPtr module, string procName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateRemoteThread(IntPtr process, IntPtr threadAttributes, UIntPtr stackSize,
        IntPtr startAddress, IntPtr parameter, uint creationFlags, out uint threadId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetExitCodeThread(IntPtr thread, out uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint ResumeThread(IntPtr thread);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(IntPtr process, uint exitCode);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Module32FirstW(IntPtr snapshot, ref ModuleEntry32 entry);

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Module32NextW(IntPtr snapshot, ref ModuleEntry32 entry);
}
