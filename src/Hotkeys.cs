using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace ChatModeHotkeys
{
    /// <summary>
    /// Global hotkeys through RegisterHotKey: Windows tells the app only about the keys it asked for.
    /// There's no keyboard hook, so the app never sees other typing.
    /// </summary>
    public class Hotkeys : NativeWindow, IDisposable
    {
        const int WM_HOTKEY = 0x0312, MOD_NOREPEAT = 0x4000;
        public event Action<ChatAction> Pressed = delegate { };
        readonly List<int> registered = new List<int>();

        public Hotkeys() { CreateHandle(new CreateParams()); }

        /// <summary>Replaces all hotkeys. Returns the actions whose key another app already holds.</summary>
        public List<ChatAction> Set(Dictionary<ChatAction, Keys> keys)
        {
            Clear();
            var taken = new List<ChatAction>();
            foreach (var pair in keys)
            {
                if (pair.Value == Keys.None) continue;
                int mods = MOD_NOREPEAT;
                if ((pair.Value & Keys.Alt) != 0) mods |= 1;
                if ((pair.Value & Keys.Control) != 0) mods |= 2;
                if ((pair.Value & Keys.Shift) != 0) mods |= 4;
                int id = (int)pair.Key + 1;
                if (RegisterHotKey(Handle, id, mods, (int)(pair.Value & Keys.KeyCode))) registered.Add(id);
                else taken.Add(pair.Key);
            }
            return taken;
        }

        public void Clear()
        {
            foreach (int id in registered) UnregisterHotKey(Handle, id);
            registered.Clear();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_HOTKEY) Pressed((ChatAction)(m.WParam.ToInt32() - 1));
            base.WndProc(ref m);
        }

        public void Dispose() { Clear(); DestroyHandle(); }

        /// <summary>Keys that are safe to take from every other app without Ctrl or Alt.</summary>
        public static bool Allowed(Keys keys)
        {
            var key = keys & Keys.KeyCode;
            if (key == Keys.None || key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu
                || key == Keys.LWin || key == Keys.RWin) return false;
            if ((keys & (Keys.Control | Keys.Alt)) != 0) return true;
            return (key >= Keys.F1 && key <= Keys.F24) || (key >= Keys.NumPad0 && key <= Keys.Divide)
                || key == Keys.Pause || key == Keys.Scroll;
        }

        public static string Name(Keys keys)
        {
            if (keys == Keys.None) return "None";
            var key = keys & Keys.KeyCode;
            string name = key >= Keys.D0 && key <= Keys.D9 ? ((int)(key - Keys.D0)).ToString() : key.ToString();
            return ((keys & Keys.Control) != 0 ? "Ctrl + " : "") + ((keys & Keys.Alt) != 0 ? "Alt + " : "")
                + ((keys & Keys.Shift) != 0 ? "Shift + " : "") + name;
        }

        [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr hwnd, int id, int mods, int key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
    }
}
