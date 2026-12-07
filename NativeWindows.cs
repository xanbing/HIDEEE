using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowHider
{
    internal sealed class WindowTarget
    {
        internal IntPtr Handle { get; private set; }
        internal uint ThreadId { get; private set; }
        internal int ProcessId { get; private set; }
        internal long ProcessStart { get; private set; }
        internal string ProcessPath { get; private set; }
        internal string ProcessName { get; private set; }
        internal string ClassName { get; private set; }
        internal string Title { get; private set; }
        internal bool IsHidden { get; set; }

        internal WindowTarget(IntPtr handle, uint threadId, int processId, long processStart,
            string path, string name, string className, string title)
        {
            Handle = handle;
            ThreadId = threadId;
            ProcessId = processId;
            ProcessStart = processStart;
            ProcessPath = path;
            ProcessName = name;
            ClassName = className;
            Title = title;
        }

        internal bool IsSameWindow(WindowTarget other)
        {
            return Handle == other.Handle && ThreadId == other.ThreadId && ProcessId == other.ProcessId
                && (ProcessStart == 0 || other.ProcessStart == 0 || ProcessStart == other.ProcessStart)
                && ClassName == other.ClassName;
        }
    }

    internal static class NativeWindows
    {
        private const int GwlExStyle = -20;
        private const int WsExToolWindow = 0x80;
        private const int WsExAppWindow = 0x40000;
        private const int GwOwner = 4;
        private const int DwmwaCloaked = 14;
        private const int SwHide = 0;
        private const int SwShowMaximized = 3;
        private const int SwShowNa = 8;
        private const int SwShowMinNoActive = 7;
        private const uint ProcessQueryLimitedInformation = 0x1000;

        private sealed class ProcessInformation
        {
            internal string Path = "";
            internal string Name;
            internal long Start;
        }

        internal static List<WindowTarget> Enumerate(int ownProcessId)
        {
            var result = new List<WindowTarget>();
            var processes = new Dictionary<int, ProcessInformation>();
            IntPtr shellWindow = GetShellWindow();
            EnumWindows(delegate(IntPtr handle, IntPtr parameter)
            {
                if (handle == shellWindow || !IsWindowVisible(handle) || IsCloaked(handle))
                    return true;

                int processId;
                uint threadId = GetWindowThreadProcessId(handle, out processId);
                if (threadId == 0 || processId == ownProcessId)
                    return true;

                int extendedStyle = GetWindowLong(handle, GwlExStyle);
                if ((extendedStyle & WsExAppWindow) == 0 &&
                    ((extendedStyle & WsExToolWindow) != 0 || GetWindow(handle, GwOwner) != IntPtr.Zero))
                    return true;

                var title = new StringBuilder(4096);
                GetWindowText(handle, title, title.Capacity);
                if (String.IsNullOrWhiteSpace(title.ToString()))
                    return true;

                result.Add(Describe(handle, threadId, processId, processes, title.ToString()));
                return true;
            }, IntPtr.Zero);
            return result;
        }

        internal static List<WindowTarget> OwnedWindows(ICollection<IntPtr> owners)
        {
            var result = new List<WindowTarget>();
            var processes = new Dictionary<int, ProcessInformation>();
            var ownerSet = new HashSet<IntPtr>(owners);
            EnumWindows(delegate(IntPtr handle, IntPtr parameter)
            {
                if (!IsWindowVisible(handle) || ownerSet.Contains(handle))
                    return true;

                IntPtr owner = GetWindow(handle, GwOwner);
                for (int depth = 0; owner != IntPtr.Zero && depth < 64; depth++)
                {
                    if (ownerSet.Contains(owner))
                    {
                        int processId;
                        uint threadId = GetWindowThreadProcessId(handle, out processId);
                        if (threadId != 0)
                            result.Add(Describe(handle, threadId, processId, processes, ""));
                        break;
                    }
                    owner = GetWindow(owner, GwOwner);
                }
                return true;
            }, IntPtr.Zero);
            return result;
        }

        private static WindowTarget Describe(IntPtr handle, uint threadId, int processId,
            Dictionary<int, ProcessInformation> processes, string title)
        {
            ProcessInformation process;
            if (!processes.TryGetValue(processId, out process))
            {
                process = ReadProcess(processId);
                processes.Add(processId, process);
            }
            return new WindowTarget(handle, threadId, processId, process.Start, process.Path, process.Name,
                ReadClassName(handle), title);
        }

        private static string ReadClassName(IntPtr handle)
        {
            var unparsed = new StringBuilder(256);
            GetClassName(handle, unparsed, unparsed.Capacity);
            string name = unparsed.ToString();
            // A WinForms class name has a per-process AppDomain suffix.
            int suffix = name.IndexOf(".app.", StringComparison.Ordinal);
            return name.StartsWith("WindowsForms", StringComparison.Ordinal) && suffix >= 0
                ? name.Substring(0, suffix) : name;
        }

        private static ProcessInformation ReadProcess(int processId)
        {
            var result = new ProcessInformation();
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle != IntPtr.Zero)
            {
                try
                {
                    int size = 1024;
                    var value = new StringBuilder(size);
                    if (QueryFullProcessImageName(handle, 0, value, ref size))
                    {
                        result.Path = value.ToString();
                        result.Name = Path.GetFileNameWithoutExtension(result.Path);
                    }
                    long creation, exit, kernel, user;
                    if (GetProcessTimes(handle, out creation, out exit, out kernel, out user))
                        result.Start = creation;
                }
                finally { CloseHandle(handle); }
            }

            if (String.IsNullOrEmpty(result.Name))
            {
                try
                {
                    using (Process process = Process.GetProcessById(processId))
                        result.Name = process.ProcessName;
                }
                catch (ArgumentException) { result.Name = "PID " + processId; }
                catch (InvalidOperationException) { result.Name = "PID " + processId; }
                catch (System.ComponentModel.Win32Exception) { result.Name = "PID " + processId; }
            }
            return result;
        }

        internal static bool StillExists(WindowTarget target)
        {
            int processId;
            if (GetWindowThreadProcessId(target.Handle, out processId) != target.ThreadId || processId != target.ProcessId)
                return false;
            return ReadClassName(target.Handle) == target.ClassName
                && (target.ProcessStart == 0 || ReadProcessStart(processId) == target.ProcessStart);
        }

        internal static long ReadProcessStart(int processId)
        {
            IntPtr handle = OpenProcess(ProcessQueryLimitedInformation, false, processId);
            if (handle == IntPtr.Zero)
                return 0;
            try
            {
                long creation, exit, kernel, user;
                return GetProcessTimes(handle, out creation, out exit, out kernel, out user) ? creation : 0;
            }
            finally { CloseHandle(handle); }
        }

        private static bool IsCloaked(IntPtr handle)
        {
            int cloaked;
            return DwmGetWindowAttribute(handle, DwmwaCloaked, out cloaked, sizeof(int)) == 0 && cloaked != 0;
        }

        internal static bool Hide(IntPtr handle)
        {
            return ShowWindowAsync(handle, SwHide);
        }

        internal static bool Show(IntPtr handle, bool wasMinimized, bool wasMaximized)
        {
            if (wasMinimized)
                return ShowWindowAsync(handle, SwShowMinNoActive);
            return ShowWindowAsync(handle, wasMaximized ? SwShowMaximized : SwShowNa);
        }

        private delegate bool EnumWindowProc(IntPtr handle, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowProc callback, IntPtr parameter);

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetWindow(IntPtr handle, int command);

        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr handle, int index);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr handle, StringBuilder className, int maxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetWindowText(IntPtr handle, StringBuilder text, int maxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr handle, out int processId);

        [DllImport("user32.dll")]
        internal static extern bool IsWindowVisible(IntPtr handle);

        [DllImport("user32.dll")]
        internal static extern bool IsIconic(IntPtr handle);

        [DllImport("user32.dll")]
        internal static extern bool IsZoomed(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool ShowWindowAsync(IntPtr handle, int command);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr handle, int attribute, out int value, int size);

        [DllImport("kernel32.dll")]
        private static extern IntPtr OpenProcess(uint access, bool inherit, int processId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int size);

        [DllImport("kernel32.dll")]
        private static extern bool GetProcessTimes(IntPtr process, out long creation, out long exit, out long kernel, out long user);

        [DllImport("kernel32.dll")]
        private static extern bool CloseHandle(IntPtr handle);
    }
}
