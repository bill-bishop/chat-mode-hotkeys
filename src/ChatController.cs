using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace ChatModeHotkeys
{
    public enum ChatAction { ToggleSubOnly, ToggleEmoteOnly, OpenChat, TimedEmoteOnly }
    public enum Tone { On, Off, Error }

    /// <summary>
    /// What each hotkey does, and what the chat's mode is right now. Runs on one thread (the UI's);
    /// Tick is called about once a second.
    /// </summary>
    public class ChatController
    {
        const int PollSeconds = 5, RetrySeconds = 10, TimerRetrySeconds = 5;

        readonly Twitch twitch;
        readonly Func<DateTime> now;
        readonly HashSet<ChatAction> running = new HashSet<ChatAction>();
        readonly System.Threading.SemaphoreSlim writing = new System.Threading.SemaphoreSlim(1, 1);
        string channelName = "";
        int version;            // goes up on every write, so a slower read can't undo it on screen
        bool ticking, retry;
        DateTime nextPoll, nextValidate, nextRetry;
        DateTime? timerEnds;

        public User Account { get; private set; }
        public User Channel { get; private set; }
        public Modes Current { get; private set; }
        public string Problem { get; private set; }
        public bool Ready { get { return Current != null; } }
        public int TimerSecondsLeft
        {
            get { return timerEnds.HasValue ? Math.Max(0, (int)Math.Ceiling((timerEnds.Value - now()).TotalSeconds)) : 0; }
        }
        public bool TimerRunning { get { return timerEnds.HasValue; } }

        public event Action Changed = delegate { };
        public event Action<string, Tone> Announced = delegate { };

        public ChatController(Twitch twitch, Func<DateTime> now = null)
        {
            this.twitch = twitch;
            this.now = now ?? (() => DateTime.UtcNow);
        }

        /// <summary>Checks the login, finds the channel, and proves this account can change its chat.</summary>
        public async Task Connect(string channel)
        {
            channelName = (channel ?? "").Trim().TrimStart('@').ToLowerInvariant();
            int started = ++version;
            retry = false;
            timerEnds = null;
            Current = null;
            Channel = null;
            Account = null;
            Problem = "Connecting...";
            Changed();
            if (!twitch.HasLogin) { Problem = "Not logged in"; Changed(); return; }
            try
            {
                var account = await twitch.Validate();
                if (started != version) return;
                Account = account;
                var found = channelName == "" || channelName == account.Login
                    ? account : await twitch.FindUser(channelName);
                if (started != version) return;
                if (found == null) throw new TwitchError(404, "There's no channel called " + channelName + ".");
                var modes = await twitch.GetModes(found.Id);
                if (started != version) return;
                // Writing the value it already has changes nothing, but fails if this account isn't a mod.
                modes = await twitch.SetModes(found.Id, account.Id, null, modes.EmoteOnly);
                if (started != version) return;
                Channel = found;
                Current = modes;
                Problem = null;
                nextPoll = now().AddSeconds(PollSeconds);
                nextValidate = now().AddHours(1);
            }
            catch (Exception e)
            {
                if (started != version) return;
                Fail(e);
                retry = IsOutage(e);
                nextRetry = now().AddSeconds(RetrySeconds);
            }
            Changed();
        }

        public async Task LogOut()
        {
            version++;
            retry = false;
            timerEnds = null;
            Account = Channel = null;
            Current = null;
            Problem = "Not logged in";
            Changed();
            try { await twitch.LogOut(); }
            catch (TwitchError)
            {
                Problem = "Logged out here. Also remove the app at twitch.tv/settings/connections.";
                Changed();
            }
        }

        public async Task Do(ChatAction action, int timedSeconds)
        {
            if (!Ready) { Announced(Problem ?? "Not connected", Tone.Error); return; }
            if (!running.Add(action)) return; // mashing a key counts once
            try
            {
                await writing.WaitAsync();
                try
                {
                    if (!Ready) return;
                    bool sub = Current.SubOnly, emote = Current.EmoteOnly;
                    switch (action)
                    {
                        case ChatAction.ToggleSubOnly:
                            await Write(!sub, null);
                            break;
                        case ChatAction.ToggleEmoteOnly:
                            await Write(null, !emote);
                            timerEnds = null;
                            break;
                        case ChatAction.OpenChat:
                            await Write(false, false);
                            timerEnds = null;
                            break;
                        case ChatAction.TimedEmoteOnly:
                            if (emote && !TimerRunning)
                            {
                                Announced("Emote-only is already on", Tone.Error);
                                return;
                            }
                            if (!emote) await Write(null, true);
                            timerEnds = now().AddSeconds(timedSeconds); // pressing again restarts it
                            break;
                    }
                    Changed();
                    Announced(Describe(), Current.SubOnly || Current.EmoteOnly ? Tone.On : Tone.Off);
                }
                finally { writing.Release(); }
            }
            catch (Exception e) { Failed(e); }
            finally { running.Remove(action); }
        }

        public async Task Tick()
        {
            if (ticking) return;
            ticking = true;
            try
            {
                if (retry && now() >= nextRetry) { await Connect(channelName); return; }
                if (!Ready) return;
                if (timerEnds.HasValue && now() >= timerEnds.Value) await EndTimer();
                if (Ready && now() >= nextValidate)
                {
                    await twitch.Validate();
                    nextValidate = now().AddHours(1);
                }
                if (Ready && now() >= nextPoll)
                {
                    nextPoll = now().AddSeconds(PollSeconds);
                    await Poll();
                }
                if (TimerRunning) Changed();
            }
            catch (Exception e)
            {
                if (!Ready) return;
                if (IsOutage(e))
                {
                    if (Problem != e.Message) { Problem = e.Message; Changed(); }
                }
                else { timerEnds = null; Failed(e); }
            }
            finally { ticking = false; }
        }

        /// <summary>Turns timed emote-only off now. Used when the time is up and when the app closes.</summary>
        public async Task EndTimer()
        {
            await writing.WaitAsync();
            try
            {
                if (!Ready || !TimerRunning) return;
                timerEnds = now().AddSeconds(TimerRetrySeconds); // stays set until Twitch accepts it
                await Write(null, false);
                timerEnds = null;
                Changed();
                Announced(Describe(), Current.SubOnly ? Tone.On : Tone.Off);
            }
            finally { writing.Release(); }
        }

        async Task Poll()
        {
            int before = version;
            var seen = await twitch.GetModes(Channel.Id);
            if (before != version || !Ready) return;
            bool changed = seen.SubOnly != Current.SubOnly || seen.EmoteOnly != Current.EmoteOnly;
            bool recovered = Problem != null;
            Current = seen;
            Problem = null;
            if (!seen.EmoteOnly) timerEnds = null; // a mod already turned it off
            if (changed || recovered) Changed();
        }

        async Task Write(bool? sub, bool? emote)
        {
            int mine = ++version;
            var result = await twitch.SetModes(Channel.Id, Account.Id, sub, emote);
            if (mine != version) throw new OperationCanceledException(); // logged out or switched channel
            version++;
            Current = result;
            Problem = null;
            if ((sub.HasValue && result.SubOnly != sub) || (emote.HasValue && result.EmoteOnly != emote))
                throw new TwitchError(200, "Twitch didn't apply the change.");
        }

        void Failed(Exception e)
        {
            if (e is OperationCanceledException) return;
            Fail(e);
            Changed();
            Announced(Problem, Tone.Error);
        }

        void Fail(Exception e)
        {
            var error = e as TwitchError;
            if (error != null && error.Status == 403)
                Problem = (Account == null ? "This account" : Account.Login) + " isn't a mod in this channel.";
            else if (error != null || e is LoginExpired) Problem = e.Message;
            else Problem = "Something went wrong: " + e.Message;
            if (e is LoginExpired) { Current = null; timerEnds = null; }
        }

        static bool IsOutage(Exception e)
        {
            var error = e as TwitchError;
            return error != null && (error.Status == 0 || error.Status == 429 || error.Status >= 500);
        }

        public string Describe()
        {
            if (!Ready) return Problem ?? "Not connected";
            string emote = TimerRunning ? "Emote-only " + TimerSecondsLeft + "s" : "Emote-only";
            if (Current.SubOnly && Current.EmoteOnly) return "Sub-only + " + emote;
            return Current.SubOnly ? "Sub-only" : Current.EmoteOnly ? emote : "Chat open";
        }
    }
}
