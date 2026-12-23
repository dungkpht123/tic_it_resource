using System.Runtime.InteropServices;

public static class UserPrompt
{
    public static void Show()
    {
        var exe = Path.Combine(AppContext.BaseDirectory, "Agent.Prompt.exe");
        if (!File.Exists(exe)) return;
        foreach (var sessionId in ActiveSessionIds())
            StartInSession(sessionId, exe);
    }

    private static void StartInSession(uint sessionId, string exe)
    {
        if (!WTSQueryUserToken(sessionId, out var token)) return;
        try
        {
            if (!DuplicateTokenEx(token, 0x02000000, IntPtr.Zero, 2, 1, out var primary)) return;
            try
            {
                var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = @"winsta0\default" };
                var command = "\"" + exe + "\"";
                if (!CreateProcessAsUser(primary, null, command, IntPtr.Zero, IntPtr.Zero, false, 0x00000010, IntPtr.Zero, null, ref si, out var pi))
                    return;
                CloseHandle(pi.hThread);
                CloseHandle(pi.hProcess);
            }
            finally { CloseHandle(primary); }
        }
        finally { CloseHandle(token); }
    }

    private static IEnumerable<uint> ActiveSessionIds()
    {
        var ids = new List<uint>();
        if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out var memory, out var count)) return ids;
        try
        {
            var size = Marshal.SizeOf<WTS_SESSION_INFO>();
            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WTS_SESSION_INFO>(memory + i * size);
                if (info.State == 0) ids.Add(info.SessionId);
            }
        }
        finally { WTSFreeMemory(memory); }
        return ids;
    }

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr sessionInfo, out int count);

    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSQueryUserToken(uint sessionId, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool DuplicateTokenEx(IntPtr existing, uint access, IntPtr attributes, int impersonation, int tokenType, out IntPtr primary);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CreateProcessAsUser(IntPtr token, string? application, string command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string? directory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [StructLayout(LayoutKind.Sequential)]
    private struct WTS_SESSION_INFO
    {
        public uint SessionId;
        public IntPtr WinStationName;
        public int State;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb;
        public string? lpReserved;
        public string? lpDesktop;
        public string? lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION
    {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }
}
