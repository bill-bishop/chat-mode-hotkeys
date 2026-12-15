using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace ChatModeHotkeys
{
    public class TwitchError : Exception
    {
        public readonly int Status;
        public TwitchError(int status, string message) : base(message) { Status = status; }
    }

    /// <summary>The saved login no longer works; someone has to log in again.</summary>
    public class LoginExpired : Exception
    {
        public LoginExpired() : base("Login expired. Log in again.") { }
    }

    public class Tokens { public string Access; public string Refresh; }

    public interface ITokenStore
    {
        Tokens Load();
        void Save(Tokens tokens);
        void Clear();
    }

    public class User { public string Id; public string Login; }
    public class Modes { public bool SubOnly; public bool EmoteOnly; }

    public class DeviceLogin
    {
        public string DeviceCode, UserCode, Url;
        public int IntervalSeconds;
        public DateTime ExpiresUtc;
    }

    /// <summary>The only code that talks to the network. It contacts two hosts, both Twitch's.</summary>
    public class Twitch
    {
        public const string IdHost = "https://id.twitch.tv";
        public const string ApiHost = "https://api.twitch.tv";
        public const string Scope = "moderator:manage:chat_settings";

        readonly string clientId, idBase, apiBase;
        readonly ITokenStore store;
        readonly HttpClient http;
        readonly SemaphoreSlim refreshing = new SemaphoreSlim(1, 1);
        Tokens tokens;

        public Twitch(string clientId, ITokenStore store, string idBase = IdHost, string apiBase = ApiHost)
        {
            this.clientId = clientId;
            this.store = store;
            this.idBase = idBase;
            this.apiBase = apiBase;
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            http.Timeout = TimeSpan.FromSeconds(8);
            tokens = store.Load();
        }

        public bool HasLogin { get { return tokens != null; } }

        // ---- Logging in (OAuth device code flow: no password, no client secret) ----

        public async Task<DeviceLogin> StartLogin()
        {
            var r = await PostForm("/oauth2/device", "client_id", clientId, "scopes", Scope);
            string url = (string)r["verification_uri"];
            Uri uri;
            if (!Uri.TryCreate(url, UriKind.Absolute, out uri) || uri.Scheme != "https"
                || !(uri.Host == "twitch.tv" || uri.Host.EndsWith(".twitch.tv")))
                throw new TwitchError(0, "Twitch sent an unexpected login link.");
            return new DeviceLogin
            {
                DeviceCode = (string)r["device_code"],
                UserCode = (string)r["user_code"],
                Url = uri.AbsoluteUri,
                IntervalSeconds = Math.Max(1, Convert.ToInt32(r["interval"])),
                ExpiresUtc = DateTime.UtcNow.AddSeconds(Convert.ToInt32(r["expires_in"]))
            };
        }

        /// <summary>Waits until someone approves the code on twitch.tv.</summary>
        public async Task FinishLogin(DeviceLogin login, CancellationToken cancel)
        {
            int wait = login.IntervalSeconds;
            while (DateTime.UtcNow < login.ExpiresUtc)
            {
                await Task.Delay(TimeSpan.FromSeconds(wait), cancel);
                try
                {
                    var r = await PostForm("/oauth2/token", "client_id", clientId, "scopes", Scope,
                        "device_code", login.DeviceCode,
                        "grant_type", "urn:ietf:params:oauth:grant-type:device_code");
                    cancel.ThrowIfCancellationRequested();
                    Keep(r);
                    return;
                }
                catch (TwitchError e)
                {
                    if (e.Message == "slow_down") wait += 5;
                    else if (e.Message != "authorization_pending" && e.Status != 0 && e.Status < 500) throw;
                }
            }
            throw new TwitchError(0, "The code ran out. Start the login again.");
        }

        public async Task LogOut()
        {
            var old = tokens;
            tokens = null;
            store.Clear();
            if (old != null) await PostForm("/oauth2/revoke", "client_id", clientId, "token", old.Access);
        }

        /// <summary>Whose login this is. Twitch requires this check at start and every hour.</summary>
        public async Task<User> Validate()
        {
            var r = await Authorized(HttpMethod.Get, idBase + "/oauth2/validate", null);
            return new User { Id = (string)r["user_id"], Login = (string)r["login"] };
        }

        // ---- Chat settings ----

        public async Task<User> FindUser(string login)
        {
            var row = FirstRow(await Authorized(HttpMethod.Get,
                apiBase + "/helix/users?login=" + Uri.EscapeDataString(login), null));
            return row == null ? null : new User { Id = (string)row["id"], Login = (string)row["login"] };
        }

        public async Task<Modes> GetModes(string channelId)
        {
            return ToModes(await Authorized(HttpMethod.Get,
                apiBase + "/helix/chat/settings?broadcaster_id=" + Uri.EscapeDataString(channelId), null));
        }

        /// <summary>Changes only the modes given; null leaves that one as it is.</summary>
        public async Task<Modes> SetModes(string channelId, string accountId, bool? subOnly, bool? emoteOnly)
        {
            var body = new Dictionary<string, object>();
            if (subOnly.HasValue) body["subscriber_mode"] = subOnly.Value;
            if (emoteOnly.HasValue) body["emote_mode"] = emoteOnly.Value;
            return ToModes(await Authorized(new HttpMethod("PATCH"),
                apiBase + "/helix/chat/settings?broadcaster_id=" + Uri.EscapeDataString(channelId)
                + "&moderator_id=" + Uri.EscapeDataString(accountId),
                new JavaScriptSerializer().Serialize(body)));
        }

        static Modes ToModes(Dictionary<string, object> r)
        {
            var row = FirstRow(r);
            if (row == null) throw new TwitchError(0, "Twitch sent no chat settings.");
            return new Modes { SubOnly = (bool)row["subscriber_mode"], EmoteOnly = (bool)row["emote_mode"] };
        }

        static Dictionary<string, object> FirstRow(Dictionary<string, object> r)
        {
            var rows = r.ContainsKey("data") ? r["data"] as System.Collections.ArrayList : null;
            return rows == null || rows.Count == 0 ? null : (Dictionary<string, object>)rows[0];
        }

        // ---- HTTP ----

        async Task<Dictionary<string, object>> Authorized(HttpMethod method, string url, string json)
        {
            for (int attempt = 0; ; attempt++)
            {
                var used = tokens;
                if (used == null) throw new LoginExpired();
                var request = new HttpRequestMessage(method, url);
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", used.Access);
                request.Headers.Add("Client-Id", clientId);
                if (json != null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
                try { return await Send(request); }
                catch (TwitchError e)
                {
                    if (e.Status != 401 || attempt > 0) throw;
                }
                await Refresh(used);
            }
        }

        async Task Refresh(Tokens stale)
        {
            await refreshing.WaitAsync();
            try
            {
                if (tokens != stale) return; // another call already refreshed, or the user logged out
                Dictionary<string, object> r;
                try
                {
                    r = await PostForm("/oauth2/token", "client_id", clientId,
                        "grant_type", "refresh_token", "refresh_token", stale.Refresh);
                }
                catch (TwitchError e)
                {
                    if (e.Status != 400 && e.Status != 401) throw; // outage: keep the login
                    if (tokens == stale) { tokens = null; store.Clear(); }
                    throw new LoginExpired();
                }
                // Refresh tokens work once, so the new one is saved before anything uses it.
                if (tokens == stale) Keep(r);
            }
            finally { refreshing.Release(); }
        }

        void Keep(Dictionary<string, object> r)
        {
            tokens = new Tokens { Access = (string)r["access_token"], Refresh = (string)r["refresh_token"] };
            store.Save(tokens);
        }

        Task<Dictionary<string, object>> PostForm(string path, params string[] pairs)
        {
            var form = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < pairs.Length; i += 2)
                form.Add(new KeyValuePair<string, string>(pairs[i], pairs[i + 1]));
            return Send(new HttpRequestMessage(HttpMethod.Post, idBase + path)
            {
                Content = new FormUrlEncodedContent(form)
            });
        }

        async Task<Dictionary<string, object>> Send(HttpRequestMessage request)
        {
            int status;
            string text;
            try
            {
                using (var response = await http.SendAsync(request))
                {
                    status = (int)response.StatusCode;
                    text = await response.Content.ReadAsStringAsync();
                }
            }
            catch (HttpRequestException) { throw new TwitchError(0, "Can't reach Twitch."); }
            catch (TaskCanceledException) { throw new TwitchError(0, "Twitch took too long to answer."); }

            Dictionary<string, object> body = null;
            try { body = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(text); }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            body = body ?? new Dictionary<string, object>();
            if (status >= 200 && status < 300) return body;
            object message;
            body.TryGetValue("message", out message);
            throw new TwitchError(status, string.IsNullOrEmpty(message as string)
                ? "Twitch answered with error " + status + "." : (string)message);
        }
    }
}
