using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ChatModeHotkeys
{
    /// <summary>Keeps the login in Windows Credential Manager, encrypted for this Windows user.</summary>
    public class CredentialStore : ITokenStore
    {
        readonly string target;
        public CredentialStore(string target = "ChatModeHotkeys") { this.target = target; }

        public Tokens Load()
        {
            IntPtr p;
            if (!CredRead(target, 1, 0, out p)) return null;
            try
            {
                var c = (CREDENTIAL)Marshal.PtrToStructure(p, typeof(CREDENTIAL));
                var bytes = new byte[c.BlobSize];
                Marshal.Copy(c.Blob, bytes, 0, bytes.Length);
                return new JavaScriptSerializer().Deserialize<Tokens>(Encoding.UTF8.GetString(bytes));
            }
            finally { CredFree(p); }
        }

        public void Save(Tokens tokens)
        {
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(tokens));
            var blob = Marshal.AllocHGlobal(bytes.Length);
            try
            {
                Marshal.Copy(bytes, 0, blob, bytes.Length);
                var c = new CREDENTIAL
                {
                    Type = 1,       // generic
                    Persist = 2,    // this computer only, never roams
                    TargetName = target,
                    UserName = "twitch",
                    Blob = blob,
                    BlobSize = bytes.Length
                };
                if (!CredWrite(ref c, 0)) throw new Win32Exception();
            }
            finally { Marshal.FreeHGlobal(blob); }
        }

        public void Clear() { CredDelete(target, 1, 0); }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct CREDENTIAL
        {
            public int Flags, Type;
            public string TargetName, Comment;
            public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
            public int BlobSize;
            public IntPtr Blob;
            public int Persist, AttributeCount;
            public IntPtr Attributes;
            public string TargetAlias, UserName;
        }

        [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredRead(string target, int type, int flags, out IntPtr credential);
        [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool CredWrite(ref CREDENTIAL credential, int flags);
        [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode)]
        static extern bool CredDelete(string target, int type, int flags);
        [DllImport("advapi32.dll")]
        static extern void CredFree(IntPtr p);
    }

    /// <summary>Preferences. Nothing secret goes in here.</summary>
    public class Settings
    {
        public string ClientId = "";
        public string Channel = "";
        public int SubOnlyKey = (int)(Keys.Control | Keys.Alt | Keys.F9);
        public int EmoteOnlyKey = (int)(Keys.Control | Keys.Alt | Keys.F10);
        public int OpenChatKey = (int)(Keys.Control | Keys.Alt | Keys.F11);
        public int TimedKey = (int)(Keys.Control | Keys.Alt | Keys.F12);
        public int TimedSeconds = 60;
        public bool Sounds = true;
        public bool KeepBadge = true;
        public bool HideBadgeFromStream = true;
        public int Corner = 1; // top left, top right, bottom left, bottom right

        public static string DefaultPath
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "ChatModeHotkeys", "settings.json");
            }
        }

        public static Settings Load(string path)
        {
            Settings s = null;
            try { s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(path)); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            s = s ?? new Settings();
            s.ClientId = s.ClientId ?? "";
            s.Channel = s.Channel ?? "";
            s.TimedSeconds = Math.Max(5, Math.Min(3600, s.TimedSeconds));
            s.Corner = Math.Max(0, Math.Min(3, s.Corner));
            return s;
        }

        public void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, new JavaScriptSerializer().Serialize(this));
        }

        public Dictionary<ChatAction, Keys> Hotkeys()
        {
            return new Dictionary<ChatAction, Keys>
            {
                { ChatAction.ToggleSubOnly, (Keys)SubOnlyKey },
                { ChatAction.ToggleEmoteOnly, (Keys)EmoteOnlyKey },
                { ChatAction.OpenChat, (Keys)OpenChatKey },
                { ChatAction.TimedEmoteOnly, (Keys)TimedKey }
            };
        }

        public void SetHotkey(ChatAction action, Keys keys)
        {
            switch (action)
            {
                case ChatAction.ToggleSubOnly: SubOnlyKey = (int)keys; break;
                case ChatAction.ToggleEmoteOnly: EmoteOnlyKey = (int)keys; break;
                case ChatAction.OpenChat: OpenChatKey = (int)keys; break;
                case ChatAction.TimedEmoteOnly: TimedKey = (int)keys; break;
            }
        }
    }
}
