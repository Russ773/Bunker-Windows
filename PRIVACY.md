# Privacy policy

Bunker runs on your own PC (Windows) or your own phone (Android). It doesn't collect, store on any server, or share personal information, and it has no analytics, advertising or tracking. There are no accounts.

**What stays on your device**
- Your settings, saved server details and the player database (with your notes) that Bunker builds from your own server. On Windows they are kept in your Windows user profile. On Android they are kept in the app's private storage and are left out of Android backups and device transfers.
- RCON passwords, and a Steam Web API key if you choose to add one, are encrypted. On Windows that uses Windows DPAPI, so only your Windows account can read them. On Android the key is held in the Android Keystore and never leaves the phone.
- Exports (the console log, the player list as a CSV file, the chat plugin) are only made when you choose Save or Share, and go where you send them.
- A backup (Windows: Settings → Alerts; Android: Settings, Back up to a file) holds your servers, shortcuts, schedules, kits, watch list, alert settings and player notes. It is saved only where you choose. It never contains RCON passwords, the Steam key or a Discord webhook address.
- Removing the app removes its data. The Windows uninstaller asks first; on Android, uninstalling deletes everything.

**Where Bunker connects**
- **Your own Rust server**, at the address and port you enter, over WebRCON.
- **GitHub** (github.com and raw.githubusercontent.com). The Windows app uses it to check for updates in the downloadable version and to browse the community widget library when you open it. Both apps use it to fetch the Rust item list and item pictures (from the open bobosneefdev/rust-items-json project) so item search stays current. The item list is checked at most once a day, pictures are fetched as you search, and this can be switched off in the settings. GitHub's privacy policy applies to those requests.
- **Steam** (steamcommunity.com, and api.steampowered.com if you give Bunker a Steam Web API key). When you open a player's card (double-click on Windows, tap a player on Android), Bunker asks Steam for that player's public profile and picture, sending only their Steam ID (and your key, to Steam, if you set one). Nothing is kept except in memory for a few minutes, and it can be switched off in the settings. Steam's privacy policy applies to those requests.
- **Microsoft Store** (Windows app installed from the Store only). Bunker asks the Store, through Windows, whether an update for Bunker is waiting: at most once a day when it starts, and when you press Check for updates in Settings → Updates. This can be switched off there. Nothing about your servers or players is sent. Microsoft's privacy statement applies.
- **Discord** (discord.com), only if you paste a webhook address in the settings and switch Discord alerts on. Then the alerts you have switched on (for example a restart, low FPS or a player report, with player names and what the alert says) are posted to the Discord channel you chose. The address is encrypted on your device like your passwords. Nothing is sent to Discord otherwise.

**Android permissions**
- **Internet**, to reach your server, GitHub and Steam as described above.
- **Notifications**, to tell you when the connection drops, a chat message contains one of your watch-words, the server restarts, its FPS stays low or many players leave at once, or someone on your watch list joins. Each kind can be switched off. The watch list is a list of Steam IDs you choose, and it stays on your phone.
- **Staying connected in the background** shows a quiet notification while you are on a server, so Android keeps the connection open with the screen off. It stops when you leave the server or switch it off in Settings.
- **Lock Bunker** (optional) uses Android's own fingerprint, face or screen lock prompt. Bunker never receives your fingerprint or face data.

Bunker sends nothing else to anyone. Source code: https://github.com/Russ773/Bunker-Windows

Questions: open an issue at https://github.com/Russ773/Bunker-Windows/issues
