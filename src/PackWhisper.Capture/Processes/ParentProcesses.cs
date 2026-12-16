using System.Runtime.InteropServices;

namespace PackWhisper.Capture.Processes;

/// <summary>Finds the parent process of a process id with a Toolhelp snapshot (Windows only; other systems return null).</summary>
internal static class ParentProcesses
{
    private const uint Th32csSnapProcess = 0x2;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ProcessEntry32
    {
        public uint Size;
        public uint Usage;
        public uint ProcessId;
        public IntPtr DefaultHeapId;
        public uint ModuleId;
        public uint Threads;
        public uint ParentProcessId;
        public int PriorityClassBase;
        public uint Flags;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string ExeFile;
    }

    [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr CreateToolhelp32Snapshot(uint flags, uint processId);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32First(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern bool Process32Next(IntPtr snapshot, ref ProcessEntry32 entry);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);

    /// <summary>Process id to parent process id for every running process.</summary>
    public static IReadOnlyDictionary<int, int> Snapshot()
    {
        var map = new Dictionary<int, int>();
        if (!OperatingSystem.IsWindows()) return map;
        var snapshot = CreateToolhelp32Snapshot(Th32csSnapProcess, 0);
        if (snapshot == IntPtr.Zero || snapshot == new IntPtr(-1)) return map;
        try
        {
            var entry = new ProcessEntry32 { Size = (uint)Marshal.SizeOf<ProcessEntry32>() };
            for (var ok = Process32First(snapshot, ref entry); ok; ok = Process32Next(snapshot, ref entry))
                map[(int)entry.ProcessId] = (int)entry.ParentProcessId;
        }
        finally { CloseHandle(snapshot); }
        return map;
    }

    /// <summary>"chrome.exe ← explorer.exe ← userinit.exe": the process followed by up to <paramref name="depth"/> ancestors.</summary>
    public static string? Chain(int pid, IReadOnlyDictionary<int, int> parents, Func<int, string?> nameOf, int depth = 3)
    {
        var names = new List<string>();
        var seen = new HashSet<int> { pid };
        var current = pid;
        for (var i = 0; i < depth && parents.TryGetValue(current, out var parent) && parent > 4 && seen.Add(parent); i++)
        {
            var name = nameOf(parent);
            if (name is null) break;
            names.Add(name);
            current = parent;
        }

        return names.Count == 0 ? null : string.Join(" ← ", names);
    }
}
