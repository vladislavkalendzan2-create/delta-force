using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Input;

namespace DFOverlay
{
    internal struct Shortcut : IEquatable<Shortcut>
    {
        public static readonly Shortcut Default = new Shortcut(1, 0x74);
        public readonly uint Modifiers;
        public readonly int VirtualKey;

        public Shortcut(uint modifiers, int virtualKey)
        {
            Modifiers = modifiers;
            VirtualKey = virtualKey;
        }

        public bool Equals(Shortcut other)
        {
            return Modifiers == other.Modifiers && VirtualKey == other.VirtualKey;
        }

        public static Shortcut FromKeyboard(KeyEventArgs e)
        {
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            if (key == Key.ImeProcessed) key = e.ImeProcessedKey;
            if (key == Key.DeadCharProcessed) key = e.DeadCharProcessedKey;
            if (key == Key.LeftAlt || key == Key.RightAlt || key == Key.LeftCtrl || key == Key.RightCtrl ||
                key == Key.LeftShift || key == Key.RightShift || key == Key.LWin || key == Key.RWin)
                return new Shortcut();
            uint modifiers = 0;
            ModifierKeys keys = Keyboard.Modifiers;
            if ((keys & ModifierKeys.Alt) != 0) modifiers |= 1;
            if ((keys & ModifierKeys.Control) != 0) modifiers |= 2;
            if ((keys & ModifierKeys.Shift) != 0) modifiers |= 4;
            if ((keys & ModifierKeys.Windows) != 0) modifiers |= 8;
            return new Shortcut(modifiers, KeyInterop.VirtualKeyFromKey(key));
        }

        public override string ToString()
        {
            var pieces = new List<string>();
            if ((Modifiers & 2) != 0) pieces.Add("Ctrl");
            if ((Modifiers & 1) != 0) pieces.Add("Alt");
            if ((Modifiers & 4) != 0) pieces.Add("Shift");
            if ((Modifiers & 8) != 0) pieces.Add("Win");
            if (VirtualKey >= 0x30 && VirtualKey <= 0x5A) pieces.Add(((char)VirtualKey).ToString());
            else if (VirtualKey >= 0x60 && VirtualKey <= 0x69) pieces.Add("Num " + (VirtualKey - 0x60));
            else if (VirtualKey == 0x1B) pieces.Add("Esc");
            else if (VirtualKey == 0x20) pieces.Add("Пробел");
            else if (VirtualKey == 0x0D) pieces.Add("Enter");
            else pieces.Add(KeyInterop.KeyFromVirtualKey(VirtualKey).ToString());
            return String.Join(" + ", pieces);
        }
    }

    internal sealed class Preferences
    {
        public static readonly string Folder = GetProfileFolder();
        public static readonly string FilePath = Path.Combine(Folder, "settings-1.4.1.txt");
        public int Background = 100, Brightness = 90, Weight = 40, TextSize = 14;
        public int Left = Int32.MinValue, Top = Int32.MinValue, Width = 380, Height = 550;
        public bool Pinned = true;
        public Shortcut Binding = Shortcut.Default;

        static string GetProfileFolder()
        {
            string overridePath = Environment.GetEnvironmentVariable("DF_OVERLAY_PROFILE_DIR");
            if (!String.IsNullOrWhiteSpace(overridePath) && Path.IsPathRooted(overridePath)) return overridePath;
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DFOverlay");
        }

        public static Preferences Load()
        {
            var result = new Preferences();
            try
            {
                if (!File.Exists(FilePath))
                {
                    string legacy = Path.Combine(Folder, "settings.txt");
                    if (!File.Exists(legacy)) return result;
                    string[] parts = File.ReadAllText(legacy).Split('|');
                    if (parts.Length >= 6)
                    {
                        result.Left = Number(parts[0], result.Left);
                        result.Top = Number(parts[1], result.Top);
                        result.Width = Number(parts[2], result.Width);
                        result.Height = Number(parts[3], result.Height);
                        result.Pinned = parts[5].Trim() == "1";
                        double opacity;
                        if (Double.TryParse(parts[4], NumberStyles.Float, CultureInfo.InvariantCulture, out opacity) &&
                            opacity >= 0 && opacity <= 1) result.Background = (int)Math.Round(opacity * 100);
                    }
                    return result;
                }
                var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string line in File.ReadLines(FilePath))
                {
                    int split = line.IndexOf('=');
                    if (split > 0) values[line.Substring(0, split)] = line.Substring(split + 1);
                }
                result.Background = Bounded(values, "Background", result.Background, 0, 100);
                result.Brightness = Bounded(values, "Brightness", result.Brightness, 30, 100);
                result.Weight = Bounded(values, "Weight", result.Weight, 0, 100);
                result.TextSize = Bounded(values, "TextSize", result.TextSize, 12, 22);
                result.Left = Bounded(values, "Left", result.Left, Int32.MinValue, Int32.MaxValue);
                result.Top = Bounded(values, "Top", result.Top, Int32.MinValue, Int32.MaxValue);
                result.Width = Bounded(values, "Width", result.Width, 320, 8192);
                result.Height = Bounded(values, "Height", result.Height, 420, 8192);
                result.Pinned = Bounded(values, "TopMost", 1, 0, 1) == 1;
                result.Binding = new Shortcut((uint)Bounded(values, "Modifiers", 1, 0, 15), Bounded(values, "Key", 0x74, 1, 254));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return result;
        }

        static int Number(string value, int fallback)
        {
            int parsed;
            return Int32.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed) ? parsed : fallback;
        }

        static int Bounded(Dictionary<string, string> values, string name, int fallback, int min, int max)
        {
            string value;
            return values.TryGetValue(name, out value) ? Math.Max(min, Math.Min(max, Number(value, fallback))) : fallback;
        }

        public void Save()
        {
            string content = String.Format(CultureInfo.InvariantCulture,
                "Background={0}\nBrightness={1}\nWeight={2}\nTextSize={3}\nLeft={4}\nTop={5}\nWidth={6}\nHeight={7}\nTopMost={8}\nModifiers={9}\nKey={10}\n",
                Background, Brightness, Weight, TextSize, Left, Top, Width, Height, Pinned ? 1 : 0, Binding.Modifiers, Binding.VirtualKey);
            WriteFile(FilePath, content);
        }

        public static void WriteFile(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string pending = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(pending, content, Handbook.Utf8);
                if (File.Exists(path)) File.Replace(pending, path, null);
                else File.Move(pending, path);
            }
            finally
            {
                try { File.Delete(pending); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
    }

    internal static class Native
    {
        public const int HotkeyMessage = 0x0312;
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, int key);
        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnregisterHotKey(IntPtr window, int id);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr window);
    }
}
