# Changelog

All notable changes to A Beautiful Potato Launcher.

**Every change goes in here.** Add an entry under the top (current version)
section as part of the work, not afterwards — an undocumented change is the one nobody can explain in
six months.

Format: newest first. Each entry says what changed and, where it matters, *why*
— particularly for the screening rules, which are full of thresholds that look
arbitrary until you know what they were measured against.

> Commits before 2026-09-20 have messages like `20260919` and `Cleanup`, so the
> history below starts where the work became traceable. Earlier entries are
> reconstructed from the code and are necessarily thin.

---

## [Unreleased]

### Added

- **Arrange your favorites.** On the FAVORITES tab, drag a server up or down to
  put it where you want it. The order is saved and comes back the next time.
  Until you drag one, the busiest servers are still first. A column heading
  still sorts the tab: a third click on it goes back to your own order, and
  dragging is off while a column is sorting, so it can't undo that order.

### Changed

- **Offline favorites are always at the bottom.** Only the servers that are up
  are sorted; the offline ones sit under them. One that comes back returns to
  its own place by itself - before, the tab only re-sorted when a server went
  down. A favorite with a stock name ("DayZ Server") is no longer put under
  the "not configured yet" heading on this tab.

## [0.99] - 2026-12-30

### Added

- **Close a stuck game from the launcher.** When DayZ (or Project Zomboid)
  is already running - often a copy stuck in the background after a crash,
  with no window to close - the warning now offers to close it and carry on
  joining, instead of sending you to Task Manager.
- **A Website button.** It sits next to Feedback at the bottom of the window
  and opens the launcher's page on BeautifulPotato.com. The build time moved
  into the version's tooltip.

- **The log names the mods it loads.** Before each launch it lists every mod
  in load order by its "@Name" folder, next to the short numbered path in the
  command line. The command line keeps the short paths, so long mod lists still
  fit.

- **Subscribe from a mod's info.** For a mod that isn't installed, the grayed
  out Explorer button is now Subscribe. It shows the download's progress and
  turns into Explorer once the mod is installed.

### Fixed

- **Explorer no longer tries to open a removed mod.** DayZ's "@Name" junction
  stays behind when Steam deletes the mod, and it counted as a folder, so
  Windows complained. In Mod info the button now goes back to Subscribe, also
  when the mod is removed while the window is open.

- **Mod info no longer calls a missing mod "up to date".** It says "(not
  installed)", and no longer shows an install folder that doesn't exist.

- **Clicking a mod's name no longer freezes the launcher.** Its list of copies
  was worked out on the window's own thread by opening every PBO of every
  local mod - over a minute with about 1,100 local mod folders. The menu (and
  Edit in the mod's info) now opens at once and fills in when the search is
  done, and what was learned is saved, so later starts only re-read folders
  that changed.

- **Explorer in a mod's info opens the "@Name" folder.** It opened the
  Workshop folder named by number instead of DayZ's own junction to it. A mod
  with no junction still opens the numbered folder.

- **Closing the install box stops the launcher.** Clicking X (or Esc) on the
  "Install" / "Update the installed launcher" box used to start the launcher
  anyway, after a pause. Now only "Run this copy" opens it.

- **The logo opens the launcher's page again.** It led to a "page not found"
  after the page moved on the website. The logo and the Website button now go
  through launcher.beautifulpotato.com, so a future move can't break them.

### Beta only

- **Test and film clients are left running.** A beta build does not count a
  DayZ copy started straight from a script (PowerShell, cmd, bash, Python,
  Node) or running an offline -mission= as in the way, so joining works while
  cinematics and tests run hidden in the background. A release still offers
  to close every copy.
- **No install offer.** A beta runs from wherever it was built or saved and
  never offers to install itself over the release.

## [0.98] - 2026-12-24

### Added

- **Build column.** The server list shows the DayZ build each server runs,
  next to Game. It comes with the server list, so it is there without
  checking every server (servers on the LAN, Recent and Favorites tabs fill
  it in once checked). When a server is not on the build you have
  installed, its Game and Build cells turn yellow - so you can see before
  joining that DayZ would turn you away.
- **One launcher at a time.** Starting the launcher while it is already
  open - say, forgotten and minimized - brings the open one to the front
  instead of opening a second window.
- **DayZ's crash reporter is cleared away.** After a crash, DayZ leaves
  CrashReporter.exe open, often hidden behind other windows. Joining a
  server now closes it for you, and closing the launcher brings it to the
  front and asks whether to close it.
- **Hover to refresh.** Rest the pointer on a server for 2 seconds and its
  ping and players are checked again, then every 4 seconds while you stay
  on it.
- **Your DayZ build in the title.** The window title shows the installed
  DayZ build (and Experimental's, when it differs). It updates when you come
  back to the launcher after Steam updates the game.

### Changed

- **Mod sizes match Steam.** Sizes now count a megabyte the way Steam does,
  so a mod shows the same size as on its Workshop page (CF: 82.0 MB, where
  the launcher said 78.2 MB). The mod details show both: **Steam size** and
  **Actual size**, the size Windows shows.
- **Servers are checked when you stop scrolling.** The servers on screen
  are checked once the list stands still, not while it moves. Nothing
  already asked is lost: scroll back and its answer is there.
- **Nothing is sent while you're away.** The launcher stops checking
  servers as soon as it is not the window in front - when the game starts,
  or you switch to something else - and picks up again when you come back.
  It used to keep checking every 30 seconds in the background.
- **The "not configured yet" heading is readable.** It runs across the
  whole row instead of being cut off at the end of the Name column.

## [0.97] - 2026-12-13

### Added

- **Filters are remembered.** The launcher reopens with the filters you last
  used - map, region, country, mods, game modes, ping, players, game time and
  the check boxes - as it already does with your tab and search.
- **Search with "quotes" for whole words.** A name in quotes only matches as
  a word of its own: "dayone" finds DayOne servers but not DayOneZ, and
  "#1" finds #1 but not #12. Words without quotes still match anywhere in a
  name. Hover the search box for a reminder.
- **Filters in the search box.** Type filters straight into the search box
  without opening the filters panel: map:krasna, country:US (country:-RU
  hides one), region:EU, mod:CF, mode:PVE, ping:100, players:20-60 and
  ip:1.2.3.4. Values with spaces go in quotes - mod:"Community Online
  Tools" - and a map in quotes must match its whole name. Filters set in
  the panel show up in the box too, and are the same on every tab; the
  box's X clears them along with the search.
- **Search words that are also maps.** Searching for a word that is also a
  map's name - "krasna" - offers map:krasna at the end of the search box;
  click it to show only the servers on that map. A plain word still only
  searches server names, so servers named after a map on other maps aren't
  lost.

### Changed

- **APPLY NOW closes the filters.** It applies the filters and hides the
  filters panel, so the filtered list has the room.

### Fixed

- **Servers missing on big hosts.** Hundreds of servers at large hosting
  companies were left out of the list and could not be found with SEARCH,
  even by their exact address - KarmaKrew's Krasna servers among them.
- **Servers with 200 slots.** Real servers running more than 179 slots, up
  to 254, now show in the list - ReArmed's 200-slot servers among them.

## [0.96] - 2026-12-09

### Added

- **Players in queue.** The bottom bar now also counts the players waiting
  to get into full servers - on OFFICIAL only Official servers' queues, on
  COMMUNITY only Community servers'.
- **STATS.** A new button opens everything the launcher knows about the
  game's servers: players with the game open, on a server and in a queue,
  servers by kind, and the busiest maps. Click the server with the longest
  queue to find it in the server list. DIRECT CONNECT moved down, just
  above CONNECT.
- **CREATE PRESET in the Mod Manager.** Paste a list of workshop IDs (CFTools
  can list a server's), workshop links or mod names, then tick the mods to
  keep, name the preset and Accept. Each mod shows whether it's on this PC,
  its size, its Workshop tags and how many 3D models it carries; "Only mods
  with 3D models" keeps the ones whose objects a server can place - what
  DayZ Editor needs. Mods not on this PC can be downloaded right after.
- **Spots the same add-on loaded twice.** When two of a server's mods carry
  a copy of the same PBO, the mod panel marks them "double add-on - also in
  ..." (hover for which file), and joining says so in the log. When the two
  copies differ, DayZ refuses the join with "the server has a more recent
  version", though every mod is up to date - this names the cause.

### Changed

- **A server on a different game build is hard to miss.** Joining one now
  shows a large red "SERVER CLIENT BUILD MISMATCH" warning with both builds
  side by side and the older one marked. "Don't join" is the default; joining
  anyway takes a click on its own button.
- **The server list keeps working when the list service is briefly down.**
  The launcher shows the list it saved last time (if it's under 2 hours
  old) instead of rebuilding one from Steam, and tries the service again
  on the next refresh.
- **Passwords are hidden in the log.** The join line shows ***** instead of
  the server password; tick "Show secrets" under the log to see it. The log
  file never keeps it.
- **Mods with an update show a bold Repair**, in the mod panel and the Mod
  Manager, so the button to click stands out.
- **Banded rows everywhere, easier to tell apart.** The mod panel and the Mod
  Manager now alternate row colors like the server list, and the two shades
  are further apart - a difference in brightness, which every kind of color
  blindness still sees.
- **The Mod info picture grows with the window.** It takes about a third of
  the window's width (up to 640 pixels), keeps the picture's shape, and the
  details beside it and the description below make room for it.

### Fixed

- **"The server has a more recent version of the mod" when it didn't.** DayZ
  compares the version date in each mod's meta.cpp, and some mods ship with
  a stale one - Community Online Tools' said July for content from late
  November - so a fully updated mod was turned away. Joining now sets that
  date to the copy Steam actually installed, as DayZ's own launcher does.
- **Repair no longer says a mod finished downloading while Steam is still
  fetching it.**

## [0.95] - 2026-11-28

### Added

- **Mod info shows who made the mod, and its picture.** The creator's Steam
  name (click it for their profile) and the mod's Workshop image.

### Changed

- **The players count shows Steam's figure too, updated every 5 minutes.**
  The bottom bar now reads "playing DayZ" for everyone with the game open
  as Steam counts it (the figure SteamDB charts, menus and queues
  included), beside "on servers": the players on listed servers, as before.
  Hover it for the details.

### Fixed

- **Server info could stop appearing for a whole session.** When the
  launcher opened, a server could answer before the window was ready to
  show it, and from then on no answer was ever shown - most visibly on
  FAVORITES, which stayed on "Querying saved servers..." with no ping,
  players or time. Answers that arrive early now wait for the window.
- **Mods updated by Steam no longer show as months out of date.** Steam
  doesn't always rewrite a mod's meta.cpp when it updates the mod, and the
  launcher took that file's date as the day the copy arrived - so a mod
  updated that morning could read "out of date by 135 days" and be
  downloaded again for nothing. The launcher now goes by the newest of the
  mod's files. Updating such a mod also no longer waits for that date to
  change before it counts as done.
- **Remove now removes, with the launcher open.** Steam only deletes an
  unsubscribed mod once DayZ has quit, and while the launcher is open Steam
  counts DayZ as running - so after Remove the mod stayed, still marked
  "installed". The launcher's link to Steam now runs in a small background
  helper: after unsubscribing, the launcher unlinks for a moment, Steam sees
  DayZ close and deletes the mod itself, and the launcher links again. The
  deleting is Steam's, not the launcher's. If Steam hasn't deleted it within
  45 seconds - or DayZ itself is running - the mod shows "removed - Steam
  deletes it when the launcher closes".

## [0.94] - 2026-11-27

### Added

- **Auto reJoin.** When a server doesn't answer, the new "Failed to
  connect" window can keep asking it every 2 seconds and joins as soon as
  it's back - handy while a server restarts.
- **Report Server Showing offline while Online**, in the same window. One
  click sends the server's details to us to check; nothing to fill in.
- **Streamer mode hides more of what points to a server.** In the server
  list, Players and Ping read "Show" until you click the cell (click again
  to hide), and Time, Mods, View and Password are masked. The mod list stays
  covered until you click Show on its header; Hide covers it again. All of
  it hides again whenever streamer mode is switched on.
- **Auto join with a remembered password.** When the password window opens
  with your last password filled in, it joins by itself after 5 seconds,
  counting down on Connect. Untick "Auto join" (or click into the box to
  type a new password) to stay on the window.
- **Installed mods get their !Workshop link.** A mod installed through the
  launcher now also appears in DayZ's `!Workshop` folder as `@ModName`, the
  way DayZ's own launcher does it. Mods installed earlier without one get it
  the next time you join a server that uses them.
- **The search box remembers what was in it.** The launcher opens with the
  search each tab was left with.

### Changed

- **"Failed to connect" window in the launcher's own style**, replacing
  the Windows message box that listed query ports. It now just says the
  join failed and to check the server is online; the details still go
  in the log.
- **The password box no longer shows how long the password is.** It
  always shows the same twelve asterisks once anything is in it, whether
  the password is remembered or typed, and whatever its length. Typing,
  Backspace, Ctrl+V and Ctrl+A work as before. Holding SHOW still
  reveals a password you typed (never a remembered one).
- **Clicking the password box starts a new password.** The asterisks
  clear and whatever you type replaces the old password. Click away
  without typing and the last password is kept - CONNECT sends it.

## [0.93] - 2026-11-25

### Optimization

- **The launcher opens about twice as fast.** Measured on a list of 22,000
  servers, the window now appears in under 2 seconds, down from about 3.5.
  - Sorting the server list is over ten times faster. Each comparison
    re-checked whether the server still had a host's default name; that
    is now worked out once per server.
  - Each server's answer (ping, players, name) is taken in about 0.1 ms,
    down from about 6 ms, which also makes every refresh smoother. Each
    one used to search the whole saved list for the server it belonged
    to, and redo the status line.
  - Connecting to Steam happens just after the window opens instead of
    holding it back for a second.

### Fixed

- **White panels when the launcher opens.** Buttons, boxes and the bottom
  bar showed as plain white for a few seconds after start. Server answers
  were handed to the window one at a time, so many at once that Windows
  had no chance to draw anything else. They are now handed over in
  batches, and the window stays hidden until everything in it has been
  drawn once.

## [0.92] - 2026-11-25

### Fixed

- **SEARCH didn't find a server that had just come back online.** When the
  downloaded server list didn't have it yet, SEARCH only asked Steam if
  nothing at all matched, and a lookalike counted as a match ("Namalsk
  Nightmare" was taken as found because "The Nightmares DayZ [NAMALSK]"
  holds both words). Now Steam is always asked directly unless a server
  has every word you typed as a whole word, in any order. What the list
  found stays on screen while Steam answers.
- **REFRESH with a name in the search box searches for it too**, and asks
  Steam the same way when the list doesn't have that server.
- **Updating could fail with "The downloaded file is not the launcher".**
  Antivirus programs scan a new download straight away and keep it open
  while they do; the updater checked the file during that scan and gave
  up. It now waits for the scan to finish (up to 20 seconds). If the
  antivirus removes or keeps blocking the file, it says so and offers the
  download page. The full error is also written to the log, and a long
  error message can be read by hovering over it.

## [0.91] - 2026-11-24

### Added

- **Copy Mod Info** when you right-click a mod in the mods panel: the mod's
  name, Workshop ID and Workshop link (or that it's a local mod), and the
  status shown, ready to paste. Select several mods to copy them all at
  once. A right-click no longer counts as a click on Repair, Remove or the
  mod's name.
- **The query port is shown** above the mods panel, after "checked …": the
  port the server's mod list was just read from. Hidden in streamer mode.

### Fixed

- **Favorites on a non-standard query port showed as offline.** The
  Favorites tab only knew each server's game address, so it guessed the
  query port as game port + 1. It now uses the query port the server list
  reports, the same as the Community tab. A server whose remembered query
  port stops answering is also asked on the one the list reports.

### Changed

- **Search / validate query port starts from the port the server is
  expected on:** one that answered before, else the one the server list
  reports, else game port + 1. Before, a server with no reported port
  always started at 27015.
- **Home-network servers show on the LAN tab only.** Servers at an address
  that can't be reached over the internet no longer appear under Community,
  Official, Recent, Friends or Favorites, where they were unreachable entries
  advertised by other people's servers or duplicates of your LAN rows. That
  covers private networks (10.0.0.0/8, 172.16.0.0/12, 192.168.0.0/16), this
  PC (all of 127.0.0.0/8, ::1 and localhost), link-local (169.254.0.0/16,
  fe80::/10), carrier-grade NAT and Tailscale (100.64.0.0/10), 0.0.0.0/8,
  IPv6 unique local (fc00::/7), and IPv4 addresses written in IPv6 form
  (::ffff:192.168.1.5). A favorite at such an address keeps
  its star and shows on the LAN tab while it's running.

## [0.9.9] - 2026-11-24

### Changed

- **The search box looks for each word on its own,** in any order: "Nightmare
  Namalsk" finds "Namalsk Nightmare", and a search with the words mixed up
  still finds the server as long as each word is in its name. A server whose
  name holds the search exactly as typed sorts to the top of the list with a
  gold-tinted row and its name in bold. Asking Steam by name (the slow
  search) uses the longest word and checks the rest in the launcher, since
  Steam keeps words in order.

## [0.9.8] - 2026-11-22

### Added

- **Streamer mode** (Settings, Streamer mode), so viewers can't follow you
  onto your server. Server addresses and ports are hidden, and the search box
  and the log show ***** instead of their text. A server's name is replaced
  by its playstyle and a tag that stays the same for that server ("PvE ·
  x3 Loot · Traders  #WG3"), never the words that identify it, in the list,
  the mods panel, its description and the report window. Right-click a
  server and pick Nickname this server to give it a name only you will
  recognize. The bottom bar masks addresses and searched-for names too.
  Switching it off brings everything back, the log included. Ctrl+Shift+S
  switches it on or off anywhere in the launcher. Switching it off, by
  shortcut or in Settings, asks first (No is the default), so a stray key or
  click can't put everything on stream.
- **Hide the launcher from screen capture** (Settings, Streamer mode). OBS,
  Discord screen share, screenshots and recordings leave the launcher's
  windows out, while you still see them on your screen. Sunglasses in the
  bottom bar show while it's on. Capture cards record the screen itself, so
  they aren't affected; use nicknames for those.

### Changed

- **Clicking a server asks it for its mods every time.** The mod list from
  the first click used to be shown again on later clicks, so a server
  (often a LAN test server) that had restarted with other mods showed its
  old list, and the installed / missing marks were from the last time your
  mod folders were read. Now each click asks the server and re-reads your
  mod folders before the list is drawn. If the server doesn't answer, the
  list from before stays up.
- **SEARCH always searches.** Pressing it again for the same name used to
  only say "Already searched", but people press it because the server they
  want isn't showing, or shows as offline. Now it refreshes the server list
  every time and re-checks the servers it finds. When the server list
  doesn't have that name at all, Steam is asked for it by name. That can
  take a minute, so while it runs, dots after SEARCH come and go
  ("SEARCH.", "SEARCH..", "SEARCH...") and the bottom bar says what it's doing.

## [0.9.7] - 2026-11-20

### Added

- **LAN discovery checks custom Steam query ports.** REFRESH NETWORK now probes
  27015-27030 as query ports (including manually assigned 27018), then uses
  each A2S reply's game port and server name to identify the server. It does not
  scan game ports first or infer query ports from them.
- **Search and verify a server's query port.** Use a server row's context menu
  to check a bounded port range on that server's IP. A reply is accepted only
  when A2S reports the selected server's game port, so servers sharing an IP
  are not confused. The verified port and live server name are saved for the
  next refresh or connection.

## [0.9.6] - 2026-11-01

### Added

- **Players online in the bottom bar** ("… playing DayZ"), at the far left
  before the status, in light grey bold: the players every listed server reports, both builds and every
  tab, added up from the server list already downloaded on each refresh -
  nothing more is downloaded for it. Servers the server list service caught
  claiming players who are not there are not in that list, so they are not
  counted. Hover it for the number of servers and the time. At start-up, on
  any tab, it shows the copy of the list kept last time if that is under 2
  hours old - the list is only downloaded on COMMUNITY and OFFICIAL, so on
  LAN or FAVOURITES it would otherwise never appear. When the list
  comes from Steam instead (the service unreachable), the last figure stays,
  because Steam's list still holds those fakes.
- **"Mod is locked"** when Steam can't change a mod because a program on
  this PC has its files open - DayZ itself, or a DayZ server here that loads
  the mod (directly or through a junction). Steam can't replace or delete an
  open PBO and gives up without saying why, which used to show as "Steam
  stopped without installing it". The download window now names who holds
  it ("in use by a DayZ server (PID 5678)") and carries on by itself once
  that program closes. Repair and Remove, in the mods panel and the Mod
  Manager, say so instead of asking Steam for something it can't do, and
  Repair corrupted, Validate all and Unsubscribe from everything ask first
  when some of the mods are in use.

### Changed

- **More than one additional mods folder** (Settings, Mods). The box is now
  where a folder is typed or browsed to before ADD puts it in a list below;
  each listed folder has EDIT (back into the box, ADD reading SAVE) and
  REMOVE. Five show at once, with a scroll bar past that. A folder that has
  gone missing is shown in red, a long path is shortened in the middle so its
  last folder stays readable, and double-clicking one opens it in Explorer. A
  listed folder can also be a single mod (@SomeMod) rather than a folder of
  them, and each has a tick box: untick a folder to leave it out of the mod
  search without losing it from the list. The rows sit under Enable / Path
  headings, in alternating shades like the server list. The folder set before this version
  carries over as the first entry.
- **Settings' Close button** is a normal-sized button at the bottom right
  instead of a bar across the whole window.
- **Local mods are found as soon as they appear.** The mod library used to
  be read once per run, so a mod folder made while the launcher was open -
  a new test build - stayed invisible, and a server's mod could be matched
  to an older copy and joined with it. Every mods folder is now watched: a
  mod folder appearing, going or being renamed, or its mod.cpp / meta.cpp
  changing, redraws the mod panel a second later. The library is also read
  again just before every join.
- **Refresh re-checks the selected server at once.** REFRESH (and F5,
  REFRESH NETWORK and a row's refresh icon) now asks the selected server
  again straight away, trying its other query ports when the known one is
  silent, and re-reads its mod list along with your local mods. Before, the
  list was re-downloaded but the server's mods stayed as first read until a
  background check happened to reach it.
- **Updates are checked for every 30 minutes** while the launcher is open,
  not every 6 hours, so a launcher left open shows UPDATE soon after a
  release. It still checks once when it starts.

## [0.9.5] - 2026-10-25

### Changed

- **Mod and game mode filters are answered by the server list service.**
  Picking a mod, or a game mode button, asks the service which servers match
  - it has read every server's mods and description - and only the matching
  addresses come back. Before, every server's mods and descriptions were
  downloaded on every refresh whether a filter was used or not. So a mod
  filter now finds every server running the mod straight away, not only
  those the launcher has read so far; servers read since still count too. If
  the service cannot be reached, the filters work as before, from the servers
  read here.
- **Each tab keeps its own search.** Text typed in the search box stays with
  the tab it was typed on: switching from COMMUNITY to OFFICIAL or LAN shows
  that tab's own search (empty at first), and switching back puts the
  COMMUNITY search back. Before, one search followed you to every tab and
  usually left the others looking empty.

## [0.9.4] - 2026-10-22

### Fixed

- **The LAN tab never seemed to refresh.** Every refresh carried the saved
  list over and only added to it, so every server ever run on the network -
  every test copy on every port - stayed listed for good, and stopping or
  starting one changed nothing. A LAN refresh (REFRESH or F5) now shows what
  is actually up: Steam's LAN search, this PC, and the saved servers on other
  PCs that still answer.
- **Mod Manager: the status explanation covered the buttons** at the bottom
  of the detail panel (Repair, Remove, Workshop, Explorer), with empty space
  below them. The buttons now sit on the panel's bottom edge, the explanation
  just above them however many lines it wraps to, and the facts list fills
  the rest.

### Added

- **The LAN tab checks this PC on the common ports.** Every LAN refresh asks
  127.0.0.1 on query ports 27015-27017 and 2303, 2403 ... 3003 (game ports
  2302, 2402 ... 3002, query port = game port + 1), plus every port a DayZ
  server process here holds - in well under a second. The log says which
  ports were asked and what answered.
- **REFRESH NETWORK** on the LAN tab, in BUILD INDEX's place (the index is
  for the internet list): asks every address on your home network on the
  same ports, from one socket, so a whole /24 takes about two seconds. Finds
  servers Steam's LAN search misses. Only private networks (10.x,
  172.16-31.x, 192.168.x) are scanned, and a network wider than /24 is
  scanned as the /24 around this PC. A server found this way stays in the
  LAN list for as long as it answers.
- **The last 10 LAN servers you joined stay on the LAN tab**, listed as
  offline while they are down, so the test server you just played on can be
  picked again when it comes back instead of vanishing from the list. Any
  server on this PC or a home network address counts. Kept in
  lan-joined.tsv beside the favourites.
- **A Feedback button** on the bottom bar, left of Settings. Write what's
  wrong or what you'd like, optionally how to reach you, and SEND - it goes
  to the same service the server list comes from, no account needed. Sent
  with it: the launcher version, the game and the Windows version. The
  launcher log (the last 200 KB) goes only if you tick the box, which says
  what it contains. A failed send keeps your message so you can try again.
  It also has a **Server name** box (the selected server is filled in) and
  a **Send the server's mods list** box: ticked, it sends the mods that
  server lists. Nothing about the mods on your PC is sent.
- **Report a server.** A flag at the end of every server row opens a
  Report window: pick what's wrong (fake player count, misleading name,
  cheating or admin abuse, offensive, scam or pay-to-win, something else),
  add details and, if you like, how to reach you. It sends the server's
  address, name, map and the player count it was showing - nothing about
  any player on it. Reports are read by a person before anything is done,
  and reports of the same server are reviewed together.
- **Reviewed servers are coloured.** The flag is grey for a server with no
  review, orange for caution, red for danger, and green for **Trusted** -
  curated servers, which say "Trusted" when you hover over the flag.
- **Server owners can ask for a review.** Click the flag on your server
  and tick **Review**: the window asks for a website that shows the
  server's IP and name, what you'd like reviewed, and an email or Discord
  name so we can reply.
- **Ping and players keep themselves current.** A server was asked once,
  when it first scrolled into view, and its ping and player count then never
  changed. The servers on screen are now asked again every 10 seconds while
  the launcher is the active window, and every 30 seconds while it is open
  behind another window - only the rows in view, so a full screen costs under
  1 KB a second. It stops completely while the game is running and while the
  launcher is minimised, and waits while a list is still loading.

## [0.9.3] - 2026-10-19

### Fixed

- **The Recent tab showed only a few of your servers.** Steam reports the
  whole history at once and then answers for about one server a second, so
  the list looked finished long before it was. Recent, Friends and LAN now
  wait for Steam to finish and count the servers that answered.
- **A server's mod list could be read short.** In rare cases the end of the
  list was found too early, so mods were missed and joining got you kicked
  for one of them. Where more of the list follows, it is now read to the
  real end.
- **The Map dropdown offered only the maps on screen** - two or three on
  Recent, Favorites or LAN. It now lists every DayZ map in the server list,
  fetched once in the background. The Country dropdown counts the saved
  Community and Official lists too.
- **Windows' "publisher could not be verified" prompt on every start.** The
  installed copy no longer inherits the download's "from the internet" mark,
  so the prompt appears once, for the download, not every time.
- **Typing in a dropdown could lag or close the launcher.** Windows'
  autocomplete is replaced with the launcher's own: typing narrows the list
  to entries containing what you typed, anywhere in the name.

### Changed

- **The filter panel opens much faster.** It is built in the background
  after start-up instead of on first click, and opening or closing it no
  longer re-lays out the whole window. Opening and closing it is no longer
  written to the log.
- **The server list and mod list draw about eight times faster**, so
  scrolling, selecting and live updates are smoother.
- Test builds show "Beta" before the version in the footer and the log.

## [0.9.2] - 2026-10-16

### Fixed

- **3rd person was shown backwards on DayZ 1.30 servers.** 1.30 turned the
  third-person setting into three modes (off, on, vehicles only) and the
  server tag the list reads now means the opposite of what it did: it is set
  when third person is ON. The "3rd Person View" filter follows the new
  meaning. Measured live: every 1.30 server named 3PP carries the tag.
- **An antivirus blocking an update no longer leaves you without a launcher.**
  The update now downloads as an .exe, so a scanner judges it before anything
  is replaced, and is read back to check it survived. The new version then has
  to report that it started; if it can't start, or is closed straight away,
  the old version is put back and you're told, with the download page to fall
  back on. What happened is written to the log. (Takes effect for updates
  after this one.)

### Added

- **A View column** in the server list: 1PP, 3PP or V3PP. Servers do not
  publish "vehicles only" - it looks the same as full third person - so V3PP
  is shown for a server that allows third person but calls itself 1PP. The
  filter counts V3PP as first person, as the game's own browser does.

- **Load mods from the Mod Manager.** Every mod has a tick box: ticked means
  loaded. Click a box, or select several rows and press Space. CLEAR unticks
  everything.
- **A Loaded Mods panel** sits above the mod list, always in view: every
  loaded mod, the count, and where the set came from (a server, a preset).
  Untick a row there to unload it; ticked mods no longer on this PC are listed
  too, so they can be forgotten. Drag the bar beneath it to resize.
- **START WITH MODS** starts DayZ (or Experimental, picked beside it) with the
  ticked mods and no server, at the main menu. Mods whose download never
  finished or whose folder is gone are named and left out, after asking.
- **Joining a server makes its mods the loaded ones.** After a join from the
  server list, the ticks are cleared and the mods that server loaded are
  ticked - including the copy you chose for any mod - so START WITH MODS
  starts the same set.
- **Presets.** A Presets drop-down applies a saved set of ticks. SAVE saves
  the ticked mods under a name, EDIT renames the chosen preset and can give
  it the mods ticked now, DELETE removes it (no mods are touched).

## [0.9.1] - 2026-10-15

### Fixed

- **Choosing a different copy of a mod did not change what the game loaded.**
  The game is given short links (in the game folder's !m) to each mod's
  folder, and a link made by an earlier launch was reused as it was - so the
  game kept loading whichever folder that mod had first been loaded from,
  whatever was chosen since. A link is now reused only while it points at the
  folder this launch wants, and is pointed at the new one otherwise. Only the
  link changes; no mod folder is touched.

## [0.9.0] - 2026-10-15

### Added

- **Launch options.** A LAUNCH OPTIONS button on the filter panel opens a
  window for extra game arguments added to every DayZ start: CPU cores
  (-cpuCount), extra threads (-exThreads), maximum memory (-maxMem), switches
  for -noPause, -noSplash, -skipIntro and -window, and a box for anything
  else. It shows exactly what will be added. The launcher's own arguments
  (-connect, -port, -mod, -name, -password and the rest) cannot be overridden
  from here - typing one is flagged and ignored, because a second copy would
  break the join. Saved per game; empty means the game starts as before.
- **Server passwords are remembered.** The last password used for a server is
  filled in next time, shown only as dots. It is stored encrypted with
  Windows' own per-user encryption, so the file is useless on another PC or to
  another Windows account. SHOW never reveals a remembered password - only
  what is typed into the box - so nobody at the PC can read one off the
  screen. Untick "Remember password" to forget it.
- **Finding a local server's query port.** Joining a server on this PC now
  tries the port that answered last time first. If none of the usual ports
  answer, the launcher offers - once per join - to scan this PC's ports for
  it, which takes about two seconds. If it still cannot be found, it says so:
  "Local server query port not found, Please configure in ServerDZ", with the
  steamQueryPort line to add. If no DayZ server is running at all, it says
  that instead.
- **Game version check before joining.** The server's DayZ version is compared
  with the installed game's before anything starts. When they differ, the
  launcher says which is newer and what to do - let Steam update the game, or
  wait for the server - and asks before starting anyway, instead of the game
  loading for a minute only to be refused with a version mismatch.
- **F5 refreshes the server list**, like the REFRESH button.
- **Pick which copy of a mod is loaded, from the mod list.** A mod with other
  versions on this PC shows a ▾ after its name; click the name and a
  drop-down lists every copy of that mod on this PC - its normal copy, and your local builds - with a tick on the one that
  will be loaded, plus Browse and "Don't load this mod". Copies are found by
  the PBOs inside them (the prefix in each PBO's header), so @MotoX_261007
  is offered for MotoX and nothing else is.

### Changed

- **Choosing a different copy of a mod now shows.** The choice always reached
  the game, but the mod list kept showing the Workshop copy's state, so it
  looked as if it had not worked. The row now says "your copy: @Folder" (or
  "OFF - not loaded"), the Info window shows where it loads from, and its
  Explorer button opens that folder. The Edit window lists only copies of
  the same mod - it used to add every local mod, and guessed relatives from
  the start of the name.

### Fixed

- **The launcher could crash, mostly as it closed.** It never shut its Steam
  connection down, so Steam's own threads were still running while Windows
  ended the process, and Steam's crash handler aborted it - Windows had logged
  it dozens of times. Steam is now shut down properly once the last window
  closes. Steam's in-game overlay, which Steam was loading into the launcher,
  is also asked not to draw there.
- **A server's mods could stay on "Querying server rules..." for ever.** The
  mod query asked game port + 1 even when the status check had already found
  the server's real query port (a server left at DayZ's default answers on
  27015 or 27016), and a query that got no answer was simply started again
  on the next redraw, endlessly. It now uses the same port the status check
  found, falls back the same way, and when a server really does not answer it
  says so and waits 30 seconds (or a refresh) before asking again.

## [0.8.4] - 2026-10-07

### Fixed

- **A server could be shown with mods it does not run.** The signature list at
  the end of a server's reply is a run of length-prefixed key names, and three
  names in a row can line up exactly like a mod record - "aicsm", "AJ45",
  "Akol.MountsAndSights" read as a hash, a workshop id of 892619329 and a mod
  name. A reading built that way can also end exactly on the last byte, and
  with more records than the real list it won. Measured on a LAN server
  running 3 mods with 107 signing keys: it was shown 4 mods made of key names
  instead of "Zombie Bikes (testing)", "@COT_dzpmtest" and "Community
  Framework". A real record's hash and id are binary - all eight bytes
  printable is about a 1 in 250,000 chance - while a record cut out of key
  names is printable every time, so a reading in which EVERY record is text is
  now rejected. Checked on 189 live servers: 188 read exactly as before, and
  the one that changed had the same fault ("DannyDoom", "Wardog.v3" listed as
  mods instead of Dogtags, BodyBags, ATPL Pack and Community Framework).
- **Signing keys after an empty entry were lost.** A server can send a
  zero-length key name; reading stopped there instead of skipping it, losing
  37 of 107 keys on the LAN server above.

## [0.8.3] - 2026-10-05

### Fixed

- **Local and LAN servers shown as offline while running.** A server known
  only by its address (a favourite, a direct connect) had its query port
  guessed as game port + 1, and DayZ's default when steamQueryPort is not set
  is 27016 - so a local test server sat as Offline in Favorites. Steam's LAN
  list could also carry a stale port. When a check gets no answer and the port
  was a guess, or the server is on this PC or a private network, the likely
  ports are tried (the local server's own, 27015, 27016); only an answer for
  the right game port counts, and the port that worked is remembered. CONNECT
  records the port it finds too.
- A server that does not reply logs "no reply" instead of a null-reference
  message.

## [0.8.2] - 2026-10-05

### Fixed

- **Favourite servers missing from Community.** A favourite, or an address
  un-flagged in Settings, could be absent from the downloaded list and so
  vanish from the Community tab (it still showed under Favorites). Such
  servers now always stay in the list - from the previous copy, or rebuilt
  from the favourite itself, with the live query filling in the rest.

## [0.8.1] - 2026-10-04

### Added

- **Ready-made server lists.** The launcher downloads Community/Official
  lists from the Beautiful Potato server list - a service that rebuilds them
  continuously from Steam's Web API - in a second or two, instead of asking
  Steam itself (rationed to about one request a minute once a sweep is under
  way; a full Project Zomboid index took half an hour). The same service
  gathers every server's mods and description; the launcher parses those with
  its own A2S parser (A2S.ParseRulesReply), so Has Mods filtering and game
  modes work for the whole list at once. Anything going wrong - no answer, an
  error, a list older than two hours - and it asks Steam exactly as before.
  `relay.txt` in the data folder overrides the address, or turns it `off`.
- **Default-named Zomboid servers hidden.** 17,679 of 35,102 were still called
  "My PZ Server"; hidden unless searched by address or a favourite.

### Changed

- **The Steam session opens at startup**, so Steam shows the game being
  browsed even when the list comes from the download or a recent copy.

## [0.8] - 2026-10-03

### Added

- **Project Zomboid.** A Game picker at the top of the left rail switches the
  launcher between DayZ and Project Zomboid (each game keeps its own lists,
  favourites and settings - Zomboid's in a `zomboid`
  folder beside DayZ's, which does not move). For Zomboid:
  - The Steam session is opened as app 108600, so Steam shows Project Zomboid,
    and the list is Steam's master list for that app.
  - A **Version** column, coloured green when it matches the installed game,
    and a **Version** dropdown in the rail (where DayZ's Stable/Experimental
    box is) that filters the list - a server on another version will not let
    you in. The 3rd Person filter becomes **PvP**.
  - Past Steam's 10,000 cap by **name slices** (`a*`, `b*`, ...). Zomboid's
    tags are `;`-separated, so Steam's tag filters match nothing, and its map
    and password filters return nothing either - those two filter locally.
    Steam rations server-list requests - after the first four of a sweep,
    about one in 40-50 seconds is answered and the rest come back empty in a
    second (`b*` and `c*`, refused in a sweep, held 1,538 and 1,172 servers
    asked alone). So an empty slice is asked again after ~20 s, then ~40 s; an
    ordinary refresh takes 6 slices, and BUILD INDEX all 46 (about half an
    hour, in the background).
  - The mod panel reads the server's mod ids (A2S rules `mods:1/N`) and finds
    each one's workshop item - from the `mod.info` files on disk, then by a
    Steam Workshop search whose result must declare `Mod ID: <id>` in its
    description. Verify, Sub, Remove and Page work on those. A server whose
    rules are cut short says "8 of 272 mods listed".
  - CONNECT starts `ProjectZomboid64.exe +connect host:port [+password]`,
    after warning if the server's version differs from yours. The game asks
    for the account name in its own connect window, and downloads missing
    mods itself while connecting.
  - **Join window: server password, account and Steam Relay.** The game's
    command line takes only `+connect` and `+password`. Its connect window is
    meant to fill the account from the game's saved accounts
    (`Zomboid\db\ServerListSteam.db`), but on a `+connect` start it never
    can: `ServerConnectPopup:setServer` compares the saved port (a number)
    with the one it was given (text), which in Lua never match - so the window
    always opened empty, Steam invites included. The launcher now installs a
    small **join helper mod** in `Zomboid\mods`, enabled for the main menu only
    (`default.txt`, backed up first), and leaves a one-line request in
    `Zomboid\Lua\ABPL_join.txt` naming the server, account and relay choice.
    The helper fills those in; when the game holds that account's password,
    its Connect sends the saved hash as the game's own server list does. It
    clears the request once used. Joining a server reloads Lua with the
    server's mods, so the helper is gone before any server sees it. The
    launcher only READS the game's database (to list the accounts) - an
    earlier attempt that reordered accounts there was removed, as the window
    never reached them. Passwords are never read or written by the launcher.
  - No fake-server screening: Zomboid's list does not have DayZ's redirect
    farms, and its real servers run 170-200 slots, which the DayZ capacity
    rules would hide.
- **Steam API from newer SDKs.** Project Zomboid's `steam_api64.dll` has no
  `SteamAPI_Init` export, only `SteamAPI_InitFlat`; both are now tried. Only
  one `steam_api64.dll` is ever loaded per process, and the server browser
  binds through it rather than loading a second copy.
- **Switching game is seamless.** The window never closes: it is now a small
  host (`LauncherWindow`) that owns the size, position, title and icon, and
  the launcher itself is embedded inside it. Choosing the other game builds
  that game's launcher and swaps it in, with drawing held off so there is no
  half-built frame; the window and its taskbar button stay put. In between,
  the Steam session is re-opened as the other game's app (the same SwitchApp
  that moves DayZ between stable and Experimental), so Steam shows the new
  game at once. That re-open now holds the Steam API lock, so a background
  Workshop lookup can never be mid-call while it happens.
- **Other games' servers are left out of Zomboid's list.** Steam's list for
  app 108600 also carries ~2,100 servers whose game folder is not `zomboid` -
  711 V Rising, 228 CS:GO, 106 Left 4 Dead and others. Only `zomboid` servers
  are shown. (Not fake-server screening - these are simply other games.)
- **Project Zomboid logo** in the rail, recoloured light for the dark theme,
  with the same unofficial-launcher disclaimer as DayZ's.

## [0.7] - 2026-09-26

### Changed

- **The built-in server list has the fakes taken out.** ~13k servers instead
  of ~112k, and 0.4 MB instead of 2 MB: the steam.dayzed.gg snapshot of
  Steam's master list (included with their permission) is screened by the
  launcher's own fake-server rules before it is embedded - 95,699 of 109,069
  removed. Rebuilt by tools/build-default-servers.py, which runs
  tools/screen-default-servers.ps1 against the built launcher so the list and
  the browser can never disagree.
- **MIT licence** added.

## [0.6] - 2026-09-24

Released as v0.6; v0.55 was the local test build of the same work.

## [0.55] - 2026-09-24 (pre-release)

### Added

- **Update notifications.** On start (and every six hours) the launcher asks
  GitHub for newer releases - pre-releases included. When there is one the
  footer version turns yellow and an [UPDATE] button appears beside it; it
  opens the change log with an UPDATE NOW button. The update downloads the new
  exe, checks its size, that it is really the launcher and that it is the
  version the release claims, then swaps it in and restarts. No installer, no
  administrator. Versions compare like decimals: 0.55 comes before 0.6.
- **The exe installs itself.** Run from anywhere, it offers to install to
  `%LocalAppData%\Programs\A Beautiful Potato Launcher` with Start menu and
  desktop shortcuts and an entry in Settings > Apps - no MSI, no
  administrator. Not Program Files: that needs administrator to write, which
  would put a UAC prompt in front of every update. Running an older copy when a
  newer one is installed opens the installed one instead; a newer copy offers
  to update it. Uninstall from Settings > Apps, optionally with settings.
  Developer builds (under bin\) never ask.
- **Built-in server list.** A fresh install opens with ~112k servers
  (steam.dayzed.gg snapshot) instead of an empty list.
- **LAN tab finds servers on this PC.** Running DayZ servers are found by the
  ports their process really has open, so their query port is exact.

### Fixed

- **Direct Connect did nothing** but write "Direct connect requested." to the
  log; the popup is back. Joining now tries every likely query port (reported,
  local process, game port + 1, 27015, 27016) instead of game port + 1 alone.
- **Local mods matched by their mod.cpp name**, which is what a server reports -
  "BeautifulEarplugs (testing)" now finds @BeautifulEarplugs.
- **Mod info for local mods** shows the real folder, status and an Explorer
  button; the description box fills the window.
- **Flagged servers list** no longer shows why a server was flagged, and
  searching it is fast.

## [0.3] — current build (pre-release)

### Fixed

- **A server could be launched twice by clicking too fast.** Double-clicking a
  row launches, and so does CONNECT, and for the first few seconds nothing on
  screen has changed - so an impatient second click started a second copy of
  DayZ. The damage outlives the mistake: BattlEye's launcher is still waiting
  on the second one, so closing the first game makes it start the game AGAIN.
  A launch now buys twenty seconds of quiet. Another launch in that window is
  refused **silently** - a dialog would be one more thing to click away from
  someone already clicking too fast, and the launch they asked for is happening
  anyway - with the reason written to the log. CONNECT reads "STARTING..." and
  the server rows are drawn dark grey to say "not now". Only the text: the row
  banding and the panel behind it are untouched, and the list stays live so it
  can still be scrolled - the double-click it would otherwise have swallowed is
  already refused at the door. Twenty seconds because DayZ's own window is on
  its way up by then. Pressing CANCEL ends the quiet period immediately:
  somebody who has just cancelled is entitled to pick another server at once.
  Tested on the real members: quiet for a measured 20.0 s, CONNECT disabled
  throughout and restored by itself, row text 88,88,94 during and 220,220,220
  after with the background unchanged at 30,30,34, and cancel clearing it
  early.
- **Cancel could not catch the game in time, and DayZ loaded anyway.** It
  killed once, at the instant it was pressed - but the launcher starts
  BattlEye's launcher, BattlEye starts the game and exits, and the gap between
  those is seconds long. Press Cancel in that gap and there is nothing running
  under either name to kill, so nothing was, and DayZ carried on loading.
  Cancel now arms a watch rather than firing once: whatever is running is
  killed immediately, and anything that appears afterwards is killed as it
  appears, for up to two minutes. The window stays up saying "Cancelling..."
  while it waits - closing it while DayZ was still coming up would have been a
  lie - and changes to "Stopped." once it has caught the game, then closes.
  Tested against the exact race, with a stand-in process: Cancel pressed with
  nothing running, the process started three seconds later, killed by the
  watch, "DayZ was stopped." logged and the window closed itself.
- **The additional mods folder is searched properly, not one level deep.** It
  only ever listed the folders directly inside it, so a mod kept the way a
  working tree keeps them - `P:\Published\COT\@COT_dzpmtest` - was invisible,
  and every server asking for it said "NOT FOUND in your mod folders" while the
  mod sat on disk. It now walks up to four levels down, taking any folder
  named `@Something` or holding an `addons` folder or a manifest, and does not
  descend into a mod it has already found. Steam's own workshop folder is still
  read flat, since it is one level of numbered folders and walking into them
  would be wasted work. Measured on a real tree: 37 mods under `P:\Published`,
  including the three nested under `COT\` and `Testing\`, and nothing from
  inside any mod's `addons`.
- **The launcher vanished when joining a server** - no window, no error, the
  log stopping mid-sequence at "closing the session as app 221100" with no
  crash entry after it. The app-id switch tore the Steam session down and only
  then told the browser to let go of its query, so cancelling and releasing
  that query went through an interface whose session no longer existed. That is
  an access violation, and .NET Framework does not turn those into exceptions -
  the process is simply gone, which is why nothing was written to the log or
  to the crash handler. It survived every test until a REFRESH happened to be
  in flight, because with no query active there was nothing to release. The
  browser now lets go BEFORE the session closes, and `Stop` checks the
  interface pointer as well as the query handle. Proved both ways against a
  live Steam client with a query genuinely in flight (10,000 servers, not yet
  done): the old order dies with `AccessViolationException` in
  `SteamServerList.Stop`, the new one completes the whole cycle - switch,
  rebind, new query returning 187 Experimental servers, and back to 221100.
- **The Hide button on the starting window was clipped along its top edge.**
  The note above it was 34 px high where the text needed 26, and the extra
  reached down over the button - a label added before a control sits on top of
  it in WinForms z-order, so it painted over the button's top edge. The note is
  now sized to its text, and on the Beautiful Potato version the button sits
  level with the potato instead of stranded below it.
- **Steam no longer counts play time for both DayZ builds at once.** The
  launcher has to claim DayZ (221100) for its own Steam session, because that
  is the only way to reach the workshop, and it keeps that session open on
  purpose - the browser needs it. Join an Experimental server and the game
  announces itself as 1024020 while the launcher is still announcing 221100,
  so Steam sees DayZ *and* DayZ Experimental running and adds time to both for
  as long as the launcher is open. Once the game is started, the launcher's
  session now moves onto the build actually being played, leaving one game
  running. A session's app id cannot be changed, so it is closed and re-opened
  (`SteamWorkshop.SwitchApp`): every delegate bound to the old session is
  dropped and the server browser is told to forget its interface pointer, which
  belonged to the session that just ended - and a new one is bound in the same
  breath, so the player sees nothing: the launcher never closes, the window
  does not flicker, and live player counts keep working without anyone
  pressing REFRESH. Anything that touches the workshop - verifying,
  downloading, the Mod Manager - calls `EnsureWorkshopApp` first, which moves
  the session back to 221100, because mods belong to 221100 whichever build is
  played. Verified in one process against a live Steam client: browser
  connected, session re-opened as 1024020, browser rebound, session back to
  221100, browser still connected.
- **The launcher no longer re-downloads perfectly good mods when it cannot
  reach Steam.** Seen in a real log: a player restarted the launcher as
  administrator, pressed CONNECT without pressing REFRESH first, and all seven
  of the server's mods - every one of them already `[ok]` on the timestamp
  check - came back `[WAITING]` and were sent to the download window, which
  then failed. The Steam API is only initialised when something asks for it,
  and pressing CONNECT straight after starting the launcher asks for nothing;
  the verification step then read its own silence as "still updating" for every
  mod. It now initialises Steam itself, and when Steam cannot be reached it
  says so and lets the timestamps stand - they had already passed every mod in
  the list - so the join goes ahead instead of stalling behind a download that
  was never needed.
- **The game is found on any Steam library drive, so the launcher no longer
  needs to be "run as administrator".** It looked for DayZ in exactly one
  place, `<SteamPath>\steamapps\common`, so anyone whose DayZ sits on a second
  drive was told the build was not installed - and since the workshop folder
  was derived from the same root, their mods read as missing too. Steam's
  `steamapps\libraryfolders.vdf` is now read (see `SteamLibraries.cs`) and every
  library is searched; the Steam path the rest of the launcher works from is
  the library that actually holds the game. The vdf is world-readable, so no
  elevation is involved. Running elevated never fixed this - it only appeared
  to, because an elevated run usually coincided with other things working.
  When the build really is absent, the error now lists every folder searched.
- **Steam's location is also read from the machine-wide registry key** when the
  per-user one is missing - Steam installed but never started - or when it
  belongs to a different account, which is exactly what happens when someone
  right-clicks "Run as administrator" and enters another user's credentials.
  Both keys are readable without elevation.
- **The logs and `serverdata` folders fall back to
  `%LOCALAPPDATA%\A Beautiful Potato Launcher`** when the folder holding the
  executable cannot be written to - the launcher dropped into `Program Files`,
  typically. Both used to be created beside the exe unconditionally: the log
  silently vanished (so "send me your log" produced nothing) and the
  diagnostics dump threw. Beside the exe is still preferred and still used
  wherever it works, tested by writing a file rather than by trusting
  `CreateDirectory`. See `AppPaths.cs`.

### Added

- **A red Cancel button on the starting window**, beside Hide. DayZ takes a
  minute or two to appear, and until now a wrong server or a change of mind
  during that minute meant waiting for the game to finish loading just to quit
  it. Cancel kills what the launcher started - BattlEye's launcher - and the
  game itself if BattlEye has got that far. It is deliberately a stronger red
  than the muted one the other dialogs use for "no thanks", because it stops
  something already under way and must not be mistaken for Hide, which only
  gets the window out of the way. Esc still hides rather than cancels. Once the
  game is up the button disappears: the window is about to close itself, and a
  button that kills a running game is not what anyone expects to find there.
- **"NOT FOUND - click to say where it is".** A local mod the launcher cannot
  place used to be a dead end: a red line in the mod panel and nothing to do
  about it. Clicking that row now asks where the mod is, with the path and a
  Browse button, and says what it makes of the folder as it is typed - whether
  it has an `addons` folder in it, or whether the `@Thing` you meant is one
  level further in, which is the usual mistake. The answer is kept as an
  ordinary mod override, the same mechanism that points a workshop mod at a
  local build, so the command line already knew how to use it and it is asked
  once rather than every join. A join that hits a missing local mod asks the
  same question instead of quietly dropping the mod and letting the server do
  the explaining with a kick.
- **An egg for our own servers.** Join anything with "A Beautiful Potato" in
  its name and the starting window grows a line along the bottom - **You Are A
  Beautiful** followed by the potato himself. Matched on the name rather than
  on a list of addresses, because addresses move and the name does not, and a
  community server that happens to be called something similar getting the
  kind word too is no loss. Everywhere else the window is exactly as it was.
- **A "Starting DayZ..." window while the game gets on its feet**, with the
  server's name, a `||||||||..........` meter and large text. From the moment
  the launcher hands over to BattlEye, DayZ can take a minute or two to put
  anything on screen; all the launcher said about it was one line in the log
  panel, which is small and goes unread, so players read the silence as failure
  and pressed CONNECT again - starting a second copy and making it worse. It
  is modeless, so the launcher stays usable behind it, and Esc or Hide dismiss
  it. **The meter is honest about being a guess:** DayZ reports no progress, so
  it fills against the clock over about 75 seconds and deliberately stops at
  nine tenths rather than sitting full while nothing happens; past that it says
  a first launch or one after an update is slower. What is real is the finish -
  the game's own process is watched for, and that is what fills the bar, changes
  the headline to "DayZ is running." and closes the window 2.5 seconds later.
  Verified on screen in both states, and the close measured at 1.9 s after the
  process was seen.
- **A name is settled before the first join, and it is never "Survivor".** DayZ
  takes the in-game name from `-name=` on the command line and nowhere else,
  so a player who never set one is called Survivor - as is everyone else who
  never set one, which makes a server unreadable to its admins and a player
  unable to find their own body. On the first join with no name, a dialog asks
  for one. Pressing OK with the box empty is a real answer meaning "you pick",
  and produces `Spud` plus four digits - `Spud7575`. "Survivor" in any casing
  is refused outright, with the reason shown, rather than quietly swapped, so
  nobody walks away thinking they are wearing a name they are not. Whatever is
  settled on is saved and used from then on until they change it.
- **The title bar says when the launcher is elevated**: *A Beautiful Potato
  Launcher   (elevated User: Administrator)*. Elevation decides who owns every
  file the launcher and the game write from that point on, and there was
  otherwise nothing on screen to show it.
- **"Unable to locate a running instance of Steam" is caught before the game
  shows it, and explained.** That box is DayZ's own - `DayZ_x64.exe` calls
  `SteamAPI_IsSteamRunning()` on startup and puts up its own message when the
  answer is no - so its wording cannot be changed from here. The launcher now
  asks the same export, through the same `steam_api64.dll` the game will load,
  before starting anything. **Reproduced and measured:** with Steam started as
  administrator and the launcher not, `SteamAPI_IsSteamRunning()` returns
  false - even though `SteamAPI_Init` in the launcher itself still succeeds,
  which is why the browser works while the game refuses to start.
- **A choice when that happens, instead of a dead end.** The launcher explains
  the cause and offers both ways out: *No* - close Steam and start it normally,
  the fix that lasts, which is what the status bar then says; or *Yes* -
  restart the launcher as administrator so it matches Steam, with the game
  inheriting that. The second is quicker and the dialog says what it costs
  (everything downloaded keeps belonging to the administrator account). "Close
  Steam and start it normally" is the default button. A dismissed UAC prompt
  changes nothing and says so.
- **The launcher tells the player when Steam is running as administrator, and
  to close it and start it normally.** Reported from the wild: with Steam
  elevated, launching fails with a Windows box titled with the path to
  `DayZ_x64.exe` - *"Windows cannot access the specified device, path, or
  file"* - and mod downloads fail too. Everything an elevated Steam writes, the
  game and every mod, belongs to the administrator account, and the player's
  own account can then be refused when it tries to run or update those files.
  `Elevation.cs` reads both processes' tokens, the advice names the fix (close
  Steam, start it without "Run as administrator", and Verify Integrity if the
  files are already owned wrongly), and every log records
  `Elevation: launcher normal, Steam ADMINISTRATOR`. The reverse - elevated
  launcher, normal Steam - is called out too, since it leaves
  administrator-owned files in the player's own mod folders. Detection needs no
  elevation itself.
- **A join checks the game can actually be run before starting it.** The
  Windows box above comes from BattlEye, which starts `DayZ_x64.exe` after the
  launcher starts `DayZ_BE.exe`, so the launcher never saw the failure and
  could not explain it. Both executables are now opened for reading first; if
  either is refused, the launcher says so itself, with the elevation advice
  when that fits and the ordinary causes (anti-virus, files owned by an
  elevated install, a drive that has gone away) when it does not.

### Measured

- **A launcher running normally CAN still reach an elevated Steam.** Tested
  with Steam started as administrator: `SteamAPI_Init` succeeded, ISteamUGC
  bound and the server browser connected. So an elevation mismatch is recorded
  in the log and explained when something else fails - it does not block a
  join, which was the first shape this took and would have stopped players who
  were working fine.

### Changed

- **Unofficial-launcher disclaimer.** "A Beautiful Potato Launcher is an
  unofficial third-party launcher made by community members for the DayZ
  community. It is not endorsed by, affiliated with, or sponsored by Bohemia
  Interactive a.s. All trademarks are the property of their respective
  owners." Shown to the right of SEARCH, and as the hover text (and
  screen-reader description) of the DayZ logo. One `Disclaimer` constant
  feeds both so the wording cannot drift. Beside SEARCH it shows in full on
  windows about 1,500 px wide or more; narrower, it ends in "..." and the
  full text is in its tooltip.

---

## [0.25] — published

### Added
- **Version number in the footer**, just left of Settings: `v0.25 · 2026-09-21 05:09`.
  Every build is stamped with its build time (the informational version reads
  `0.25+20260921.0909`, UTC), because test builds happen many times a day at
  the same version number and a bug report needs to say which one it came
  from. The tooltip gives the UTC build time, and the log's "Launcher started"
  line now records the version too. Version set to **0.25**. To move to the next
  version, bump `<Version>` in the project file and start a new section above
  this one.
- **Changelog.** This file.
- **Mod Manager: INSTALL BY ID.** Enter a workshop id and the mod is
  subscribed and downloaded. Accepts a pasted workshop URL as well as a bare
  number, since the id is usually arrived at by copying the link. Subscribes
  *before* downloading — asking Steam to download an item the account does not
  own is a no-op that reports success, which looks exactly like an instant
  download of nothing. Reuses the existing download window for progress, drops
  the path and index caches afterwards, and selects the new mod in the list.

### Changed
- **The Browse dropdown carries the server list's colours** — Stable green,
  Experimental orange, "All servers" plain. Owner-drawn, using the same values
  as the Game column so the two agree at a glance.
- **The FILTERS button turns amber with a bullet when any filter is set.** A
  filter left on with the panel closed is invisible, and that is where "why can
  I not see any servers" usually ends. Driven by a new `AnyPlayerChose` rather
  than the existing `AnyActive`, which includes the tab-driven Official setting
  and would therefore be true the moment you left the Recent tab. It also covers
  the newer controls — regions, countries, required mods, game modes, the two
  sliders — that `AnyActive` predates.
- **Official servers named `- MI` are shown as `- Miami`.** Bohemia's datacentre
  codes are cities, and that one reads as Michigan to everyone who sees it while
  the hardware is in Florida. Applied where the name enters the index rather
  than at draw time, so searching "Miami" finds them. Only `MI` is expanded —
  the rest are unambiguous, and every expansion changes what a player sees.
  12 servers affected, country resolution unaffected.
- **A mod more than 5 minutes out of step with the workshop is updated before
  joining.** `StaleTolerance` went from a day to five minutes. The day existed
  to absorb workshop *page* edits, which move the "updated" time without
  changing any files; that job is now done by remembering Steam's own answer.
  Once Steam confirms our copy is current for a given publication time it is
  recorded in `steam-confirmed.tsv`, so a page edit does not bring the mod back
  as "out of date" on every Connect — and the record lapses the moment the
  author publishes again. Out-of-step mods go through Steam's check rather than
  straight to the download window, because an already-current mod transfers
  nothing and a window waiting for bytes would never finish. Measured: 3 of 880
  installed mods sent to Steam on the first Connect (3.7 s, none needed
  fetching), 0 on the second.
- **Steam's confirmation allows time per mod.** Steam answers one at a time,
  ~1.4 s each, so the fixed 15 s deadline could expire before later mods were
  reached and send current ones to be downloaded. It is now 4 s + 2.5 s per
  mod, capped at 90 s.

### Fixed



- **Official servers showed the wrong country.** Bohemia's entire fleet sits in
  RIPE blocks registered to Germany and Luxembourg, so the registry table filed
  New York, Miami, Sao Paulo and Sydney servers under DE/LU. Their names carry
  the datacentre — `3208 | NORTH AMERICA - MI | Temp` — so that is used instead
  for these servers only; a community server's name is whatever its owner typed.
  **99 of 181 officials were being mislabelled.** Note the codes are cities:
  **MI is Miami**, not Michigan.
- **Connect could join with a mod republished minutes earlier.** The timestamp
  check allows a day of slack, because the workshop's "updated" time also moves
  when only a description or image changes. A mod author republishing at 04:47
  and joining at 04:50 sat inside that slack and was waved through. Connect now
  has **Steam** confirm any mod in doubt: Steam compares the content manifest,
  which moves only when the files do. Measured: asking about an already-current
  mod settles in ~1.4 s and transfers **0 bytes, rewrites nothing**; anything
  Steam decides to fetch joins the download window and is waited on before
  launching. Steam answers these one at a time, so only doubtful mods are
  asked — a copy downloaded *after* the workshop last published cannot be
  behind, and that is 862 of 880 installed mods. Result: 1 of 5 mods asked on
  the MotoX server, 1.5 s added to Connect. The same check confirmed two mods
  the timestamp rule was flagging were metadata-edit false positives.
- **Workshop ids ending in `0x02` were silently corrupted.**
  `NormalizeWorkshopId` subtracted 2 from any id whose low byte was `0x02`, on
  the theory that DayZ emits a stray tag shifting ids by +2. That broke one
  workshop id in every 256 — `3805561602` ("Fill Direct From Pumps") was
  reported as `3805561600`, which does not exist. Checked against Steam's
  catalogue:

  | id | exists | title |
  |---|---|---|
  | 3805561602 | yes | Fill Direct From Pumps |
  | 3805561600 | no  | — |
  | 1797720066 | no  | — |
  | 1797720064 | yes | WindstridesClothingPack |

  So the drift is real for *some* records and not others, and the number alone
  cannot tell them apart — guessing corrupted good ids at the same rate it
  fixed bad ones. The id is now taken exactly as the server sends it (the wire
  bytes were verified by hand against a live packet), and the ambiguity is
  resolved where it can actually be checked: `ResolveDownloadId` asks Steam's
  catalogue before a download and only falls back to `id - 2` when the original
  genuinely does not exist.
- **The mod panel refreshed forever after installing a mod by id.** The
  publication-time prefetch selected ids whose time was still *unknown*, which
  reads correctly and is a live lock: the fetch finishes, the panel repopulates,
  and any id Steam did not answer for is still unknown - so it asks again,
  forever. The panel flashed continuously and the window could not be clicked.
  A newly installed mod is exactly the case Steam has no time for, which is why
  INSTALL BY ID set it off every time. Ids are now remembered as **asked**
  rather than answered, so each is requested once per session; installing by
  hand clears that list so the new mod still gets checked. Verified: 12
  populates, 3 requests.
- **The Mod Info window disagreed with the panel and with the launch check.**
  Its "Difference" row did its own subtraction of meta.cpp against the workshop
  date, while the panel and `Launch` use `StaleBy` — so Info could say OUT OF
  DATE, the panel show green, and joining repair nothing. All three now call
  `StaleBy`. **The panel was right:** in all 7 disagreements the copy had been
  *downloaded after* the workshop last published; only the author's own
  meta.cpp label was stale. Judging by meta.cpp alone would have re-downloaded
  7 mods that were already correct. The window now shows all three dates —
  meta.cpp, downloaded, workshop — and says so explicitly when the label is
  behind but the copy is current.
- **The mod panel never checked for updates.** `PrefetchWorkshopTimes` was only
  called from the launch path, so outside a launch the workshop publication
  dates were unknown — and `StaleBy` compares those against the local meta.cpp,
  so with nothing to compare it returned "up to date" for everything. Measured:
  0 of 60 mods had a known workshop date before the fetch, 60 of 60 after. The
  panel now fetches them in the background when a server is selected and
  repaints when they arrive.
- **The Mod Info window hid the timestamps it could not fill.** "Workshop
  version" was omitted entirely when Steam had not been asked — which looked
  like the mod had no such date rather than like nobody had checked. Both rows
  now always appear, with an explicit "(not checked yet)", plus a **Difference**
  row spelling out the gap.
- **The Region filter disagreed with the Country column.** `PassesRegion` read
  the address directly instead of the name-first rule, so US official servers
  showed `US` in the column while the Europe filter claimed them. There is now
  one place that answers this — `IpRegion.CountryOf(name, host)` — and the row,
  the column and the filter all call it. Verified: 181 officials, 0
  disagreements; 48 now under North America rather than all 130 under Europe.
- **The "not configured yet" notice was drawn in the refresh column.** That
  column is 26px wide, so the text was invisible. It goes in the Name column.
- **Unknown countries show `??` rather than a blank cell.** A blank reads like
  nobody looked; two question marks say we looked and could not tell. Sorts as
  unknown, not as a country.
- **OFFICIAL and COMMUNITY tabs were showing each other's servers.** Nothing set
  `_filters.Official` from the tab, so it sat on `Any` and both lists were
  unfiltered — the Official cache held 5,649 servers of which 176 were actually
  official. The tab now drives it, for the Steam query *and* the local match.
  Recent, Friends, LAN and Favourites are deliberately left alone: which hive a
  server is on is not what those lists are about. Verified at 0 leakage in both
  directions.
- **Chip entries overflowed and covered their neighbours.** The Has Mods control
  was 660px wide starting at x=118, running clean across the panel and over the
  3rd Person, Mods and checkbox controls on the right. It is 250px now, matching
  the rest of its column, and the chip area **scrolls** — previously it simply
  stopped drawing once the rows ran out, making a filter the player had set
  invisible. Mouse wheel, drawn scrollbar, and it jumps to the newest chip as
  one is added.
- **The logos were missing from the main window.** `LoadImage` looked for an
  `assets` folder beside the executable, but the images are embedded resources
  and nothing deploys such a folder — so it silently returned a 1×1 bitmap and
  the logos were absent rather than broken-looking. It now reads the embedded
  resource first and falls back to disk for source-tree runs.
- **Chip entries are below the input, not beside it.** Beside the box there was
  room for two or three mods before the rest ran off the edge. They now sit
  underneath across the full width and wrap onto two lines — measured at six
  long mod names in 660-720px, where the previous arrangement held three.

### Investigated and rejected
- **Flagging country mismatches by ping.** Measured and abandoned: A2S ping is
  dominated by server-side processing, not distance. Pinging one server five
  times gives a median spread of **50 ms** and a worst case of **194 ms**, while
  the gap between country medians is only **20-30 ms** (SG 108, DE 118, US 127).
  The noise on a single server is larger than the difference between continents,
  so any threshold would flag legitimate servers constantly. Within-country
  spread is also enormous (DE: 79-479 ms). A bundled GeoLite2 database is the
  route to better accuracy, not latency inference.

---

## 2026-09-20

### Renamed
- `BeautifulPotatoExpLauncher` → `ABeautifulPotatoLauncher` (namespace, assembly,
  executable, project file, `%APPDATA%` folder, installer, tooling). The launcher
  covers every DayZ server, not just Experimental.
- `ServerStore.BringForwardOldData` copies the old AppData folder forward once,
  gated by a marker file rather than by whether the new folder exists — it can
  exist and still be empty. Reads from both previous names. The old folders are
  left in place.

### Added — server index
- **Past Steam's 10,000-server cap.** The cap is per *request*, so the list is
  swept in narrower slices and merged. Measured: one plain query returns 4,997
  servers with details; adding per-map, populated-only, modded and first-person
  passes reaches 18,502.
- **Persistent map index** (`maps.txt`). Every map name ever seen, kept forever —
  there is no endpoint that lists DayZ maps, so they are learnt from servers.
- **BUILD INDEX button.** Sweeps every known map in one run.
- **Per-map results** logged after each sweep, and recorded in `map-counts.tsv`.
  Maps that return nothing twice running are skipped; one non-zero reading brings
  them back.
- **Repeat passes** for the busiest maps during a full build. Steam returns a
  *slice*, not the list: `map=chernarusplus` three times gave 3701/3702/3702
  servers, but run 2 added 289 the first never mentioned and run 3 another 223.
- **The index is saved while it builds**, every 30s and on close, not only when a
  sweep completes.
- **Live A2S replies are written back into the index** — names, player counts,
  tags — so a rename survives re-renders and restarts.
- Retention raised 7 → 30 days: a refresh only asks about 12 maps out of 100+, so
  a live server on a quiet map could go a fortnight without being seen.

### Added — filters
- **Region and country filtering**, from a 1.36 MB IP→country table built from
  the five regional internet registries (`tools/build-ip-table.ps1`). 27 MB of
  registry text in, 142,930 merged ranges out, **100% of 3,548 real server
  addresses resolved**. Country → continent is mapped in code, because the
  registries' regions are not continents (RIPE covers Europe *and* the Middle
  East).
- **Country column** in the server list, sortable, blanks last.
- **Game mode toggles** (PVP, PVE, RP, TRADER, AI, NO KOS, KOS, HARDCORE,
  DEATHMATCH, PVP ZONES), level with the tabs. Matched against the server name
  *and* description. **All selected modes must match** — each toggle narrows.
  Word-boundary matching, so "Warp Zone Gaming" is no longer a roleplay server.
- **Player count range slider**, two grips, 0–127. The top means "and above".
- **Game time range slider**, six-hour steps with ticks. Verified: the four bands
  partition the 12,248 clock-publishing servers exactly.
- **Has Mods filter** — several mods at once, servers must run all of them.
  Backed by a persistent mod index (`server-mods.tsv`).
- **Find mod** search in the Mods panel, narrowing one server's list. Matches
  *any* term, unlike Has Mods — a row is one mod and cannot be two things.
- Map filter became a searchable dropdown; **X to clear** on every input.
- The FILTERS button lights up while the panel is open.

### Added — mods
- **Mod lists are collected in the background from startup** and persisted, so
  mod filtering answers instantly instead of starting empty. Measured cost of a
  full pass: 228 ms per server blended, ~5 minutes across the index on 16
  workers, 16 MB down, 0.4 MB up, ~6.8 MB on disk.
- **Mod panel refreshes when downloads finish** — after the launch-time download
  and after a Repair, with both the path cache and the library index dropped
  first.
- `Unpacked` status replaces `Corrupt` for workshop folders with content but no
  `meta.cpp` — extracted mods, not broken ones. 12 of 898 on the dev machine.
  Row tooltips explain every status, and the explanation wraps.
- Mod Manager: resizable detail panel, ESC to close, hand cursors on Repair and
  Remove, local mods excluded from Steam actions.
- Cached workshop previews are named `.jpg`/`.png` by magic number rather than a
  generic `.img`.

### Added — diagnostics
- **`serverdata/`** beside the executable: the full browsed list and everything
  screened out, with reasons. Gitignored — the screened list is a description of
  what the screening looks for.
- Unhandled exceptions on the UI *and* background threads are written to
  `logs\launcher.log` before the process goes down.

### Changed — fake server screening
Rules are deliberately **not** described in the interface any more; the "Fake
server rules" tab was a checklist for the people being screened.

- **255 slots is fake outright.** 272 servers report it; 242 of those also claim
  zero players.
- **127 slots needs a second signal** — it is `0x7F`, "not reported", and 5,604
  servers use it. Any one of: claims to be exactly full at the sentinel
  (`127/127`); every server on that address reports a sentinel; 20+ servers on
  the address. A real host runs a crowd — the dev machine's own host runs 18,
  every one stating a true capacity.
- **Impersonated copies.** A name on 3+ addresses where *this* copy also looks
  fabricated. The tiebreaker matters: the genuine server is one of the copies.
- **Mostly-fake addresses.** 60%+ of 5 or more servers already condemned.
- Result: of 2,363 servers carrying one impersonated network's name, 2,350 are
  hidden and the 13 survivors are all on genuine addresses.
- Stock host names (nitrado, GTXGaming, HostHavoc, gportal, NFOservers) sort to
  the bottom under a notice, and are never queried.

### Fixed
- **Crash: `InvalidOperationException` on a worker thread.** `MatchesRequiredMods`
  enumerated a `HashSet` the UI thread was mutating. An unhandled exception on a
  background thread terminates the process — no dialog, no log. Workers now read
  an immutable snapshot.
- **Crash: virtual `ListView` sub-items.** The "not configured" notice rows filled
  one column of thirteen; a virtual list throws from inside `WndProc` when such a
  row scrolls into view.
- **Crash: ComboBox autocomplete.** Rebuilding `Items` while the shell
  autocomplete COM object is attached faults unmanaged — no exception, nothing
  logged. Dropdowns are now stocked *before* they are clicked, never from their
  own `DropDown` event, and never while open.
- **Servers with players shown as offline.** A2S is UDP and a query is two round
  trips; a single lost packet marked a live server dead. One server 370 ms away
  answered 15 of 16 times. Queries are now retried once.
- **The list jumped while loading.** Arrivals are appended rather than sorted in;
  offline servers sink once the sweep goes quiet, not mid-click.
- **Favourites always sort to the top**, offline or not.
- **Flicker.** Lists are double-buffered, unchanged renders are skipped, and
  renders are throttled while a list is arriving.
- **~400 ms of UI-thread work every 3 seconds** during a mod sweep: an 8.5 MB
  save moved off-thread, the dropdown tally kept incrementally, and re-renders
  gated on an O(1) check.
- Filter panel sizes itself to its contents; `AutoScroll` removed, which was
  eating the first click on every dropdown.
- Settings: Mods tab first, Explorer buttons on both paths, the DayZ `!Workshop`
  junction path shown rather than the numeric Steam one, and the flagged-servers
  search no longer covers the list header.
- Name column widens to the longest visible name.
- Steam AppID passed correctly when launching, so Experimental servers no longer
  reject the ticket.

---

## Before 2026-09-20

Reconstructed from the code; the commit history does not describe it.

- Server browser over `ISteamMatchmakingServers`, with A2S queries for live
  detail (the legacy UDP master protocol is dead).
- Mod list parsing from `A2S_RULES`, including DayZ's chunked, byte-escaped mod
  blob.
- Mod Manager, mod downloading and repair through the Steam Workshop API.
- Favourites, recent servers, LAN and Friends tabs; Official server detection via
  the absence of the `privHive` tag.
- Window and panel sizes remembered between runs.
