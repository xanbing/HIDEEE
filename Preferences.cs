using System;
using System.Collections.Generic;
using System.IO;
using System.Windows.Forms;
using System.Xml;

namespace WindowHider
{
    internal sealed class SavedWindow
    {
        internal string Path { get; private set; }
        internal string ClassName { get; private set; }
        internal string Title { get; private set; }

        internal SavedWindow(string path, string className, string title)
        {
            Path = path;
            ClassName = className;
            Title = title;
        }

        internal bool Matches(WindowTarget target)
        {
            return String.Equals(Path, target.ProcessPath, StringComparison.OrdinalIgnoreCase)
                && ClassName == target.ClassName && Title == target.Title;
        }
    }

    internal sealed class Preferences
    {
        internal static readonly Hotkey DefaultHide = new Hotkey(Keys.Q, Keys.Alt);
        internal static readonly Hotkey DefaultRestore = new Hotkey(Keys.P, Keys.Alt);
        internal static readonly Hotkey DefaultTrayHide = new Hotkey(Keys.D1, Keys.Control);
        internal static readonly Hotkey DefaultTrayRestore = new Hotkey(Keys.D2, Keys.Control);
        internal Hotkey Hide = DefaultHide;
        internal Hotkey Restore = DefaultRestore;
        internal Hotkey TrayHide = DefaultTrayHide;
        internal Hotkey TrayRestore = DefaultTrayRestore;
        internal List<SavedWindow> Targets = new List<SavedWindow>();
        internal readonly HashSet<string> TrayIconKeys = new HashSet<string>(StringComparer.Ordinal);
        private readonly string path;

        internal Preferences(string path)
        {
            this.path = path;
            Load();
        }

        private void Load()
        {
            try
            {
                using (var reader = XmlReader.Create(path, new XmlReaderSettings { MaxCharactersInDocument = 1000000 }))
                {
                    var document = new XmlDocument { XmlResolver = null };
                    document.Load(reader);
                    XmlElement root = document.DocumentElement;
                    if (root == null || root.Name != "windowHider")
                        return;

                    Hotkey hide = ReadHotkey(root, "hide");
                    Hotkey restore = ReadHotkey(root, "restore");
                    if (hide.IsValid && restore.IsValid && !hide.Equals(restore))
                    {
                        Hide = hide;
                        Restore = restore;
                    }
                    var used = new HashSet<Hotkey> { Hide, Restore };
                    TrayHide = ReadUniqueHotkey(root, "trayHide", DefaultTrayHide, used);
                    TrayRestore = ReadUniqueHotkey(root, "trayRestore", DefaultTrayRestore, used);
                    foreach (XmlElement item in root.SelectNodes("window"))
                    {
                        string executable = item.GetAttribute("path");
                        string title = item.GetAttribute("title");
                        if (executable.Length != 0 && title.Length != 0)
                            Targets.Add(new SavedWindow(executable, item.GetAttribute("class"), title));
                    }
                    foreach (XmlElement item in root.SelectNodes("trayIcon"))
                    {
                        string key = item.GetAttribute("key");
                        if (key.Length != 0 && key != "hideee")
                            TrayIconKeys.Add(key);
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (XmlException) { }
        }

        private static Hotkey ReadHotkey(XmlElement root, string name)
        {
            var element = root[name];
            int key, modifiers;
            if (element != null && Int32.TryParse(element.GetAttribute("key"), out key)
                && Int32.TryParse(element.GetAttribute("modifiers"), out modifiers))
                return new Hotkey((Keys)key, (Keys)modifiers);
            return new Hotkey();
        }

        private static Hotkey ReadUniqueHotkey(XmlElement root, string name, Hotkey fallback, HashSet<Hotkey> used)
        {
            Hotkey saved = ReadHotkey(root, name);
            if (saved.IsValid && used.Add(saved))
                return saved;
            if (used.Add(fallback))
                return fallback;

            // Existing profiles may already use the new tray defaults for windows.
            for (Keys key = Keys.D3; key <= Keys.D5; key++)
            {
                var alternative = new Hotkey(key, Keys.Control);
                if (used.Add(alternative))
                    return alternative;
            }
            return fallback;
        }

        internal bool Save()
        {
            string temporary = path + ".tmp";
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path));
                using (var writer = XmlWriter.Create(temporary, new XmlWriterSettings { Indent = true }))
                {
                    writer.WriteStartElement("windowHider");
                    WriteHotkey(writer, "hide", Hide);
                    WriteHotkey(writer, "restore", Restore);
                    WriteHotkey(writer, "trayHide", TrayHide);
                    WriteHotkey(writer, "trayRestore", TrayRestore);
                    foreach (SavedWindow window in Targets)
                    {
                        writer.WriteStartElement("window");
                        writer.WriteAttributeString("path", window.Path);
                        writer.WriteAttributeString("class", window.ClassName);
                        writer.WriteAttributeString("title", window.Title);
                        writer.WriteEndElement();
                    }
                    foreach (string key in TrayIconKeys)
                    {
                        writer.WriteStartElement("trayIcon");
                        writer.WriteAttributeString("key", key);
                        writer.WriteEndElement();
                    }
                    writer.WriteEndElement();
                }
                if (File.Exists(path))
                    File.Replace(temporary, path, null);
                else
                    File.Move(temporary, path);
                return true;
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
            catch (ArgumentException) { return false; }
            finally
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }

        private static void WriteHotkey(XmlWriter writer, string name, Hotkey hotkey)
        {
            writer.WriteStartElement(name);
            writer.WriteAttributeString("key", ((int)hotkey.Key).ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteAttributeString("modifiers", ((int)hotkey.Modifiers).ToString(System.Globalization.CultureInfo.InvariantCulture));
            writer.WriteEndElement();
        }
    }
}
