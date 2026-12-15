using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace ChatModeHotkeys
{
    /// <summary>The one window: log in, pick the channel, pick the keys. Changes save as they're made.</summary>
    public class SettingsWindow : Form
    {
        readonly Settings settings;
        readonly Label status = Words("", 13f, Look.Text), detail = Words("", 9.5f, Look.Dim);
        readonly Label code = Words("", 22f, Look.Text);
        readonly Button login, logout, copyLink;
        readonly FlowLayoutPanel codePanel;
        readonly TextBox channel, clientId;
        readonly Dictionary<ChatAction, KeyBox> keyBoxes = new Dictionary<ChatAction, KeyBox>();
        readonly Dictionary<ChatAction, Label> keyNotes = new Dictionary<ChatAction, Label>();

        public event Action LoginClicked = delegate { }, LogoutClicked = delegate { }, LoginCancelled = delegate { };
        public event Action OpenLinkClicked = delegate { }, CopyLinkClicked = delegate { };
        public event Action ChannelChanged = delegate { }, ClientIdChanged = delegate { };
        public event Action HotkeysChanged = delegate { }, PreferencesChanged = delegate { };
        public event Action<bool> RecordingKey = delegate { }, StartupChanged = delegate { };

        public SettingsWindow(Settings settings, bool askForClientId, bool startsWithWindows)
        {
            this.settings = settings;
            Text = "Chat Mode Hotkeys";
            Icon = Look.MakeIcon(Look.Sub);
            BackColor = Look.Back;
            ForeColor = Look.Text;
            Font = new Font("Segoe UI", 9.5f);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            AutoSize = true;
            AutoSizeMode = AutoSizeMode.GrowAndShrink;
            var page = new TableLayoutPanel { AutoSize = true, ColumnCount = 1, Padding = new Padding(20, 16, 20, 16) };
            Controls.Add(page);

            page.Controls.Add(status);
            page.Controls.Add(detail);

            clientId = Box(settings.ClientId, "Twitch client ID");
            clientId.Leave += delegate { CommitClientId(); };
            var clientPanel = Column(
                Words("Twitch client ID (this build has none; the README shows how to get one)", 9f, Look.Dim), clientId);
            clientPanel.Visible = askForClientId;
            page.Controls.Add(clientPanel);

            login = Push("Log in with Twitch", true, () => LoginClicked());
            logout = Push("Log out", false, () => LogoutClicked());
            page.Controls.Add(Row(login, logout));

            copyLink = Push("Copy link for a mod", false, () => CopyLinkClicked());
            codePanel = Column(
                Words("Approve this code on twitch.tv as the account that should change the chat mode.", 9.5f, Look.Text),
                code,
                Row(Push("Open on this PC", true, () => OpenLinkClicked()), copyLink,
                    Push("Cancel", false, () => LoginCancelled())),
                Words("A mod can approve it from their own PC. Only send the link to someone you trust.", 9f, Look.Dim));
            codePanel.Visible = false;
            page.Controls.Add(codePanel);

            page.Controls.Add(Heading("Channel"));
            channel = Box(settings.Channel, "Channel");
            channel.Leave += delegate { CommitChannel(); };
            page.Controls.Add(channel);
            page.Controls.Add(Words("Leave empty to use the channel of the account that's logged in.", 9f, Look.Dim));

            page.Controls.Add(Heading("Hotkeys"));
            var grid = new TableLayoutPanel { AutoSize = true, ColumnCount = 4, Margin = new Padding(0) };
            AddKey(grid, ChatAction.ToggleSubOnly, "Sub-only on / off");
            AddKey(grid, ChatAction.ToggleEmoteOnly, "Emote-only on / off");
            AddKey(grid, ChatAction.OpenChat, "Open chat (both off)");
            AddKey(grid, ChatAction.TimedEmoteOnly, "Emote-only for a while");
            page.Controls.Add(grid);
            var seconds = new NumericUpDown
            {
                Minimum = 5, Maximum = 3600, Value = settings.TimedSeconds, Width = 70,
                BackColor = Look.Panel, ForeColor = Look.Text, AccessibleName = "Seconds of timed emote-only"
            };
            seconds.ValueChanged += delegate { settings.TimedSeconds = (int)seconds.Value; PreferencesChanged(); };
            page.Controls.Add(Row(Beside("\"For a while\" lasts"), seconds, Beside("seconds, then turns itself off.")));

            page.Controls.Add(Heading("On screen"));
            page.Controls.Add(Check("Keep the mode badge on screen (off: shows for 3 seconds)", settings.KeepBadge, v => settings.KeepBadge = v));
            page.Controls.Add(Check("Hide the badge from stream capture", settings.HideBadgeFromStream, v => settings.HideBadgeFromStream = v));
            page.Controls.Add(Check("Play a sound when the mode changes", settings.Sounds, v => settings.Sounds = v));
            var corner = new ComboBox
            {
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, Width = 130,
                BackColor = Look.Panel, ForeColor = Look.Text, AccessibleName = "Badge corner"
            };
            corner.Items.AddRange(new object[] { "Top left", "Top right", "Bottom left", "Bottom right" });
            corner.SelectedIndex = settings.Corner;
            corner.SelectedIndexChanged += delegate { settings.Corner = corner.SelectedIndex; PreferencesChanged(); };
            page.Controls.Add(Row(Beside("Badge corner"), corner));
            var startup = new CheckBox { Text = "Start with Windows", Checked = startsWithWindows, AutoSize = true };
            startup.CheckedChanged += delegate { StartupChanged(startup.Checked); };
            page.Controls.Add(startup);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // A login code shown on stream could be approved by a viewer, so capture never sees this window.
            Look.HideFromCapture(this, true);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (e.CloseReason != CloseReason.UserClosing) return;
            e.Cancel = true;
            CommitClientId();
            CommitChannel();
            Hide();
        }

        public void ShowState(ChatController chat, bool hasLogin)
        {
            status.Text = chat.Describe();
            status.ForeColor = chat.Ready ? Look.For(chat) : Look.Text;
            string info = chat.Ready
                ? chat.Problem ?? "Channel " + chat.Channel.Login + ", logged in as " + chat.Account.Login
                : hasLogin ? "" : "Hotkeys work once someone logs in.";
            detail.Text = info;
            detail.Visible = info != "";
            logout.Visible = hasLogin;
            login.Text = hasLogin ? "Use another account" : "Log in with Twitch";
        }

        public void ShowCode(string userCode)
        {
            code.Text = userCode ?? "";
            codePanel.Visible = userCode != null;
            copyLink.Text = "Copy link for a mod";
        }

        public void LinkCopied() { copyLink.Text = "Link copied"; }

        public void ShowTakenKeys(List<ChatAction> taken)
        {
            foreach (var pair in keyNotes)
                pair.Value.Text = taken.Contains(pair.Key) ? "In use by another app. Pick another." : "";
        }

        void CommitChannel()
        {
            string value = channel.Text.Trim();
            if (value == settings.Channel) return;
            settings.Channel = value;
            ChannelChanged();
        }

        void CommitClientId()
        {
            string value = clientId.Text.Trim();
            if (value == settings.ClientId) return;
            settings.ClientId = value;
            ClientIdChanged();
        }

        void AddKey(TableLayoutPanel grid, ChatAction action, string label)
        {
            var box = new KeyBox(settings.Hotkeys()[action]) { Width = 170, AccessibleName = label + " hotkey" };
            var note = Words("", 9f, Look.Error);
            note.Margin = new Padding(6, 8, 0, 0);
            box.Recording += on => RecordingKey(on);
            box.Picked += keys =>
            {
                // One key does one thing: taking a key clears it from whichever action had it.
                foreach (var other in keyBoxes)
                    if (keys != Keys.None && other.Key != action && other.Value.Value == keys)
                    {
                        other.Value.Value = Keys.None;
                        settings.SetHotkey(other.Key, Keys.None);
                    }
                settings.SetHotkey(action, keys);
                HotkeysChanged();
            };
            var clear = Push("Clear", false, () => box.Pick(Keys.None));
            clear.Margin = new Padding(6, 2, 0, 2);
            clear.AccessibleName = "Clear " + label + " hotkey";
            keyBoxes[action] = box;
            keyNotes[action] = note;
            grid.Controls.Add(Beside(label));
            grid.Controls.Add(box);
            grid.Controls.Add(clear);
            grid.Controls.Add(note);
        }

        CheckBox Check(string label, bool value, Action<bool> set)
        {
            var box = new CheckBox { Text = label, Checked = value, AutoSize = true };
            box.CheckedChanged += delegate { set(box.Checked); PreferencesChanged(); };
            return box;
        }

        static Label Words(string text, float size, Color color)
        {
            return new Label
            {
                Text = text, AutoSize = true, ForeColor = color, UseMnemonic = false, Margin = new Padding(0, 2, 0, 4),
                Font = new Font(size > 12 ? "Segoe UI Semibold" : "Segoe UI", size)
            };
        }

        static Label Beside(string text)
        {
            var label = Words(text, 9.5f, Look.Text);
            label.Margin = new Padding(0, 7, 10, 0);
            return label;
        }

        static Label Heading(string text)
        {
            var label = Words(text, 12.5f, Look.Text);
            label.Margin = new Padding(0, 16, 0, 4);
            return label;
        }

        static TextBox Box(string text, string name)
        {
            return new TextBox
            {
                Text = text, Width = 280, BackColor = Look.Panel, ForeColor = Look.Text,
                BorderStyle = BorderStyle.FixedSingle, AccessibleName = name, Margin = new Padding(0, 2, 0, 4)
            };
        }

        static Button Push(string text, bool primary, Action click)
        {
            var b = new Button
            {
                Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, Margin = new Padding(0, 4, 8, 4),
                Padding = new Padding(6, 1, 6, 1), ForeColor = Color.White,
                BackColor = primary ? Color.FromArgb(119, 44, 232) : Look.Panel
            };
            b.FlatAppearance.BorderColor = primary ? b.BackColor : Look.Line;
            b.Click += delegate { click(); };
            return b;
        }

        static FlowLayoutPanel Row(params Control[] items)
        {
            var p = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0) };
            p.Controls.AddRange(items);
            return p;
        }

        static FlowLayoutPanel Column(params Control[] items)
        {
            var p = Row(items);
            p.FlowDirection = FlowDirection.TopDown;
            p.Margin = new Padding(0, 8, 0, 8);
            return p;
        }
    }

    /// <summary>Click it, press the keys. Escape keeps the old ones.</summary>
    public class KeyBox : Button
    {
        Keys value;
        bool recording;
        public event Action<Keys> Picked = delegate { };
        public event Action<bool> Recording = delegate { };

        public KeyBox(Keys value)
        {
            Height = 30;
            FlatStyle = FlatStyle.Flat;
            BackColor = Look.Panel;
            FlatAppearance.BorderColor = Look.Line;
            Value = value;
        }

        public Keys Value { get { return value; } set { this.value = value; Text = Hotkeys.Name(value); } }

        public void Pick(Keys keys)
        {
            Value = keys;
            Picked(keys);
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (recording) return;
            recording = true;
            Text = "Press the keys...";
            FlatAppearance.BorderColor = Look.Sub;
            Recording(true);
        }

        void Stop()
        {
            if (!recording) return;
            recording = false;
            Text = Hotkeys.Name(value);
            FlatAppearance.BorderColor = Look.Line;
            Recording(false);
        }

        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Stop(); }

        protected override bool ProcessCmdKey(ref Message m, Keys keys)
        {
            if (!recording) return base.ProcessCmdKey(ref m, keys);
            var key = keys & Keys.KeyCode;
            bool modifier = key == Keys.ControlKey || key == Keys.ShiftKey || key == Keys.Menu;
            if (keys == Keys.Escape) Stop();
            else if (Hotkeys.Allowed(keys)) { Stop(); Pick(keys); }
            else if (!modifier) Text = "Add Ctrl or Alt";
            return true;
        }
    }
}
