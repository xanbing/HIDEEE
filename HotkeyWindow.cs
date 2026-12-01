using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WindowHider
{
    internal struct Hotkey : IEquatable<Hotkey>
    {
        internal Keys Key { get; private set; }
        internal Keys Modifiers { get; private set; }

        internal Hotkey(Keys key, Keys modifiers) : this()
        {
            Key = key;
            Modifiers = modifiers;
        }

        internal bool IsValid
        {
            get
            {
                if (Modifiers == Keys.None || (Modifiers & ~(Keys.Alt | Keys.Control | Keys.Shift)) != 0)
                    return false;
                switch (Key)
                {
                    case Keys.Back: case Keys.Tab: case Keys.Enter: case Keys.Escape: case Keys.Space:
                    case Keys.PageUp: case Keys.PageDown: case Keys.End: case Keys.Home:
                    case Keys.Left: case Keys.Up: case Keys.Right: case Keys.Down:
                    case Keys.Insert: case Keys.Delete:
                        return true;
                }
                return (Key >= Keys.D0 && Key <= Keys.D9) || (Key >= Keys.A && Key <= Keys.Z)
                    || (Key >= Keys.NumPad0 && Key <= Keys.Divide) || (Key >= Keys.F1 && Key <= Keys.F11)
                    || (Key >= Keys.OemSemicolon && Key <= Keys.Oemtilde)
                    || (Key >= Keys.OemOpenBrackets && Key <= Keys.OemQuotes) || Key == Keys.OemBackslash;
            }
        }

        internal uint NativeModifiers
        {
            get
            {
                const uint noRepeat = 0x4000;
                uint modifiers = noRepeat;
                if ((Modifiers & Keys.Alt) != 0) modifiers |= 1;
                if ((Modifiers & Keys.Control) != 0) modifiers |= 2;
                if ((Modifiers & Keys.Shift) != 0) modifiers |= 4;
                return modifiers;
            }
        }

        public bool Equals(Hotkey other)
        {
            return Key == other.Key && Modifiers == other.Modifiers;
        }

        public override bool Equals(object other)
        {
            return other is Hotkey && Equals((Hotkey)other);
        }

        public override int GetHashCode()
        {
            return (int)Key | (int)Modifiers;
        }

        public override string ToString()
        {
            string prefix = "";
            if ((Modifiers & Keys.Control) != 0) prefix += "Ctrl+";
            if ((Modifiers & Keys.Alt) != 0) prefix += "Alt+";
            if ((Modifiers & Keys.Shift) != 0) prefix += "Shift+";
            return prefix + KeyLabel(Key);
        }

        private static string KeyLabel(Keys key)
        {
            if (key >= Keys.D0 && key <= Keys.D9)
                return ((int)key - (int)Keys.D0).ToString();
            if (key >= Keys.NumPad0 && key <= Keys.NumPad9)
                return "小键盘 " + ((int)key - (int)Keys.NumPad0);
            switch (key)
            {
                case Keys.Back: return "Backspace";
                case Keys.Escape: return "Esc";
                case Keys.Enter: return "Enter";
                case Keys.PageUp: return "Page Up";
                case Keys.PageDown: return "Page Down";
                case Keys.OemSemicolon: return ";";
                case Keys.Oemplus: return "=";
                case Keys.Oemcomma: return ",";
                case Keys.OemMinus: return "-";
                case Keys.OemPeriod: return ".";
                case Keys.OemQuestion: return "/";
                case Keys.Oemtilde: return "`";
                case Keys.OemOpenBrackets: return "[";
                case Keys.OemPipe: case Keys.OemBackslash: return "\\";
                case Keys.OemCloseBrackets: return "]";
                case Keys.OemQuotes: return "'";
                case Keys.Multiply: return "小键盘 *";
                case Keys.Add: return "小键盘 +";
                case Keys.Subtract: return "小键盘 -";
                case Keys.Decimal: return "小键盘 .";
                case Keys.Divide: return "小键盘 /";
            }
            return key.ToString();
        }
    }

    internal sealed class HotkeyWindow : NativeWindow, IDisposable
    {
        private const int WmHotkey = 0x0312;
        private const int WmOpen = 0x8017;
        private const string WindowName = "WindowHider.Hotkeys.3D1D603F";
        private readonly Dictionary<int, Hotkey> registered = new Dictionary<int, Hotkey>();
        internal event Action<Hotkey> Pressed;
        internal event Action OpenRequested;

        internal HotkeyWindow()
        {
            CreateHandle(new CreateParams { Caption = WindowName });
        }

        internal static void OpenExisting()
        {
            IntPtr target = FindWindow(null, WindowName);
            if (target == IntPtr.Zero)
                return;
            int processId;
            GetWindowThreadProcessId(target, out processId);
            AllowSetForegroundWindow(processId);
            PostMessage(target, WmOpen, IntPtr.Zero, IntPtr.Zero);
        }

        internal bool TryConfigure(Hotkey hide, Hotkey restore, out string error)
        {
            error = "";
            var added = new List<int>();
            foreach (var hotkey in new[] { hide, restore })
            {
                if (registered.ContainsValue(hotkey))
                    continue;
                int id = Register(hotkey);
                if (id == 0)
                {
                    foreach (int addedId in added)
                        Unregister(addedId);
                    error = hotkey + " 已被 Windows 或其他程序占用，请换一个组合。";
                    return false;
                }
                added.Add(id);
            }

            foreach (int id in new List<int>(registered.Keys))
            {
                if (!registered[id].Equals(hide) && !registered[id].Equals(restore))
                    Unregister(id);
            }
            return true;
        }

        internal void RegisterAvailable(Hotkey hotkey)
        {
            if (!registered.ContainsValue(hotkey))
                Register(hotkey);
        }

        private int Register(Hotkey hotkey)
        {
            int id = 1;
            while (registered.ContainsKey(id))
                id++;
            if (!RegisterHotKey(Handle, id, hotkey.NativeModifiers, (uint)hotkey.Key))
                return 0;
            registered.Add(id, hotkey);
            return id;
        }

        private void Unregister(int id)
        {
            UnregisterHotKey(Handle, id);
            registered.Remove(id);
        }

        protected override void WndProc(ref Message message)
        {
            if (message.Msg == WmHotkey)
            {
                Hotkey hotkey;
                long keys = message.LParam.ToInt64();
                if (registered.TryGetValue(message.WParam.ToInt32(), out hotkey) && Pressed != null
                    && (keys & 0xF) == (hotkey.NativeModifiers & 0xF) && ((keys >> 16) & 0xFFFF) == (int)hotkey.Key)
                    Pressed(hotkey);
                return;
            }
            if (message.Msg == WmOpen)
            {
                if (OpenRequested != null)
                    OpenRequested();
                return;
            }
            base.WndProc(ref message);
        }

        public void Dispose()
        {
            foreach (int id in new List<int>(registered.Keys))
                Unregister(id);
            DestroyHandle();
        }

        [DllImport("user32.dll")]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);

        [DllImport("user32.dll")]
        private static extern bool UnregisterHotKey(IntPtr window, int id);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindow(string className, string windowName);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(IntPtr window, out int processId);

        [DllImport("user32.dll")]
        private static extern bool AllowSetForegroundWindow(int processId);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
    }
}
