using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace ChatModeHotkeys
{
    /// <summary>Runs the app's actions against a fake Twitch that answers over real HTTP.</summary>
    static class Tests
    {
        static FakeTwitch fake;
        static MemoryStore store;
        static DateTime clock;
        static ChatController chat;
        static List<string> said;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Length == 2 && args[0] == "--screenshots") { Screenshots(args[1]); return 0; }
            var tests = new Dictionary<string, Func<Task>>
            {
                { "sub-only turns on, then off, and leaves emote-only alone", SubOnly },
                { "open chat turns both off", OpenChat },
                { "timed emote-only turns itself off", Timed },
                { "timed emote-only retries until Twitch accepts it", TimedRetries },
                { "timed emote-only doesn't take over a mode a mod set", TimedWhenAlreadyOn },
                { "a mod turning emote-only off cancels the timer", TimerCancelledByMod },
                { "a change made by a mod shows up", ModChange },
                { "a toggle does what the badge implies, even if a mod just beat you to it", ToggleFollowsScreen },
                { "mashing a key counts once", Mashing },
                { "an expired access token is refreshed and the new refresh token kept", RefreshWorks },
                { "calls at the same time refresh once", RefreshOnce },
                { "a dead login asks to log in again and is deleted", DeadLogin },
                { "an outage during refresh keeps the login", OutageKeepsLogin },
                { "an account that isn't a mod is told so", NotAMod },
                { "an unknown channel is named", UnknownChannel },
                { "starting offline connects once Twitch is back", Reconnects },
                { "the login is validated every hour", HourlyValidate },
                { "logging in waits for approval and needs no secret", DeviceLoginWorks },
                { "a login link that isn't Twitch's is refused", BadLink },
                { "logging out revokes the token and forgets it", LogsOut },
                { "Windows Credential Manager keeps and forgets a login", CredentialRoundTrip },
                { "settings survive a restart and a broken file", SettingsRoundTrip },
                { "plain letters can't be hotkeys", HotkeyRules },
                { "a key press reaches the app, and a taken key is reported", HotkeyPress },
            };
            int failed = 0;
            foreach (var test in tests)
            {
                using (fake = new FakeTwitch())
                {
                    store = new MemoryStore { Tokens = new Tokens { Access = "access1", Refresh = "refresh1" } };
                    clock = new DateTime(2026, 1, 1);
                    said = new List<string>();
                    try { test.Value().GetAwaiter().GetResult(); Console.WriteLine("ok    " + test.Key); }
                    catch (Exception e) { failed++; Console.WriteLine("FAIL  " + test.Key + "\n      " + e); }
                }
            }
            Console.WriteLine(failed == 0 ? tests.Count + " passed" : failed + " FAILED");
            return failed == 0 ? 0 : 1;
        }

        static Twitch Client() { return new Twitch("client", store, fake.Url, fake.Url); }

        static async Task Connect(string channel = "streamer")
        {
            chat = new ChatController(Client(), () => clock);
            chat.Announced += (text, tone) => said.Add(text);
            await chat.Connect(channel);
        }

        static async Task Later(int seconds) { clock = clock.AddSeconds(seconds); await chat.Tick(); }

        static void Is(object actual, object expected)
        {
            if (!Equals(actual, expected)) throw new Exception("expected <" + expected + "> but got <" + actual + ">");
        }

        static async Task SubOnly()
        {
            fake.Emote = true;
            await Connect();
            Is(chat.Describe(), "Emote-only");
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(fake.Sub, true); Is(fake.Emote, true); Is(said.Last(), "Sub-only + Emote-only");
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(fake.Sub, false); Is(fake.Emote, true);
        }

        static async Task OpenChat()
        {
            fake.Sub = fake.Emote = true;
            await Connect();
            await chat.Do(ChatAction.OpenChat, 60);
            Is(fake.Sub, false); Is(fake.Emote, false); Is(said.Last(), "Chat open");
        }

        static async Task Timed()
        {
            await Connect();
            await chat.Do(ChatAction.TimedEmoteOnly, 60);
            Is(fake.Emote, true); Is(said.Last(), "Emote-only 60s");
            await Later(59); Is(fake.Emote, true);
            await Later(1); Is(fake.Emote, false); Is(said.Last(), "Chat open");
        }

        static async Task TimedRetries()
        {
            await Connect();
            await chat.Do(ChatAction.TimedEmoteOnly, 60);
            fake.Down = true;
            await Later(60); Is(fake.Emote, true);
            fake.Down = false;
            await Later(5); Is(fake.Emote, false);
        }

        static async Task TimedWhenAlreadyOn()
        {
            fake.Emote = true;
            await Connect();
            await chat.Do(ChatAction.TimedEmoteOnly, 60);
            await Later(120); Is(fake.Emote, true);
        }

        static async Task TimerCancelledByMod()
        {
            await Connect();
            await chat.Do(ChatAction.TimedEmoteOnly, 60);
            fake.Emote = false;
            await Later(10); Is(chat.TimerRunning, false);
            fake.Emote = true;
            await Later(60); Is(fake.Emote, true);
        }

        static async Task ModChange()
        {
            await Connect();
            fake.Sub = true;
            await Later(5); Is(chat.Describe(), "Sub-only");
        }

        static async Task ToggleFollowsScreen()
        {
            await Connect();
            fake.Sub = true; // the badge still says "Chat open"
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(fake.Sub, true);
        }

        static async Task Mashing()
        {
            await Connect();
            fake.DelayMs = 100;
            await Task.WhenAll(chat.Do(ChatAction.ToggleSubOnly, 60), chat.Do(ChatAction.ToggleSubOnly, 60));
            Is(fake.Sub, true);
        }

        static async Task RefreshWorks()
        {
            await Connect();
            fake.Access = "expired elsewhere";
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(fake.Sub, true); Is(store.Tokens.Refresh, "refresh2"); Is(fake.SawSecret, false);
        }

        static async Task RefreshOnce()
        {
            var twitch = Client();
            fake.Access = "expired elsewhere";
            fake.DelayMs = 50;
            await Task.WhenAll(twitch.GetModes("1"), twitch.GetModes("1"), twitch.Validate());
            Is(store.Tokens.Refresh, "refresh2");
        }

        static async Task DeadLogin()
        {
            await Connect();
            fake.Access = fake.Refresh = "gone";
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(said.Last(), "Login expired. Log in again."); Is(store.Tokens, null); Is(chat.Ready, false);
        }

        static async Task OutageKeepsLogin()
        {
            await Connect();
            fake.Access = "expired elsewhere"; fake.RefreshDown = true;
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(store.Tokens.Refresh, "refresh1");
            fake.RefreshDown = false;
            await chat.Do(ChatAction.ToggleSubOnly, 60);
            Is(fake.Sub, true);
        }

        static async Task NotAMod()
        {
            fake.IsMod = false;
            await Connect();
            Is(chat.Problem, "modbot isn't a mod in this channel."); Is(chat.Ready, false);
        }

        static async Task UnknownChannel()
        {
            await Connect("nobody");
            Is(chat.Problem, "There's no channel called nobody.");
        }

        static async Task Reconnects()
        {
            fake.Down = true;
            await Connect(); Is(chat.Ready, false);
            fake.Down = false;
            await Later(10); Is(chat.Ready, true);
        }

        static async Task HourlyValidate()
        {
            await Connect();
            int before = fake.Validations;
            await Later(3599); Is(fake.Validations, before);
            await Later(1); Is(fake.Validations, before + 1);
        }

        static async Task DeviceLoginWorks()
        {
            store.Tokens = null;
            var twitch = Client();
            var login = await twitch.StartLogin();
            Is(login.UserCode, "ABCDEFGH");
            var waiting = twitch.FinishLogin(login, CancellationToken.None);
            await Task.Delay(1500);
            Is(store.Tokens, null);
            fake.Approved = true;
            await waiting;
            Is(store.Tokens.Access, "access1"); Is(fake.SawSecret, false); Is(fake.AskedScope, Twitch.Scope);
        }

        static async Task BadLink()
        {
            foreach (var link in new[] { "https://twitch.tv.evil.example/x", "http://www.twitch.tv/x", "file:///c:/x.exe", "https://eviltwitch.tv/" })
            {
                fake.LoginUrl = link;
                string error = null;
                try { await Client().StartLogin(); } catch (TwitchError e) { error = e.Message; }
                Is(error, "Twitch sent an unexpected login link.");
            }
        }

        static async Task LogsOut()
        {
            await Connect();
            await chat.LogOut();
            Is(fake.Revoked, "access1"); Is(store.Tokens, null); Is(chat.Describe(), "Not logged in");
        }

        static Task CredentialRoundTrip()
        {
            var real = new CredentialStore("ChatModeHotkeys.Test");
            try
            {
                real.Save(new Tokens { Access = "a", Refresh = "r" });
                Is(real.Load().Access, "a"); Is(real.Load().Refresh, "r");
            }
            finally { real.Clear(); }
            Is(real.Load(), null);
            return Task.FromResult(0);
        }

        static Task SettingsRoundTrip()
        {
            string path = Path.Combine(Path.GetTempPath(), "cmh-" + Guid.NewGuid(), "settings.json");
            try
            {
                var s = Settings.Load(path);
                s.Channel = "streamer"; s.SetHotkey(ChatAction.OpenChat, Keys.F13); s.Save(path);
                s = Settings.Load(path);
                Is(s.Channel, "streamer"); Is(s.Hotkeys()[ChatAction.OpenChat], Keys.F13);
                File.WriteAllText(path, "{oops");
                Is(Settings.Load(path).TimedSeconds, 60);
            }
            finally { Directory.Delete(Path.GetDirectoryName(path), true); }
            return Task.FromResult(0);
        }

        static Task HotkeyRules()
        {
            Is(Hotkeys.Allowed(Keys.A), false); Is(Hotkeys.Allowed(Keys.Shift | Keys.A), false);
            Is(Hotkeys.Allowed(Keys.Control | Keys.ControlKey), false);
            Is(Hotkeys.Allowed(Keys.Control | Keys.A), true); Is(Hotkeys.Allowed(Keys.F13), true);
            Is(Hotkeys.Name(Keys.Control | Keys.Alt | Keys.D1), "Ctrl + Alt + 1");
            return Task.FromResult(0);
        }

        static Task HotkeyPress()
        {
            using (var keys = new Hotkeys())
            {
                ChatAction? got = null;
                keys.Pressed += a => got = a;
                var map = new Dictionary<ChatAction, Keys> { { ChatAction.TimedEmoteOnly, Keys.F24 } };
                Is(keys.Set(map).Count, 0);
                using (var other = new Hotkeys()) Is(other.Set(map).Count, 1);
                keybd_event(0x87, 0, 0, IntPtr.Zero);
                keybd_event(0x87, 0, 2, IntPtr.Zero);
                for (int i = 0; i < 100 && got == null; i++) { Application.DoEvents(); Thread.Sleep(10); }
                Is(got, ChatAction.TimedEmoteOnly);
            }
            return Task.FromResult(0);
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern void keybd_event(byte key, byte scan, int flags, IntPtr extra);

        /// <summary>Draws the windows to PNGs, for the README.</summary>
        static void Screenshots(string folder)
        {
            Directory.CreateDirectory(folder);
            Application.EnableVisualStyles();
            using (fake = new FakeTwitch())
            {
                store = new MemoryStore { Tokens = new Tokens { Access = "access1", Refresh = "refresh1" } };
                clock = new DateTime(2026, 1, 1);
                said = new List<string>();
                Task.Run(async () => { await Connect(); await chat.Do(ChatAction.TimedEmoteOnly, 60); }).Wait();
                var window = new SettingsWindow(new Settings { Channel = "streamer" }, false, true);
                window.Show();
                window.ShowState(chat, true);
                Shoot(window, Path.Combine(folder, "settings.png"));
                var blank = new SettingsWindow(new Settings(), true, false);
                blank.Show();
                var offline = new ChatController(new Twitch("", new MemoryStore()));
                offline.Connect("").Wait();
                blank.ShowState(offline, false);
                blank.ShowCode("ABCDEFGH");
                blank.ShowTakenKeys(new List<ChatAction> { ChatAction.OpenChat });
                Shoot(blank, Path.Combine(folder, "login.png"));
                var badge = new Badge();
                badge.Display(chat.Describe(), Look.For(chat), 1);
                Shoot(badge, Path.Combine(folder, "badge.png"));
            }
        }

        static void Shoot(Form form, string path)
        {
            Application.DoEvents();
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, form.Size));
                bitmap.Save(path);
            }
            form.Dispose();
        }
    }

    class MemoryStore : ITokenStore
    {
        public Tokens Tokens;
        public Tokens Load() { return Tokens; }
        public void Save(Tokens t) { Tokens = t; }
        public void Clear() { Tokens = null; }
    }

    class FakeTwitch : IDisposable
    {
        static int nextPort = 47610;
        readonly HttpListener listener = new HttpListener();
        public readonly string Url;
        public bool Sub, Emote, Down, RefreshDown, Approved, SawSecret, IsMod = true;
        public string Access = "access1", Refresh = "refresh1", Revoked, AskedScope;
        public string LoginUrl = "https://www.twitch.tv/activate?device-code=ABCDEFGH";
        public int DelayMs, Validations;

        public FakeTwitch()
        {
            Url = "http://localhost:" + nextPort++;
            listener.Prefixes.Add(Url + "/");
            listener.Start();
            Task.Run(async () =>
            {
                try { while (true) { var c = await listener.GetContextAsync(); var _ = Task.Run(() => Answer(c)); } }
                catch (Exception) { }
            });
        }

        void Answer(HttpListenerContext c)
        {
            if (DelayMs > 0) Thread.Sleep(DelayMs);
            string body = new StreamReader(c.Request.InputStream).ReadToEnd();
            int status = 200;
            object reply;
            lock (this) reply = Reply(c.Request, body, ref status);
            var bytes = Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(reply));
            c.Response.StatusCode = status;
            c.Response.OutputStream.Write(bytes, 0, bytes.Length);
            c.Response.Close();
        }

        static object Error(ref int status, int code, string message)
        {
            status = code;
            return new { status = code, message = message };
        }

        object Reply(HttpListenerRequest r, string body, ref int status)
        {
            if (Down) return Error(ref status, 503, "down");
            string path = r.Url.AbsolutePath;
            if (r.HttpMethod == "POST")
            {
                var form = System.Web.HttpUtility.ParseQueryString(body);
                if (form["client_secret"] != null) SawSecret = true;
                if (form["client_id"] != "client") return Error(ref status, 400, "invalid client");
                if (path == "/oauth2/device")
                {
                    AskedScope = form["scopes"];
                    return new { device_code = "dev", user_code = "ABCDEFGH", verification_uri = LoginUrl, interval = 1, expires_in = 1800 };
                }
                if (path == "/oauth2/revoke") { Revoked = form["token"]; return new { }; }
                if (form["grant_type"] == "refresh_token")
                {
                    if (RefreshDown) return Error(ref status, 503, "down");
                    if (form["refresh_token"] != Refresh) return Error(ref status, 400, "Invalid refresh token");
                    Access = "access2"; Refresh = "refresh2";
                }
                else if (!Approved) return Error(ref status, 400, "authorization_pending");
                return new { access_token = Access, refresh_token = Refresh, expires_in = 14000, token_type = "bearer" };
            }
            if (r.Headers["Authorization"] != "Bearer " + Access) return Error(ref status, 401, "Invalid OAuth token");
            if (path == "/oauth2/validate") { Validations++; return new { user_id = "2", login = "modbot" }; }
            if (path == "/helix/users")
                return new { data = r.QueryString["login"] == "streamer" ? new object[] { new { id = "1", login = "streamer" } } : new object[0] };
            if (r.HttpMethod == "PATCH")
            {
                if (r.QueryString["moderator_id"] != "2") return Error(ref status, 401, "moderator_id must match the token");
                if (!IsMod) return Error(ref status, 403, "not a moderator");
                var change = new JavaScriptSerializer().Deserialize<Dictionary<string, bool>>(body);
                if (change.ContainsKey("subscriber_mode")) Sub = change["subscriber_mode"];
                if (change.ContainsKey("emote_mode")) Emote = change["emote_mode"];
            }
            return new { data = new[] { new { subscriber_mode = Sub, emote_mode = Emote } } };
        }

        public void Dispose() { listener.Close(); }
    }
}
