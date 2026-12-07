using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace WindowHider
{
    internal sealed class TrayIconTarget
    {
        internal string Key { get; private set; }
        internal string DisplayName { get; private set; }
        internal string ProcessName { get; private set; }
        internal int ProcessId { get; private set; }
        internal bool IsHidden { get; private set; }
        internal bool IsOwn { get; private set; }

        internal TrayIconTarget(string key, string displayName, string processName, int processId,
            bool isHidden, bool isOwn)
        {
            Key = key;
            DisplayName = displayName;
            ProcessName = processName;
            ProcessId = processId;
            IsHidden = isHidden;
            IsOwn = isOwn;
        }
    }

    internal sealed class TrayIconController : IDisposable
    {
        private const uint ModifyIcon = 1;
        private const uint StateFlag = 0x08;
        private const uint GuidFlag = 0x20;
        private const uint HiddenState = 0x01;
        private static readonly Guid TrayNotifyClass = new Guid("25DEAD04-1EAC-4911-9E3A-AD0A4AB560FD");
        private readonly Dictionary<string, IconEntry> hiddenIcons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);
        private readonly int currentProcessId = GetCurrentProcessId();
        private IconEntry hiddenOwnIcon;
        private int shellProcess;

        public int HiddenIconCount { get { return hiddenIcons.Count; } }
        public bool HasHiddenIcons { get { return HiddenIconCount != 0; } }
        public bool LastHideHadErrors { get; private set; }
        public bool LastEnumerationSucceeded { get; private set; }
        internal bool OwnIconHidden { get { return hiddenOwnIcon != null; } }

        public IList<TrayIconTarget> EnumerateIcons(int ownProcessId)
        {
            Dictionary<string, IconEntry> liveIcons;
            LastEnumerationSucceeded = ScanIcons(ownProcessId, out liveIcons);
            var result = new List<TrayIconTarget>();
            foreach (IconEntry icon in liveIcons.Values)
                result.Add(icon.ToTarget(false));
            foreach (IconEntry icon in hiddenIcons.Values)
            {
                if (icon.ProcessId != ownProcessId)
                    result.Add(icon.ToTarget(true));
            }
            result.Sort(delegate(TrayIconTarget left, TrayIconTarget right)
            {
                int name = StringComparer.CurrentCultureIgnoreCase.Compare(left.DisplayName, right.DisplayName);
                return name == 0 ? StringComparer.Ordinal.Compare(left.Key, right.Key) : name;
            });
            return result;
        }

        public int HideSelected(ICollection<string> selectedKeys)
        {
            LastHideHadErrors = false;
            if (selectedKeys.Count == 0)
                return 0;

            Dictionary<string, IconEntry> liveIcons;
            if (!ScanIcons(currentProcessId, out liveIcons))
            {
                LastHideHadErrors = true;
                return 0;
            }

            int count = 0;
            foreach (string key in selectedKeys)
            {
                IconEntry icon;
                if (String.IsNullOrEmpty(key) || !liveIcons.TryGetValue(key, out icon) || !IsSameOwner(icon))
                    continue;

                if (!SetHiddenState(icon.Identity, true))
                {
                    LastHideHadErrors = true;
                    continue;
                }

                hiddenIcons[key] = icon;
                liveIcons.Remove(key);
                count++;
            }
            return count;
        }

        internal bool TryHideOwnIcon(string tooltip)
        {
            List<IconSnapshotEntry> snapshot;
            if (!RefreshShellProcess())
                return false;
            if (OwnIconHidden)
                return true;
            if (!TryGetIcons(out snapshot))
                return false;

            foreach (IconSnapshotEntry item in snapshot)
            {
                if (!String.Equals(tooltip, item.Tooltip, StringComparison.Ordinal))
                    continue;
                int processId;
                uint threadId = GetWindowThreadProcessId(item.Identity.Window, out processId);
                if (threadId == 0 || processId != currentProcessId)
                    continue;
                if (!SetHiddenState(item.Identity, true))
                    return false;
                hiddenOwnIcon = new IconEntry(item, processId, threadId, NativeWindows.ReadProcessStart(processId));
                return true;
            }
            return false;
        }

        internal bool TryRestoreOwnIcon()
        {
            if (!OwnIconHidden)
                return true;
            if (!RefreshShellProcess())
                return false;
            if (OwnIconHidden && IsSameOwner(hiddenOwnIcon) && !SetHiddenState(hiddenOwnIcon.Identity, false))
                return false;
            hiddenOwnIcon = null;
            return true;
        }

        internal void ForgetOwnIcon()
        {
            hiddenOwnIcon = null;
        }

        public int Restore()
        {
            if (!HasHiddenIcons || !RefreshShellProcess())
                return 0;

            int count = 0;
            foreach (IconEntry icon in new List<IconEntry>(hiddenIcons.Values))
            {
                if (!IsSameOwner(icon))
                {
                    hiddenIcons.Remove(icon.Key);
                    continue;
                }

                if (SetHiddenState(icon.Identity, false))
                {
                    hiddenIcons.Remove(icon.Key);
                    count++;
                }
            }
            return count;
        }

        public void Dispose()
        {
            Restore();
            TryRestoreOwnIcon();
        }

        private bool RefreshShellProcess()
        {
            int current;
            GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out current);
            // Explorer forgets the notification icons when it exits.
            if (current != 0 && shellProcess != current)
            {
                hiddenIcons.Clear();
                hiddenOwnIcon = null;
                shellProcess = current;
            }
            return current != 0;
        }

        private bool ScanIcons(int ownProcessId, out Dictionary<string, IconEntry> liveIcons)
        {
            liveIcons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);
            foreach (IconEntry icon in new List<IconEntry>(hiddenIcons.Values))
            {
                if (!IsSameOwner(icon))
                    hiddenIcons.Remove(icon.Key);
            }

            List<IconSnapshotEntry> snapshot;
            if (!RefreshShellProcess() || !TryGetIcons(out snapshot))
                return false;

            var processStarts = new Dictionary<int, long>();
            foreach (IconSnapshotEntry entry in snapshot)
            {
                int processId;
                uint threadId = GetWindowThreadProcessId(entry.Identity.Window, out processId);
                if (threadId == 0 || processId == ownProcessId || processId == currentProcessId)
                    continue;

                long processStart;
                if (!processStarts.TryGetValue(processId, out processStart))
                {
                    processStart = NativeWindows.ReadProcessStart(processId);
                    processStarts.Add(processId, processStart);
                }

                var icon = new IconEntry(entry, processId, threadId, processStart);
                liveIcons[icon.Key] = icon;
                // An application can set its tray icon visible again while the hide is active.
                hiddenIcons.Remove(icon.Key);
            }
            return true;
        }

        private static bool IsSameOwner(IconEntry icon)
        {
            int processId;
            return GetWindowThreadProcessId(icon.Identity.Window, out processId) == icon.ThreadId
                && processId == icon.ProcessId
                && (icon.ProcessStart == 0 || NativeWindows.ReadProcessStart(processId) == icon.ProcessStart);
        }

        private static string GetProcessName(string executablePath, int processId)
        {
            try
            {
                string name = Path.GetFileNameWithoutExtension(executablePath);
                if (!String.IsNullOrWhiteSpace(name))
                    return name;

                using (Process process = Process.GetProcessById(processId))
                    return process.ProcessName;
            }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            return "进程 " + processId;
        }

        private static bool TryGetIcons(out List<IconSnapshotEntry> icons)
        {
            // Explorer's callback enumerates active icons, including the overflow area.
            // Items that already have NIS_HIDDEN are omitted on compatible shells.
            icons = null;
            object instance = null;
            try
            {
                instance = Activator.CreateInstance(Type.GetTypeFromCLSID(TrayNotifyClass, true));
                ITrayNotify tray = instance as ITrayNotify;
                if (tray == null)
                    return false;

                IconSnapshot snapshot = new IconSnapshot();
                uint cookie;
                if (tray.RegisterCallback(snapshot, out cookie) < 0)
                    return false;

                icons = snapshot.Finish();
                return tray.UnregisterCallback(cookie) >= 0;
            }
            catch (COMException)
            {
                return false;
            }
            finally
            {
                if (instance != null && Marshal.IsComObject(instance))
                    Marshal.ReleaseComObject(instance);
            }
        }

        private static bool SetHiddenState(IconIdentity icon, bool hidden)
        {
            // Only update the hidden-state bit. Keep the icon and Explorer preferences intact.
            var data = new NotifyIconData
            {
                Size = (uint)Marshal.SizeOf(typeof(NotifyIconData)),
                Window = icon.Window,
                Id = icon.Id,
                Flags = StateFlag | (icon.Guid == Guid.Empty ? 0 : GuidFlag),
                State = hidden ? HiddenState : 0,
                StateMask = HiddenState,
                Guid = icon.Guid
            };
            return Shell_NotifyIcon(ModifyIcon, ref data);
        }

        private struct IconIdentity
        {
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }

        private sealed class IconEntry
        {
            internal readonly IconIdentity Identity;
            internal readonly string Key;
            internal readonly int ProcessId;
            internal readonly uint ThreadId;
            internal readonly long ProcessStart;
            private readonly string displayName;
            private readonly string processName;

            internal IconEntry(IconSnapshotEntry item, int processId, uint threadId, long processStart)
            {
                Identity = item.Identity;
                ProcessId = processId;
                ThreadId = threadId;
                ProcessStart = processStart;
                Key = String.Format(CultureInfo.InvariantCulture, "{0}:{1:X}:{2:X}:{3:X}:{4:X}:{5:N}",
                    processId, processStart, threadId, Identity.Window.ToInt64(), Identity.Id, Identity.Guid);
                processName = GetProcessName(item.ExecutablePath, processId);
                displayName = String.IsNullOrWhiteSpace(item.Tooltip)
                    ? processName
                    : item.Tooltip.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
            }

            internal TrayIconTarget ToTarget(bool hidden)
            {
                return new TrayIconTarget(Key, displayName, processName, ProcessId, hidden, false);
            }
        }

        private sealed class IconSnapshotEntry
        {
            internal readonly IconIdentity Identity;
            internal readonly string ExecutablePath;
            internal readonly string Tooltip;

            internal IconSnapshotEntry(IconIdentity identity, IntPtr executablePath, IntPtr tooltip)
            {
                Identity = identity;
                ExecutablePath = Marshal.PtrToStringUni(executablePath);
                Tooltip = Marshal.PtrToStringUni(tooltip);
            }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class IconSnapshot : ITrayNotifyCallback
        {
            private readonly object sync = new object();
            private Dictionary<IconIdentity, IconSnapshotEntry> icons = new Dictionary<IconIdentity, IconSnapshotEntry>();

            public int Notify(uint eventType, ref TrayNotificationItem item)
            {
                lock (sync)
                {
                    if (icons == null || item.Window == IntPtr.Zero)
                        return 0;

                    var icon = new IconIdentity { Window = item.Window, Id = item.Id, Guid = item.Guid };
                    if (eventType == 2)
                        icons.Remove(icon);
                    else if (eventType == 0 || eventType == 1)
                        icons[icon] = new IconSnapshotEntry(icon, item.ExecutablePath, item.Tooltip);
                }
                return 0;
            }

            public List<IconSnapshotEntry> Finish()
            {
                lock (sync)
                {
                    var snapshot = new List<IconSnapshotEntry>(icons.Values);
                    icons = null;
                    return snapshot;
                }
            }
        }

        [ComImport, Guid("D133CE13-3537-48BA-93A7-AFCD5D2053B4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface ITrayNotify
        {
            [PreserveSig] int RegisterCallback([MarshalAs(UnmanagedType.Interface)] ITrayNotifyCallback callback, out uint cookie);
            [PreserveSig] int UnregisterCallback(uint cookie);
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotifyIconData
        {
            public uint Size;
            public IntPtr Window;
            public uint Id;
            public uint Flags;
            public uint CallbackMessage;
            public IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tooltip;
            public uint State;
            public uint StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
            public uint TimeoutOrVersion;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
            public uint InfoFlags;
            public Guid Guid;
            public IntPtr BalloonIcon;
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int process);

        [DllImport("kernel32.dll")]
        private static extern int GetCurrentProcessId();

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);
    }

    [ComImport, Guid("D782CCBA-AFB0-43F1-94DB-FDA3779EACCB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ITrayNotifyCallback
    {
        [PreserveSig] int Notify(uint eventType, ref TrayNotificationItem item);
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct TrayNotificationItem
    {
        public IntPtr ExecutablePath;
        public IntPtr Tooltip;
        public IntPtr Icon;
        public IntPtr Window;
        public uint Preference;
        public uint Id;
        public Guid Guid;
    }
}
