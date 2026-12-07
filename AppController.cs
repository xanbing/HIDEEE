using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace WindowHider
{
    internal sealed class AppController : IDisposable
    {
        private const string OwnTrayKey = "hideee";
        private const string OwnTrayName = "HIDEEE";

        private sealed class HiddenWindow
        {
            internal WindowTarget Target;
            internal bool Minimized;
            internal bool Maximized;
            internal bool ListEntry;
        }

        private readonly int processId;
        private readonly Preferences preferences;
        private readonly HotkeyWindow hotkeys;
        private readonly TrayIconController tray = new TrayIconController();
        private readonly Timer checkTimer = new Timer { Interval = 100 };
        private readonly Dictionary<IntPtr, WindowTarget> selected = new Dictionary<IntPtr, WindowTarget>();
        private readonly Dictionary<IntPtr, HiddenWindow> hidden = new Dictionary<IntPtr, HiddenWindow>();
        private HashSet<string> listedTrayIconKeys = new HashSet<string>(StringComparer.Ordinal);
        private List<WindowTarget> catalog = new List<WindowTarget>();
        private MainForm form;
        private NotifyIcon ownTrayIcon;
        private ContextMenuStrip ownTrayMenu;
        private Icon appIcon;
        private Image ownTrayImage;
        private bool ownTrayIconRemoved;
        private bool settingsWriteFailed;
        private bool restoring;
        private bool disposed;
        private int ticks;
        private int windowCount;
        private int rejectedCount;

        internal AppController() : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "WindowHider", "settings.xml")) { }

        internal AppController(string settingsPath)
        {
            using (Process current = Process.GetCurrentProcess())
                processId = current.Id;
            preferences = new Preferences(Path.GetFullPath(settingsPath));
            hotkeys = new HotkeyWindow();
            hotkeys.Pressed += OnHotkeyPressed;
            hotkeys.OpenRequested += Open;
            checkTimer.Tick += CheckOperation;

            string error;
            var combinations = new[] { HideHotkey, RestoreHotkey, TrayHideHotkey, TrayRestoreHotkey };
            if (hotkeys.TryConfigure(combinations, out error))
                Status = "勾选目标后，用对应的快捷键隐藏或恢复。";
            else
            {
                foreach (Hotkey combination in combinations)
                    hotkeys.RegisterAvailable(combination);
                Status = error;
            }
        }

        internal Hotkey HideHotkey { get { return preferences.Hide; } }
        internal Hotkey RestoreHotkey { get { return preferences.Restore; } }
        internal Hotkey TrayHideHotkey { get { return preferences.TrayHide; } }
        internal Hotkey TrayRestoreHotkey { get { return preferences.TrayRestore; } }
        internal ICollection<IntPtr> SelectedHandles { get { return new List<IntPtr>(selected.Keys); } }
        internal ICollection<string> SelectedTrayIconKeys { get { return new List<string>(preferences.TrayIconKeys); } }
        internal bool CanEnumerateExternalTrayIcons { get { return tray.LastEnumerationSucceeded; } }
        internal bool HasHiddenTargets { get { return hidden.Count > 0; } }
        internal bool HasHiddenTrayTargets { get { return tray.HasHiddenIcons; } }
        internal bool OwnTrayIconHidden { get { return ownTrayIconRemoved || tray.OwnIconHidden; } }
        internal string Status { get; private set; }
        internal event EventHandler StateChanged;

        internal void Attach(MainForm mainForm)
        {
            form = mainForm;
            appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            Icon icon = appIcon ?? SystemIcons.Application;
            form.Icon = icon;
            using (var smallIcon = new Icon(icon, SystemInformation.SmallIconSize))
                ownTrayImage = smallIcon.ToBitmap();
            ownTrayMenu = new ContextMenuStrip();
            ownTrayMenu.Items.Add("打开 HIDEEE", null, delegate { Open(); });
            ownTrayMenu.Items.Add("隐藏目标窗口", null, delegate { HideTargets(); });
            ownTrayMenu.Items.Add("恢复目标窗口", null, delegate { RestoreTargets(); });
            ownTrayMenu.Items.Add("隐藏选中的托盘图标", null, delegate { HideTrayTargets(); });
            ownTrayMenu.Items.Add("恢复托盘图标", null, delegate { RestoreTrayTargets(); });
            ownTrayMenu.Items.Add(new ToolStripSeparator());
            ownTrayMenu.Items.Add("退出", null, delegate { form.Close(); });
            CreateOwnTrayIcon();
        }

        private void CreateOwnTrayIcon()
        {
            ownTrayIcon = new NotifyIcon
            {
                Icon = appIcon ?? SystemIcons.Application,
                Text = OwnTrayName,
                ContextMenuStrip = ownTrayMenu,
                Visible = true
            };
            ownTrayIcon.MouseDoubleClick += delegate(object sender, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) Open();
            };
        }

        internal void MinimizeToNotificationArea()
        {
            ShowOwnTrayIcon();
            if (form != null)
                form.Hide();
        }

        internal void ToggleOwnTrayIcon()
        {
            if (form == null || form.IsDisposed)
                return;
            if (OwnTrayIconHidden)
            {
                ShowOwnTrayIcon();
                Publish("已显示 HIDEEE 的托盘图标。");
                return;
            }

            if (!tray.TryHideOwnIcon(OwnTrayName))
            {
                ownTrayIcon.Dispose();
                ownTrayIcon = null;
                ownTrayIconRemoved = true;
            }
            Publish("已隐藏 HIDEEE 的托盘图标。");
        }

        private void ShowOwnTrayIcon()
        {
            if (!OwnTrayIconHidden)
                return;
            if (!ownTrayIconRemoved && tray.TryRestoreOwnIcon())
                return;

            if (ownTrayIcon != null)
                ownTrayIcon.Dispose();
            tray.ForgetOwnIcon();
            CreateOwnTrayIcon();
            ownTrayIconRemoved = false;
        }

        private void Open()
        {
            if (form == null || form.IsDisposed)
                return;
            form.Show();
            if (form.WindowState == FormWindowState.Minimized)
                form.WindowState = FormWindowState.Normal;
            form.Activate();
        }

        internal IList<WindowTarget> EnumerateWindows()
        {
            RefreshCatalog();
            var listed = catalog.ToDictionary(target => target.Handle);
            foreach (var entry in hidden.Values)
            {
                if (!entry.ListEntry || !NativeWindows.StillExists(entry.Target))
                    continue;
                WindowTarget target;
                if (!listed.TryGetValue(entry.Target.Handle, out target))
                {
                    target = entry.Target;
                    listed.Add(target.Handle, target);
                }
                target.IsHidden = !NativeWindows.IsWindowVisible(target.Handle);
            }
            return listed.Values.OrderBy(target => target.ProcessName, StringComparer.CurrentCultureIgnoreCase)
                .ThenBy(target => target.Title, StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        internal IList<TrayIconTarget> EnumerateTrayIcons()
        {
            IList<TrayIconTarget> external = tray.EnumerateIcons(processId);
            listedTrayIconKeys = new HashSet<string>(external.Select(icon => icon.Key), StringComparer.Ordinal);
            var icons = new List<TrayIconTarget>(external.Count + 1);
            if (ownTrayImage != null)
                icons.Add(new TrayIconTarget(OwnTrayKey, OwnTrayName, OwnTrayName, processId, OwnTrayIconHidden, ownTrayImage, true));
            icons.AddRange(external);
            return icons;
        }

        internal void SetSelectedTrayIconKeys(IEnumerable<string> keys)
        {
            var requested = new HashSet<string>(keys, StringComparer.Ordinal);
            preferences.TrayIconKeys.RemoveWhere(key => !requested.Contains(key)
                || (CanEnumerateExternalTrayIcons && !listedTrayIconKeys.Contains(key)));
            preferences.TrayIconKeys.UnionWith(requested.Where(listedTrayIconKeys.Contains));
            settingsWriteFailed = !preferences.Save();
            int selectedCount = preferences.TrayIconKeys.Count(listedTrayIconKeys.Contains);
            Publish("已选择 " + selectedCount + " 个托盘图标。");
        }

        private void RefreshCatalog()
        {
            catalog = NativeWindows.Enumerate(processId);
            foreach (var handle in selected.Keys.ToArray())
            {
                if (!NativeWindows.StillExists(selected[handle]))
                    selected.Remove(handle);
            }
            foreach (WindowTarget target in catalog)
            {
                WindowTarget existing;
                if (selected.TryGetValue(target.Handle, out existing) && existing.IsSameWindow(target))
                    selected[target.Handle] = target;
            }
            foreach (SavedWindow saved in preferences.Targets)
            {
                if (selected.Values.Any(saved.Matches))
                    continue;
                // Select a saved window only when its exact signature has a single match.
                WindowTarget[] matches = catalog.Where(saved.Matches).Take(2).ToArray();
                if (matches.Length == 1)
                    selected[matches[0].Handle] = matches[0];
            }
        }

        internal void SetSelectedHandles(IEnumerable<IntPtr> handles)
        {
            var requested = new HashSet<IntPtr>(handles);
            foreach (IntPtr handle in selected.Keys.ToArray())
            {
                if (!requested.Contains(handle)) selected.Remove(handle);
            }
            foreach (WindowTarget target in catalog)
            {
                if (requested.Contains(target.Handle) && NativeWindows.StillExists(target))
                    selected[target.Handle] = target;
            }
            foreach (HiddenWindow state in hidden.Values)
            {
                WindowTarget target = state.Target;
                if (state.ListEntry && requested.Contains(target.Handle) && NativeWindows.StillExists(target))
                    selected[target.Handle] = target;
            }

            preferences.Targets = new List<SavedWindow>();
            foreach (WindowTarget target in selected.Values)
            {
                if (String.IsNullOrEmpty(target.ProcessPath)) continue;
                var saved = new SavedWindow(target.ProcessPath, target.ClassName, target.Title);
                if (catalog.Count(saved.Matches) <= 1 && selected.Values.Count(saved.Matches) == 1)
                    preferences.Targets.Add(saved);
            }
            settingsWriteFailed = !preferences.Save();
            Publish(selected.Count == 0 ? "勾选要隐藏的窗口。" : "已选择 " + selected.Count + " 个窗口。");
        }

        internal bool TrySetHotkeys(Hotkey hide, Hotkey restore, Hotkey trayHide, Hotkey trayRestore, out string error)
        {
            var combinations = new[] { hide, restore, trayHide, trayRestore };
            if (combinations.Any(combination => !combination.IsValid))
            {
                error = "请输入有效的组合键。Windows 保留了 F12。";
                return false;
            }
            if (combinations.Distinct().Count() != combinations.Length)
            {
                error = "四项操作需要使用不同的组合键。";
                return false;
            }
            if (!hotkeys.TryConfigure(combinations, out error))
                return false;

            preferences.Hide = hide;
            preferences.Restore = restore;
            preferences.TrayHide = trayHide;
            preferences.TrayRestore = trayRestore;
            settingsWriteFailed = !preferences.Save();
            Publish("快捷键已应用。");
            return true;
        }

        private void OnHotkeyPressed(Hotkey combination)
        {
            if (form != null && form.TryCaptureRegisteredHotkey(combination))
                return;
            if (combination.Equals(HideHotkey)) HideTargets();
            else if (combination.Equals(RestoreHotkey)) RestoreTargets();
            else if (combination.Equals(TrayHideHotkey)) HideTrayTargets();
            else if (combination.Equals(TrayRestoreHotkey)) RestoreTrayTargets();
        }

        internal void HideTargets()
        {
            RefreshCatalog();
            if (selected.Count == 0)
            {
                Publish("请先勾选要隐藏的窗口。");
                return;
            }
            bool supersedingRestore = checkTimer.Enabled && restoring;
            checkTimer.Stop();
            rejectedCount = 0;
            foreach (WindowTarget owned in NativeWindows.OwnedWindows(selected.Keys))
                QueueHide(owned, false, supersedingRestore);
            foreach (WindowTarget target in selected.Values)
                QueueHide(target, true, supersedingRestore);

            restoring = false;
            ticks = 0;
            checkTimer.Start();
            Publish("正在隐藏选定窗口…");
        }

        internal void HideTrayTargets()
        {
            if (preferences.TrayIconKeys.Count == 0)
            {
                Publish("请先勾选要隐藏的托盘图标。");
                return;
            }

            tray.HideSelected(preferences.TrayIconKeys);
            int hiddenCount = tray.HiddenIconCount;
            string status = hiddenCount == 0 ? "当前没有匹配的托盘图标。" : "已隐藏 " + hiddenCount + " 个托盘图标。";
            Publish(tray.LastHideHadErrors ? "当前无法隐藏部分托盘图标。" : status);
        }

        internal void RestoreTrayTargets()
        {
            if (!HasHiddenTrayTargets)
            {
                Publish("当前没有需要恢复的托盘图标。");
                return;
            }

            int count = tray.Restore();
            Publish("已恢复 " + count + " 个托盘图标。"
                + (tray.HasHiddenIcons ? " 部分托盘图标尚未恢复。" : ""));
        }

        private void QueueHide(WindowTarget target, bool listEntry, bool supersedingRestore)
        {
            if (!NativeWindows.StillExists(target))
                return;

            HiddenWindow state;
            if (hidden.TryGetValue(target.Handle, out state) && !state.Target.IsSameWindow(target))
            {
                hidden.Remove(target.Handle);
                state = null;
            }
            bool visible = NativeWindows.IsWindowVisible(target.Handle);
            if (!visible && (state == null || !supersedingRestore))
                return;

            if (visible)
            {
                // A fresh hide can arrive after the window returns and before its restore timer runs.
                state = new HiddenWindow
                {
                    Target = listEntry || state == null ? target : state.Target,
                    Minimized = NativeWindows.IsIconic(target.Handle),
                    Maximized = NativeWindows.IsZoomed(target.Handle),
                    ListEntry = listEntry || (state != null && state.ListEntry)
                };
            }
            if (!NativeWindows.Hide(target.Handle))
            {
                rejectedCount++;
                return;
            }
            state.ListEntry |= listEntry;
            if (listEntry) state.Target = target;
            hidden[target.Handle] = state;
        }

        internal void RestoreTargets()
        {
            if (!HasHiddenTargets)
            {
                if (!checkTimer.Enabled) Publish("当前没有需要恢复的窗口。");
                return;
            }
            checkTimer.Stop();
            restoring = true;
            rejectedCount = 0;
            windowCount = 0;
            QueueRestoreWindows();
            ticks = 0;
            checkTimer.Start();
            Publish("正在恢复窗口…");
        }

        private void QueueRestoreWindows()
        {
            foreach (HiddenWindow entry in hidden.Values.OrderByDescending(entry => entry.ListEntry))
            {
                if (NativeWindows.StillExists(entry.Target)
                    && !NativeWindows.Show(entry.Target.Handle, entry.Minimized, entry.Maximized))
                    rejectedCount++;
            }
        }

        private void CheckOperation(object sender, EventArgs e)
        {
            ticks++;
            int pending = 0;
            foreach (HiddenWindow entry in hidden.Values.ToArray())
            {
                IntPtr handle = entry.Target.Handle;
                if (!NativeWindows.StillExists(entry.Target))
                {
                    hidden.Remove(handle);
                    continue;
                }
                bool visible = NativeWindows.IsWindowVisible(handle);
                if (restoring && visible)
                {
                    if (entry.ListEntry) windowCount++;
                    hidden.Remove(handle);
                }
                else if (restoring || visible)
                    pending++;
            }

            if (pending > 0 && ticks < 11)
                return;

            checkTimer.Stop();
            if (restoring)
            {
                Publish("已恢复 " + windowCount + " 个窗口。"
                    + (pending > 0 || rejectedCount > 0 ? " 部分窗口尚未恢复。" : ""));
                return;
            }
            windowCount = hidden.Values.Count(entry => entry.ListEntry && !NativeWindows.IsWindowVisible(entry.Target.Handle));
            Publish("已隐藏 " + windowCount + " 个窗口。"
                + (pending > 0 || rejectedCount > 0 ? " 部分窗口未完成隐藏。" : ""));
        }

        private void Publish(string status)
        {
            Status = status + (settingsWriteFailed ? " 设置无法写入磁盘。" : "");
            if (StateChanged != null) StateChanged(this, EventArgs.Empty);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            checkTimer.Stop();
            try
            {
                QueueRestoreWindows();
                tray.Dispose();
            }
            finally
            {
                if (ownTrayIcon != null) ownTrayIcon.Dispose();
                if (ownTrayMenu != null) ownTrayMenu.Dispose();
                if (ownTrayImage != null) ownTrayImage.Dispose();
                if (appIcon != null) appIcon.Dispose();
                checkTimer.Dispose();
                hotkeys.Dispose();
            }
        }
    }
}
