# Chat Mode Hotkeys

Flip your Twitch chat in and out of **sub-only** and **emote-only** with a hotkey, from inside any game.
A small Windows tray app. Free and open source.

![Settings window](docs/settings.png)

| Default key | What it does |
|---|---|
| Ctrl + Alt + F9 | Sub-only on / off |
| Ctrl + Alt + F10 | Emote-only on / off |
| Ctrl + Alt + F11 | Open chat (both off) |
| Ctrl + Alt + F12 | Emote-only for 60 seconds, then off by itself |

Every key and the time can be changed. A small badge (![badge](docs/badge.png)) and a sound tell you what mode chat is
in. If a mod changes the mode, the badge follows within about 5 seconds.

> **Early version.** It's tested against a stand-in for Twitch, not yet on a live channel.

## Set it up

1. Download `ChatModeHotkeys.exe` from [Releases](https://github.com/bill-bishop/chat-mode-hotkeys/releases) and run it
   on the streamer's PC. Windows 10 or 11; there's nothing to install. The exe isn't code-signed, so Windows may warn
   the first time: More info, then Run anyway.
2. If it asks for a Twitch client ID, see [below](#twitch-client-id).
3. Click **Log in with Twitch**. Approve the code on twitch.tv, or click **Copy link for a mod** and let a mod approve
   it from their own PC.
4. Type the channel name, unless the account that logged in is the channel's own.

**Which account should log in?** The safest is a spare account that's a mod in this one channel and nothing else.
The permission covers every channel the account can moderate, so a spare account keeps it to one. To cut the app off,
unmod that account. The streamer's own account or a mod's works too.

## Is it safe?

- **No password, no stream key.** Login happens on twitch.tv.
- **One permission**, `moderator:manage:chat_settings`. It can change chat settings. It can't read chat, post, ban
  anyone or touch the stream.
- **The login is kept in Windows Credential Manager**, encrypted for your Windows user. As with any app, malware running
  as you could still read it.
- **It only contacts `id.twitch.tv` and `api.twitch.tv`.** There's no server of ours, no analytics and no auto-update.
- **It isn't a keylogger.** It asks Windows for your four hotkeys and never sees other keys.
- **The login window is hidden from OBS**, so viewers can't grab the code (Windows 10 version 2004 or later).
- **No third-party code.** All of it is in [`src`](src), and it builds with the compiler that ships with Windows.

To cut it off at any time, click **Log out**, or remove the app at
[twitch.tv/settings/connections](https://www.twitch.tv/settings/connections) from the account that logged in.

Releases are built by GitHub from this repo. To check that yours was:

    gh attestation verify ChatModeHotkeys.exe --repo bill-bishop/chat-mode-hotkeys

## Good to know

- Games in exclusive fullscreen cover the badge. The sound still plays; borderless windowed shows both.
- If the app isn't used for 30 days, Twitch ends the login and you log in again.
- Keep the app running while timed emote-only counts down. Exiting from the tray menu turns emote-only off first; a crash
  or shutdown leaves it on.
- Stream Deck works too: have a button send one of the hotkeys. F13 to F24 are good choices, since no keyboard has them.

## Twitch client ID

Twitch wants every app registered. Until a release has an ID built in, make your own. It takes a couple of minutes:

1. Go to [dev.twitch.tv/console/apps](https://dev.twitch.tv/console/apps) and click **Register Your Application**.
   Twitch requires two-factor login on the account.
2. Pick any name, set the OAuth Redirect URL to `http://localhost` (it's never used), and choose a category.
3. Set Client Type to **Public**. This matters: a public app has no secret to leak.
4. Copy the **Client ID** into the app. It's not a secret.

To build an ID in, put it in [`src/ClientId.cs`](src/ClientId.cs).

## Build it

On any Windows 10 or 11 PC, with nothing installed:

    powershell -ExecutionPolicy Bypass -File build.ps1 -Test

This makes `dist\ChatModeHotkeys.exe` and runs the tests.

MIT license. Not affiliated with or endorsed by Twitch.
