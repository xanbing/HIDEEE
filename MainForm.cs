using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace WindowHider
{
    internal sealed class MainForm : Form
    {
        private static readonly Color Ink = Color.FromArgb(27, 46, 59);
        private static readonly Color Secondary = Color.FromArgb(74, 95, 108);
        private static readonly Color Surface = Color.FromArgb(247, 249, 250);
        private static readonly Color Accent = Color.FromArgb(0, 111, 103);
        private static readonly Color Error = Color.FromArgb(163, 39, 42);

        private readonly AppController _controller;
        private readonly TabControl _targetTabs;
        private readonly TabPage _trayPage;
        private readonly ListView _windows;
        private readonly ListView _trayIcons;
        private readonly Label _targetHint;
        private readonly ShortcutBox _hideShortcut;
        private readonly ShortcutBox _restoreShortcut;
        private readonly Button _restore;
        private readonly Label _status;
        private bool _updatingTargets;
        private bool _shown;

        internal MainForm(AppController controller)
        {
            _controller = controller;
            Text = "HIDEEE";
            AccessibleName = Text;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular, GraphicsUnit.Point);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            BackColor = Surface;
            ForeColor = Ink;
            ClientSize = new Size(700, 540);
            MinimumSize = new Size(620, 510);
            StartPosition = FormStartPosition.CenterScreen;

            var layout = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 3,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 76F));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F));
            Controls.Add(layout);

            layout.Controls.Add(CreateHeader(), 0, 0);

            var body = new TableLayoutPanel
            {
                ColumnCount = 1,
                RowCount = 7,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(22, 15, 22, 10)
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 29F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 8F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));
            layout.Controls.Add(body, 0, 1);

            var targetHeading = new TableLayoutPanel
            {
                ColumnCount = 2,
                RowCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TabIndex = 0
            };
            targetHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            targetHeading.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 96F));
            var targetLabel = CreateLabel("隐藏目标", Ink);
            targetLabel.Font = new Font(Font, FontStyle.Bold);
            targetHeading.Controls.Add(targetLabel, 0, 0);
            var refresh = CreateButton("刷新列表", 96, false);
            refresh.Dock = DockStyle.Fill;
            refresh.Margin = new Padding(0, 0, 0, 5);
            refresh.AccessibleDescription = "刷新当前选项卡中的可选项目。";
            refresh.Click += delegate { RefreshActiveTargetList(); };
            targetHeading.Controls.Add(refresh, 1, 0);
            body.Controls.Add(targetHeading, 0, 0);

            _targetTabs = new TabControl
            {
                AccessibleName = "隐藏目标类型",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TabIndex = 1
            };
            _windows = CreateTargetList("目标窗口", "窗口标题");
            _windows.ItemChecked += WindowChecked;
            var windowPage = new TabPage("目标窗口") { Padding = new Padding(5), UseVisualStyleBackColor = true };
            windowPage.Controls.Add(_windows);
            _targetTabs.TabPages.Add(windowPage);

            _trayIcons = CreateTargetList("托盘图标", "图标名称");
            _trayIcons.ItemChecked += TrayIconChecked;
            _trayPage = new TabPage("托盘图标") { Padding = new Padding(5), UseVisualStyleBackColor = true };
            _trayPage.Controls.Add(_trayIcons);
            _targetTabs.TabPages.Add(_trayPage);
            _targetTabs.SelectedIndexChanged += delegate
            {
                if (_shown)
                    RefreshActiveTargetList();
            };
            body.Controls.Add(_targetTabs, 0, 1);
            _targetHint = CreateLabel(string.Empty, Secondary);
            body.Controls.Add(_targetHint, 0, 2);

            var shortcutRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                WrapContents = false,
                TabIndex = 2
            };
            _hideShortcut = new ShortcutBox("隐藏快捷键", _controller.HideHotkey, SetShortcutFeedback);
            _restoreShortcut = new ShortcutBox("恢复快捷键", _controller.RestoreHotkey, SetShortcutFeedback);
            AddShortcutEditor(shortcutRow, _hideShortcut, 0);
            AddShortcutEditor(shortcutRow, _restoreShortcut, 1);
            var apply = CreateButton("应用", 78, false);
            apply.TabIndex = 2;
            apply.Margin = new Padding(0, 1, 0, 0);
            apply.Click += ApplyShortcuts;
            shortcutRow.Controls.Add(apply);
            body.Controls.Add(shortcutRow, 0, 4);
            body.Controls.Add(CreateLabel("在输入框内按下新的组合键，再点“应用”。", Secondary), 0, 5);

            var actions = new TableLayoutPanel
            {
                ColumnCount = 4,
                RowCount = 1,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(0, 6, 0, 0),
                TabIndex = 3
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 136F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 102F));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 111F));
            var tuckAway = CreateButton("本工具收起到托盘", 130, false);
            tuckAway.TabIndex = 0;
            tuckAway.Click += delegate { _controller.MinimizeToNotificationArea(); };
            actions.Controls.Add(tuckAway, 0, 0);
            _restore = CreateButton("立即恢复", 96, false);
            _restore.TabIndex = 1;
            _restore.Click += delegate { _controller.RestoreTargets(); };
            actions.Controls.Add(_restore, 2, 0);
            var hide = CreateButton("立即隐藏", 111, true);
            hide.TabIndex = 2;
            hide.Click += delegate { _controller.HideTargets(); };
            actions.Controls.Add(hide, 3, 0);
            body.Controls.Add(actions, 0, 6);

            _status = CreateLabel(string.Empty, Ink);
            _status.AccessibleName = "状态";
            _status.Padding = new Padding(22, 0, 22, 0);
            _status.BackColor = Color.FromArgb(232, 240, 243);
            layout.Controls.Add(_status, 0, 2);

            _controller.StateChanged += ControllerStateChanged;
            UpdateStatus();
        }

        internal bool TryCaptureRegisteredHotkey(Hotkey hotkey)
        {
            if (!Visible || !ContainsFocus)
                return false;

            if (_hideShortcut.Focused)
            {
                _hideShortcut.SetHotkey(hotkey);
                SetShortcutFeedback("快捷键已输入，点“应用”保存。", false);
                return true;
            }

            if (_restoreShortcut.Focused)
            {
                _restoreShortcut.SetHotkey(hotkey);
                SetShortcutFeedback("快捷键已输入，点“应用”保存。", false);
                return true;
            }

            return false;
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            _shown = true;
            RefreshActiveTargetList();
            ActiveControl = _windows;
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (_shown && Visible)
                RefreshActiveTargetList();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                _controller.StateChanged -= ControllerStateChanged;
            base.Dispose(disposing);
        }

        private Control CreateHeader()
        {
            var header = new TableLayoutPanel
            {
                BackColor = Color.FromArgb(22, 46, 61),
                ColumnCount = 1,
                RowCount = 2,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                Padding = new Padding(22, 8, 22, 9)
            };
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 60F));
            header.RowStyles.Add(new RowStyle(SizeType.Percent, 40F));
            var title = CreateLabel(Text, Color.White);
            title.Font = new Font(Font.FontFamily, 17F, FontStyle.Bold);
            header.Controls.Add(title, 0, 0);
            header.Controls.Add(CreateLabel("HIDEEE 主窗口也会随快捷键隐藏和恢复。", Color.FromArgb(210, 230, 235)), 0, 1);
            return header;
        }

        private static Label CreateLabel(string text, Color color)
        {
            return new Label
            {
                Text = text,
                ForeColor = color,
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft,
                UseMnemonic = false
            };
        }

        private static Button CreateButton(string text, int width, bool emphasized)
        {
            var button = new Button
            {
                Text = text,
                Size = new Size(width, 29),
                Margin = Padding.Empty,
                UseVisualStyleBackColor = !emphasized
            };

            if (emphasized)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = Accent;
                button.FlatAppearance.MouseDownBackColor = Color.FromArgb(0, 87, 80);
                button.FlatAppearance.MouseOverBackColor = Color.FromArgb(0, 101, 93);
                button.BackColor = Accent;
                button.ForeColor = Color.White;
            }

            return button;
        }

        private static ListView CreateTargetList(string name, string firstColumn)
        {
            var list = new ListView
            {
                AccessibleName = name,
                AccessibleDescription = "用方向键移动，用空格勾选或取消。",
                Dock = DockStyle.Fill,
                Margin = Padding.Empty,
                TabIndex = 0,
                View = View.Details,
                CheckBoxes = true,
                FullRowSelect = true,
                HeaderStyle = ColumnHeaderStyle.Nonclickable,
                HideSelection = false,
                MultiSelect = false,
                UseCompatibleStateImageBehavior = false
            };
            list.Columns.Add(firstColumn);
            list.Columns.Add("程序");
            list.Columns.Add("状态");
            list.SizeChanged += delegate { SizeTargetColumns(list); };
            return list;
        }

        private static void AddShortcutEditor(FlowLayoutPanel row, ShortcutBox box, int index)
        {
            var label = CreateLabel(box.AccessibleName, Ink);
            label.Dock = DockStyle.None;
            label.Size = new Size(75, 29);
            label.Margin = new Padding(index == 0 ? 0 : 14, 1, 0, 0);
            row.Controls.Add(label);
            box.TabIndex = index;
            row.Controls.Add(box);
        }

        private void ApplyShortcuts(object sender, EventArgs e)
        {
            string error;
            if (!_controller.TrySetHotkeys(_hideShortcut.Hotkey, _restoreShortcut.Hotkey, out error))
            {
                SetShortcutFeedback(string.IsNullOrEmpty(error) ? "无法应用快捷键。" : error, true);
                return;
            }

            _hideShortcut.SetHotkey(_controller.HideHotkey);
            _restoreShortcut.SetHotkey(_controller.RestoreHotkey);
            SetShortcutFeedback("快捷键已应用。", false);
        }

        private void ControllerStateChanged(object sender, EventArgs e)
        {
            if (IsDisposed)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new EventHandler(ControllerStateChanged), sender, e);
                return;
            }

            if (_shown && Visible && !_updatingTargets)
                RefreshActiveTargetList();
            else
                UpdateStatus();
        }

        private void RefreshActiveTargetList()
        {
            if (_updatingTargets)
                return;

            _updatingTargets = true;
            try
            {
                if (_targetTabs.SelectedTab == _trayPage)
                    RefreshTrayList();
                else
                    RefreshWindowList();
            }
            finally
            {
                _updatingTargets = false;
            }
            UpdateStatus();
        }

        private void RefreshWindowList()
        {
            IList<WindowTarget> windows = _controller.EnumerateWindows();
            var selected = new HashSet<IntPtr>(_controller.SelectedHandles);
            var rows = new List<ListViewItem>(windows.Count);
            foreach (WindowTarget window in windows)
                rows.Add(CreateTargetRow(window.Handle, window.Title, window.ProcessName, window.IsHidden, selected.Contains(window.Handle)));

            ReplaceTargetRows(_windows, rows);
            _targetHint.Text = "勾选窗口后，隐藏时也会收起对应的任务栏按钮。";
        }

        private void RefreshTrayList()
        {
            IList<TrayIconTarget> icons = _controller.EnumerateTrayIcons();
            var selected = new HashSet<string>(_controller.SelectedTrayIconKeys);
            var rows = new List<ListViewItem>(icons.Count);
            foreach (TrayIconTarget icon in icons)
            {
                string process = icon.IsOwn ? icon.ProcessName + "（本工具）" : icon.ProcessName;
                rows.Add(CreateTargetRow(icon.Key, icon.DisplayName, process, icon.IsHidden, selected.Contains(icon.Key)));
            }

            ReplaceTargetRows(_trayIcons, rows);
            if (icons.Count == 0)
                _targetHint.Text = "未读取到托盘图标。可点击“刷新列表”重试。";
            else if (!_controller.CanEnumerateExternalTrayIcons)
                _targetHint.Text = "当前只列出 HIDEEE 自己的托盘图标。可刷新列表后重试。";
            else
                _targetHint.Text = "逐个勾选要隐藏的图标。勾选 HIDEEE 也会隐藏本工具的托盘图标。";
        }

        private static ListViewItem CreateTargetRow(object key, string name, string process, bool hidden, bool isChecked)
        {
            var row = new ListViewItem(name) { Tag = key, Checked = isChecked };
            row.SubItems.Add(process);
            row.SubItems.Add(hidden ? "已隐藏" : "未隐藏");
            return row;
        }

        private static void ReplaceTargetRows(ListView list, List<ListViewItem> rows)
        {
            object focusedKey = list.FocusedItem == null ? null : list.FocusedItem.Tag;
            list.BeginUpdate();
            try
            {
                list.Items.Clear();
                list.Items.AddRange(rows.ToArray());
                foreach (ListViewItem row in rows)
                {
                    if (!Equals(row.Tag, focusedKey))
                        continue;

                    row.Focused = true;
                    row.Selected = true;
                    break;
                }
            }
            finally
            {
                list.EndUpdate();
            }
            SizeTargetColumns(list);
        }

        private void WindowChecked(object sender, ItemCheckedEventArgs e)
        {
            if (!_updatingTargets)
                SaveTargetCheck((IntPtr)e.Item.Tag, e.Item.Checked, _controller.SelectedHandles, _controller.SetSelectedHandles);
        }

        private void TrayIconChecked(object sender, ItemCheckedEventArgs e)
        {
            if (!_updatingTargets)
                SaveTargetCheck((string)e.Item.Tag, e.Item.Checked, _controller.SelectedTrayIconKeys, _controller.SetSelectedTrayIconKeys);
        }

        private void SaveTargetCheck<T>(T key, bool isChecked, ICollection<T> current, Action<IEnumerable<T>> setSelected)
        {
            var selected = new HashSet<T>(current);
            if (isChecked)
                selected.Add(key);
            else
                selected.Remove(key);

            _updatingTargets = true;
            try
            {
                setSelected(selected);
            }
            finally
            {
                _updatingTargets = false;
            }
            UpdateStatus();
        }

        private static void SizeTargetColumns(ListView list)
        {
            int available = list.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 5;
            if (available < 100)
                return;

            int programWidth = Math.Max(105, available / 4);
            int statusWidth = Math.Max(75, available / 7);
            list.Columns[0].Width = Math.Max(70, available - programWidth - statusWidth);
            list.Columns[1].Width = programWidth;
            list.Columns[2].Width = statusWidth;
        }

        private void UpdateStatus()
        {
            _restore.Enabled = _controller.HasHiddenTargets;
            string message = _controller.Status;
            if (string.IsNullOrEmpty(message))
                message = string.Format("已选择 {0} 个窗口和 {1} 个托盘图标。", _controller.SelectedHandles.Count, _controller.SelectedTrayIconKeys.Count);
            SetShortcutFeedback(message, false);
        }

        private void SetShortcutFeedback(string message, bool isError)
        {
            _status.ForeColor = isError ? Error : Ink;
            _status.Text = message;
        }

        private sealed class ShortcutBox : TextBox
        {
            private readonly Action<string, bool> _feedback;

            internal ShortcutBox(string label, Hotkey hotkey, Action<string, bool> feedback)
            {
                AccessibleName = label;
                AccessibleDescription = "聚焦后按下新的组合键。支持 Ctrl、Alt 和 Shift。";
                Width = 132;
                Margin = new Padding(0, 4, 8, 0);
                ReadOnly = true;
                ShortcutsEnabled = false;
                BackColor = Color.White;
                _feedback = feedback;
                SetHotkey(hotkey);
            }

            internal Hotkey Hotkey { get; private set; }

            internal void SetHotkey(Hotkey hotkey)
            {
                Hotkey = hotkey;
                Text = hotkey.ToString();
                if (Focused)
                    SelectAll();
            }

            protected override void OnEnter(EventArgs e)
            {
                base.OnEnter(e);
                SelectAll();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                Keys key = keyData & Keys.KeyCode;
                Keys modifiers = keyData & Keys.Modifiers;
                if (key == Keys.Tab && (modifiers == Keys.None || modifiers == Keys.Shift))
                    return base.ProcessCmdKey(ref msg, keyData);

                if (IsModifier(key))
                    return true;

                var hotkey = new Hotkey(key, modifiers);
                if (!hotkey.IsValid)
                {
                    _feedback("请用 Ctrl、Alt 或 Shift 搭配字母、数字、常用符号或 F1 至 F11。", true);
                    return true;
                }

                SetHotkey(hotkey);
                _feedback("快捷键已输入，点“应用”保存。", false);
                return true;
            }

            private static bool IsModifier(Keys key)
            {
                return key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu ||
                    key == Keys.LControlKey || key == Keys.RControlKey || key == Keys.LShiftKey ||
                    key == Keys.RShiftKey || key == Keys.LMenu || key == Keys.RMenu ||
                    key == Keys.LWin || key == Keys.RWin;
            }
        }
    }
}
