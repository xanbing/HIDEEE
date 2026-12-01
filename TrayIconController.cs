using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace WindowHider
{
    internal sealed class TrayIconController : IDisposable
    {
        private const uint ModifyIcon = 1;
        private const uint StateFlag = 0x08;
        private const uint GuidFlag = 0x20;
        private const uint HiddenState = 0x01;
        private static readonly Guid TrayNotifyClass = new Guid("25DEAD04-1EAC-4911-9E3A-AD0A4AB560FD");
        private readonly Dictionary<IconIdentity, uint> hiddenIcons = new Dictionary<IconIdentity, uint>();
        private uint shellProcess;

        public int HiddenIconCount { get { return hiddenIcons.Count; } }
        public bool HasHiddenIcons { get { return HiddenIconCount != 0; } }
        public bool LastHideHadErrors { get; private set; }

        public int HideForProcesses(ICollection<int> processIds)
        {
            LastHideHadErrors = false;
            if (processIds.Count == 0)
                return 0;

            if (!RefreshShellProcess())
            {
                LastHideHadErrors = true;
                return 0;
            }

            List<IconIdentity> icons;
            if (!TryGetIcons(out icons))
            {
                LastHideHadErrors = true;
                return 0;
            }

            int count = 0;
            foreach (IconIdentity icon in icons)
            {
                uint process = GetOwnerProcess(icon.Window);
                if (process == 0 || process == shellProcess || !processIds.Contains((int)process))
                    continue;

                if (!SetHiddenState(icon, true))
                {
                    LastHideHadErrors = true;
                    continue;
                }

                hiddenIcons[icon] = process;
                count++;
            }
            return count;
        }

        public int Restore()
        {
            if (!HasHiddenIcons || !RefreshShellProcess())
                return 0;

            int count = 0;
            foreach (KeyValuePair<IconIdentity, uint> entry in new List<KeyValuePair<IconIdentity, uint>>(hiddenIcons))
            {
                if (GetOwnerProcess(entry.Key.Window) != entry.Value)
                {
                    hiddenIcons.Remove(entry.Key);
                    continue;
                }

                if (SetHiddenState(entry.Key, false))
                {
                    hiddenIcons.Remove(entry.Key);
                    count++;
                }
            }
            return count;
        }

        public void Dispose()
        {
            Restore();
        }

        private bool RefreshShellProcess()
        {
            uint current = GetOwnerProcess(FindWindow("Shell_TrayWnd", null));
            // Explorer forgets the notification icons when it exits.
            if (current != 0 && shellProcess != current)
            {
                hiddenIcons.Clear();
                shellProcess = current;
            }
            return current != 0;
        }

        private static uint GetOwnerProcess(IntPtr window)
        {
            if (window == IntPtr.Zero)
                return 0;

            uint process;
            return GetWindowThreadProcessId(window, out process) == 0 ? 0 : process;
        }

        private static bool TryGetIcons(out List<IconIdentity> icons)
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

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class IconSnapshot : ITrayNotifyCallback
        {
            private readonly object sync = new object();
            private HashSet<IconIdentity> icons = new HashSet<IconIdentity>();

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
                        icons.Add(icon);
                }
                return 0;
            }

            public List<IconIdentity> Finish()
            {
                lock (sync)
                {
                    var snapshot = new List<IconIdentity>(icons);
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
        private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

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
