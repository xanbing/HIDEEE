using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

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
        // This bitmap is borrowed. Copy it before retaining it across refreshes.
        internal Image Image { get; private set; }

        internal TrayIconTarget(string key, string displayName, string processName, int processId,
            bool isHidden, Image image, bool isOwn = false)
        {
            Key = key;
            DisplayName = displayName;
            ProcessName = processName;
            ProcessId = processId;
            IsHidden = isHidden;
            Image = image;
            IsOwn = isOwn;
        }
    }

    internal sealed class TrayIconController : IDisposable
    {
        private const uint ModifyIcon = 1;
        private const uint StateFlag = 0x08;
        private const uint GuidFlag = 0x20;
        private const uint HiddenState = 0x01;
        private const int ThumbnailSize = 16;
        private static readonly Guid TrayNotifyClass = new Guid("25DEAD04-1EAC-4911-9E3A-AD0A4AB560FD");
        private readonly Dictionary<string, IconEntry> hiddenIcons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);
        private readonly Dictionary<string, Image> thumbnails = new Dictionary<string, Image>(StringComparer.Ordinal);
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
            LastEnumerationSucceeded = ScanIcons(ownProcessId, true, null, out liveIcons);
            var result = new List<TrayIconTarget>();
            try
            {
                foreach (IconEntry icon in liveIcons.Values)
                    result.Add(icon.ToTarget(false, UpdateThumbnail(icon)));
                foreach (IconEntry icon in hiddenIcons.Values)
                {
                    if (icon.ProcessId != ownProcessId)
                        result.Add(icon.ToTarget(true, UpdateThumbnail(icon)));
                }
            }
            finally
            {
                DisposeEntries(liveIcons);
            }
            var listedKeys = new HashSet<string>(StringComparer.Ordinal);
            foreach (TrayIconTarget target in result)
                listedKeys.Add(target.Key);
            foreach (string key in new List<string>(thumbnails.Keys))
            {
                if (listedKeys.Contains(key))
                    continue;
                thumbnails[key].Dispose();
                thumbnails.Remove(key);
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
            if (!ScanIcons(currentProcessId, false, new HashSet<string>(selectedKeys, StringComparer.Ordinal), out liveIcons))
            {
                LastHideHadErrors = true;
                return 0;
            }

            int count = 0;
            try
            {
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
            }
            finally
            {
                DisposeEntries(liveIcons);
            }
            return count;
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
                    RemoveHiddenIcon(icon.Key);
                    continue;
                }

                if (SetHiddenState(icon.Identity, false))
                {
                    RemoveHiddenIcon(icon.Key);
                    count++;
                }
            }
            return count;
        }

        internal bool TryHideOwnIcon(string tooltip)
        {
            if (!RefreshShellProcess())
                return false;
            if (OwnIconHidden)
                return true;

            Dictionary<string, IconEntry> liveIcons;
            if (!TryGetIcons(processId => processId == currentProcessId, false, null, out liveIcons))
                return false;

            try
            {
                IconEntry matchingIcon = null;
                foreach (IconEntry icon in liveIcons.Values)
                {
                    if (!String.Equals(icon.Tooltip, tooltip, StringComparison.Ordinal))
                        continue;
                    if (matchingIcon != null)
                        return false;
                    matchingIcon = icon;
                }
                if (matchingIcon == null || !IsSameOwner(matchingIcon) || !SetHiddenState(matchingIcon.Identity, true))
                    return false;

                hiddenOwnIcon = matchingIcon;
                liveIcons.Remove(matchingIcon.Key);
                return true;
            }
            finally
            {
                DisposeEntries(liveIcons);
            }
        }

        internal bool TryRestoreOwnIcon()
        {
            if (!OwnIconHidden)
                return true;
            if (!RefreshShellProcess())
                return false;
            if (OwnIconHidden && (!IsSameOwner(hiddenOwnIcon) || !SetHiddenState(hiddenOwnIcon.Identity, false)))
                return false;
            ForgetOwnIcon();
            return true;
        }

        internal void ForgetOwnIcon()
        {
            if (hiddenOwnIcon == null)
                return;
            hiddenOwnIcon.Dispose();
            hiddenOwnIcon = null;
        }

        public void Dispose()
        {
            Restore();
            TryRestoreOwnIcon();
            ForgetOwnIcon();
            DisposeEntries(hiddenIcons);
            foreach (Image image in thumbnails.Values)
                image.Dispose();
            thumbnails.Clear();
        }

        private bool RefreshShellProcess()
        {
            int current;
            GetWindowThreadProcessId(FindWindow("Shell_TrayWnd", null), out current);
            // Explorer forgets the notification icons when it exits.
            if (current != 0 && shellProcess != current)
            {
                DisposeEntries(hiddenIcons);
                ForgetOwnIcon();
                shellProcess = current;
            }
            return current != 0;
        }

        private bool ScanIcons(int ownProcessId, bool captureAll, HashSet<string> captureKeys,
            out Dictionary<string, IconEntry> liveIcons)
        {
            liveIcons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);
            foreach (IconEntry icon in new List<IconEntry>(hiddenIcons.Values))
            {
                if (!IsSameOwner(icon))
                    RemoveHiddenIcon(icon.Key);
            }

            if (!RefreshShellProcess() || !TryGetIcons(processId => processId != ownProcessId && processId != currentProcessId,
                captureAll, captureKeys, out liveIcons))
                return false;

            // An application can set its tray icon visible again while the hide is active.
            foreach (string key in liveIcons.Keys)
                RemoveHiddenIcon(key);
            return true;
        }

        private void RemoveHiddenIcon(string key)
        {
            IconEntry icon;
            if (!hiddenIcons.TryGetValue(key, out icon))
                return;
            hiddenIcons.Remove(key);
            icon.Dispose();
        }

        private static void DisposeEntries(Dictionary<string, IconEntry> entries)
        {
            foreach (IconEntry icon in entries.Values)
                icon.Dispose();
            entries.Clear();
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

        private static bool TryGetIcons(Predicate<int> includesProcess, bool captureAll, HashSet<string> captureKeys,
            out Dictionary<string, IconEntry> icons)
        {
            // Explorer's callback enumerates active icons, including the overflow area.
            // Items that already have NIS_HIDDEN are omitted on compatible shells.
            icons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);
            object instance = null;
            try
            {
                instance = Activator.CreateInstance(Type.GetTypeFromCLSID(TrayNotifyClass, true));
                ITrayNotify tray = instance as ITrayNotify;
                if (tray == null)
                    return false;

                using (var snapshot = new IconSnapshot(includesProcess, captureAll, captureKeys))
                {
                    uint cookie;
                    if (tray.RegisterCallback(snapshot, out cookie) < 0 || tray.UnregisterCallback(cookie) < 0)
                        return false;

                    icons = snapshot.Finish();
                    return true;
                }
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

        private Image UpdateThumbnail(IconEntry icon)
        {
            Image previous;
            thumbnails.TryGetValue(icon.Key, out previous);
            Image image = icon.CreateThumbnail();
            if (image == null && previous != null)
                return previous;

            if (image == null)
                image = ReadFallbackThumbnail(icon.ExecutablePath);
            if (previous != null)
                previous.Dispose();
            thumbnails[icon.Key] = image;
            return image;
        }

        private static Image ReadFallbackThumbnail(string executablePath)
        {
            if (!String.IsNullOrEmpty(executablePath))
            {
                try
                {
                    using (Icon icon = Icon.ExtractAssociatedIcon(executablePath))
                    {
                        if (icon != null)
                            return RenderThumbnail(icon);
                    }
                }
                catch (ArgumentException) { }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                catch (System.ComponentModel.Win32Exception) { }
                catch (ExternalException) { }
            }
            return RenderThumbnail(SystemIcons.Application);
        }

        private static Bitmap RenderThumbnail(Icon icon)
        {
            Bitmap source = icon.ToBitmap();
            if (source.Width == ThumbnailSize && source.Height == ThumbnailSize)
                return source;

            using (source)
            {
                var thumbnail = new Bitmap(ThumbnailSize, ThumbnailSize, PixelFormat.Format32bppArgb);
                try
                {
                    using (Graphics graphics = Graphics.FromImage(thumbnail))
                    {
                        graphics.CompositingMode = CompositingMode.SourceCopy;
                        graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                        graphics.DrawImage(source, new Rectangle(0, 0, ThumbnailSize, ThumbnailSize));
                    }
                    return thumbnail;
                }
                catch
                {
                    thumbnail.Dispose();
                    throw;
                }
            }
        }

        private static bool HasVisiblePixels(Bitmap image)
        {
            for (int y = 0; y < image.Height; y++)
            {
                for (int x = 0; x < image.Width; x++)
                {
                    if (image.GetPixel(x, y).A != 0)
                        return true;
                }
            }
            return false;
        }

        private struct IconIdentity
        {
            public IntPtr Window;
            public uint Id;
            public Guid Guid;
        }

        private sealed class IconEntry : IDisposable
        {
            internal readonly IconIdentity Identity;
            internal readonly string Key;
            internal readonly int ProcessId;
            internal readonly uint ThreadId;
            internal readonly long ProcessStart;
            internal readonly string ExecutablePath;
            internal readonly string Tooltip;
            private readonly string displayName;
            private readonly string processName;
            private SafeTrayIconHandle copiedIcon;

            internal IconEntry(ref TrayNotificationItem item, int processId, uint threadId, long processStart,
                bool captureAll, HashSet<string> captureKeys)
            {
                Identity = new IconIdentity { Window = item.Window, Id = item.Id, Guid = item.Guid };
                ProcessId = processId;
                ThreadId = threadId;
                ProcessStart = processStart;
                Key = String.Format(CultureInfo.InvariantCulture, "{0}:{1:X}:{2:X}:{3:X}:{4:X}:{5:N}",
                    processId, processStart, threadId, Identity.Window.ToInt64(), Identity.Id, Identity.Guid);
                ExecutablePath = Marshal.PtrToStringUni(item.ExecutablePath);
                processName = GetProcessName(ExecutablePath, processId);
                Tooltip = Marshal.PtrToStringUni(item.Tooltip);
                displayName = String.IsNullOrWhiteSpace(Tooltip)
                    ? processName
                    : Tooltip.Replace("\r\n", " ").Replace('\r', ' ').Replace('\n', ' ').Trim();
                // The callback's HICON belongs to Explorer and can change when the callback returns.
                if (item.Icon != IntPtr.Zero && (captureAll || (captureKeys != null && captureKeys.Contains(Key))))
                    copiedIcon = CopyIcon(item.Icon);
            }

            internal TrayIconTarget ToTarget(bool hidden, Image image)
            {
                return new TrayIconTarget(Key, displayName, processName, ProcessId, hidden, image);
            }

            internal Image CreateThumbnail()
            {
                if (copiedIcon == null)
                    return null;

                using (SafeTrayIconHandle handle = copiedIcon)
                {
                    copiedIcon = null;
                    if (handle.IsInvalid)
                        return null;
                    try
                    {
                        using (Icon icon = Icon.FromHandle(handle.DangerousGetHandle()))
                        {
                            Bitmap image = RenderThumbnail(icon);
                            if (HasVisiblePixels(image))
                                return image;
                            image.Dispose();
                        }
                    }
                    catch (ArgumentException) { }
                    catch (ExternalException) { }
                }
                return null;
            }

            public void Dispose()
            {
                if (copiedIcon == null)
                    return;
                copiedIcon.Dispose();
                copiedIcon = null;
            }
        }

        [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
        private sealed class IconSnapshot : ITrayNotifyCallback, IDisposable
        {
            private readonly object sync = new object();
            private readonly Dictionary<int, long> processStarts = new Dictionary<int, long>();
            private readonly Predicate<int> includesProcess;
            private readonly bool captureAll;
            private readonly HashSet<string> captureKeys;
            private Dictionary<string, IconEntry> icons = new Dictionary<string, IconEntry>(StringComparer.Ordinal);

            internal IconSnapshot(Predicate<int> includesProcess, bool captureAll, HashSet<string> captureKeys)
            {
                this.includesProcess = includesProcess;
                this.captureAll = captureAll;
                this.captureKeys = captureKeys;
            }

            public int Notify(uint eventType, ref TrayNotificationItem item)
            {
                lock (sync)
                {
                    bool update = eventType == 0 || eventType == 1;
                    if (icons == null || item.Window == IntPtr.Zero || (!update && eventType != 2))
                        return 0;

                    int processId;
                    uint threadId = GetWindowThreadProcessId(item.Window, out processId);
                    if (threadId == 0 || !includesProcess(processId))
                        return 0;

                    long processStart;
                    if (!processStarts.TryGetValue(processId, out processStart))
                    {
                        processStart = NativeWindows.ReadProcessStart(processId);
                        processStarts.Add(processId, processStart);
                    }

                    var icon = new IconEntry(ref item, processId, threadId, processStart, captureAll && update,
                        update ? captureKeys : null);
                    IconEntry previous;
                    if (icons.TryGetValue(icon.Key, out previous))
                        previous.Dispose();
                    if (eventType == 2)
                        icons.Remove(icon.Key);
                    else
                        icons[icon.Key] = icon;
                }
                return 0;
            }

            internal Dictionary<string, IconEntry> Finish()
            {
                lock (sync)
                {
                    Dictionary<string, IconEntry> snapshot = icons;
                    icons = null;
                    return snapshot;
                }
            }

            public void Dispose()
            {
                lock (sync)
                {
                    if (icons == null)
                        return;
                    DisposeEntries(icons);
                    icons = null;
                }
            }
        }

        private sealed class SafeTrayIconHandle : SafeHandleZeroOrMinusOneIsInvalid
        {
            private SafeTrayIconHandle() : base(true) { }

            protected override bool ReleaseHandle()
            {
                return DestroyIcon(handle);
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

        [DllImport("user32.dll")]
        private static extern SafeTrayIconHandle CopyIcon(IntPtr icon);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool DestroyIcon(IntPtr icon);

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
