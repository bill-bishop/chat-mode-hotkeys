using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Chat Mode Hotkeys")]
[assembly: AssemblyProduct("Chat Mode Hotkeys")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: TargetFramework(".NETFramework,Version=v4.8")]

namespace ChatModeHotkeys
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            bool first;
            using (new Mutex(true, @"Local\ChatModeHotkeys", out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\ChatModeHotkeys.Show"))
            {
                if (!first) { show.Set(); return; } // already running: bring its window up instead
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new TrayApp(show, Array.IndexOf(args, "--quiet") >= 0));
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run", RunName = "ChatModeHotkeys";

        readonly string settingsPath = Settings.DefaultPath;
        readonly Settings settings;
        readonly SettingsWindow window;
        readonly Badge badge = new Badge();
        readonly Hotkeys hotkeys = new Hotkeys();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer second = new System.Windows.Forms.Timer { Interval = 1000 };
        Twitch twitch;
        ChatController chat;
        CancellationTokenSource loggingIn;
        DeviceLogin login;
        Color iconColor = Color.Empty;
        DateTime flashUntil;
        string flashText;
        bool flashError;

        public TrayApp(EventWaitHandle show, bool quiet)
        {
            settings = Settings.Load(settingsPath);
            window = new SettingsWindow(settings, ClientId.BuiltIn == "", StartsWithWindows());
            window.LoginClicked += LogIn;
            window.LogoutClicked += async () => { CancelLogin(); await FinishTimer(); await chat.LogOut(); };
            window.LoginCancelled += CancelLogin;
            window.OpenLinkClicked += () => { if (login != null) Process.Start(login.Url); };
            window.CopyLinkClicked += () => { if (login != null) { Clipboard.SetText(login.Url); window.LinkCopied(); } };
            window.ChannelChanged += async () => { Save(); await FinishTimer(); await chat.Connect(settings.Channel); };
            window.ClientIdChanged += () => { Save(); CancelLogin(); Start(); };
            window.HotkeysChanged += () => { Save(); SetHotkeys(); };
            window.PreferencesChanged += () =>
            {
                Save();
                Look.HideFromCapture(badge, settings.HideBadgeFromStream);
                Refresh();
            };
            window.RecordingKey += on => { if (on) hotkeys.Clear(); else SetHotkeys(); };
            window.StartupChanged += SetStartsWithWindows;

            hotkeys.Pressed += async action => await chat.Do(action, settings.TimedSeconds);
            SetHotkeys();

            var menu = new ContextMenuStrip();
            AddAction(menu, "Sub-only on / off", ChatAction.ToggleSubOnly);
            AddAction(menu, "Emote-only on / off", ChatAction.ToggleEmoteOnly);
            AddAction(menu, "Open chat", ChatAction.OpenChat);
            AddAction(menu, "Emote-only for a while", ChatAction.TimedEmoteOnly);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("Settings", null, (s, e) => ShowWindow());
            menu.Items.Add("Exit", null, async (s, e) => await Quit());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };

            Look.HideFromCapture(badge, settings.HideBadgeFromStream);
            Start();
            tray.Visible = true;

            second.Tick += async (s, e) =>
            {
                if (show.WaitOne(0)) ShowWindow();
                Refresh();
                await chat.Tick();
            };
            second.Start();
            if (!quiet || !twitch.HasLogin) ShowWindow();
        }

        string ActiveClientId { get { return ClientId.BuiltIn != "" ? ClientId.BuiltIn : settings.ClientId; } }

        async void Start()
        {
            twitch = new Twitch(ActiveClientId, new CredentialStore());
            chat = new ChatController(twitch);
            chat.Changed += Refresh;
            chat.Announced += (text, tone) =>
            {
                flashText = text;
                flashError = tone == Tone.Error;
                flashUntil = DateTime.UtcNow.AddSeconds(3);
                if (settings.Sounds) Sounds.Play(tone);
                Refresh();
            };
            await chat.Connect(settings.Channel);
        }

        async void LogIn()
        {
            if (ActiveClientId == "")
            {
                MessageBox.Show(window, "Paste a Twitch client ID first. The README shows how to get one.", window.Text);
                return;
            }
            CancelLogin();
            var mine = loggingIn = new CancellationTokenSource();
            try
            {
                var started = await twitch.StartLogin();
                if (mine.IsCancellationRequested) return;
                login = started;
                window.ShowCode(login.UserCode);
                await twitch.FinishLogin(started, mine.Token);
                CancelLogin();
                await chat.Connect(settings.Channel);
            }
            catch (OperationCanceledException) { }
            catch (Exception e)
            {
                if (mine.IsCancellationRequested) return;
                CancelLogin();
                MessageBox.Show(window, "Couldn't log in. " + e.Message, window.Text);
            }
        }

        void CancelLogin()
        {
            if (loggingIn != null) loggingIn.Cancel();
            loggingIn = null;
            login = null;
            window.ShowCode(null);
        }

        void Refresh()
        {
            window.ShowState(chat, twitch.HasLogin);
            var color = Look.For(chat);
            if (color != iconColor)
            {
                iconColor = color;
                var old = tray.Icon;
                tray.Icon = Look.MakeIcon(color);
                if (old != null) old.Dispose();
            }
            string tip = "Chat Mode Hotkeys: " + chat.Describe();
            tray.Text = tip.Length > 63 ? tip.Substring(0, 63) : tip;

            bool flashing = DateTime.UtcNow < flashUntil;
            if (flashing && flashError) badge.Display(flashText, Look.Error, settings.Corner);
            else if (chat.Ready && chat.Problem != null) badge.Display(chat.Problem, Look.Error, settings.Corner);
            else if (chat.Ready && (flashing || settings.KeepBadge)) badge.Display(chat.Describe(), color, settings.Corner);
            else if (badge.Visible) badge.Hide();
        }

        void AddAction(ContextMenuStrip menu, string text, ChatAction action)
        {
            menu.Items.Add(text, null, async (s, e) => await chat.Do(action, settings.TimedSeconds));
        }

        void SetHotkeys() { window.ShowTakenKeys(hotkeys.Set(settings.Hotkeys())); }

        void Save()
        {
            try { settings.Save(settingsPath); }
            catch (Exception e) { MessageBox.Show(window, "Couldn't save settings. " + e.Message, window.Text); }
        }

        void ShowWindow()
        {
            window.Show();
            window.WindowState = FormWindowState.Normal;
            window.Activate();
        }

        async Task FinishTimer()
        {
            try { await chat.EndTimer(); }
            catch (Exception) { } // the user is leaving this channel or the app; don't hold them up
        }

        async Task Quit()
        {
            second.Stop();
            CancelLogin();
            await FinishTimer();
            hotkeys.Dispose();
            tray.Dispose();
            ExitThread();
        }

        static bool StartsWithWindows()
        {
            using (var key = Registry.CurrentUser.OpenSubKey(RunKey))
                return key != null && key.GetValue(RunName) != null;
        }

        static void SetStartsWithWindows(bool on)
        {
            using (var key = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) key.SetValue(RunName, "\"" + Application.ExecutablePath + "\" --quiet");
                else key.DeleteValue(RunName, false);
            }
        }
    }
}
