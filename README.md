# Sentinel Duo

## Together Planner · 0.4.0.0

Update both players before using the new switches. Older clients reject unknown fields. Select one live friend in **Together**, open **Together Planner** or use `/sduo planner`. Scroll to the sharing controls. Each category starts off and applies only to that friendship. Permissions for snapshots, collection ownership and live fields are unchanged. Turning off a grant replaces the live update. Other players may already have seen it.

Choose how many minutes you have. Check activity preferences in Activities. Both players can propose a session, explicitly answer, indicate readiness or log their own timed sessions. Answers expire with the invitation after 15 minutes. No remote action can send input, start a timer, queue anyone or accept a party invitation. Estimates use the median of up to eight recent timers or suggested starter lengths. A checklist tick is a personal report. Shared milestones mean both people recorded the same category. They cannot prove both were in the same duty.

- Select objectives through the wishlist. Each type of target has its own permission, independent from sharing ownership. Achievement sharing includes up to 24 Goals roadmap IDs if that provider allows it. Up to 48 selected targets are sent. Fish countdowns cover the eight local forecasts for the next week.
- Farms can contribute current duty, token counts and target information after both local approvals. Session history sharing includes the latest 12 timed activities and dates. Best times and milestones have separate controls. The local list retains 80 timers.
- Both friends must allow Hub suggestions and live Hub availability to offer an activity to Hub. Scheduler receives only accepted activity reminders with both Scheduler grants. An expired or disconnected planner supplies no recommendations. Hub privacy mode masks the view and pauses sharing. No screenshot or report is sent.
- Test both directions, denial, reconnect, withdrawing a category, cadence within a duty and optional companion unloading on separate clients. Automated checks cover serialization, filters, consent, estimates, loopback and rendering.


Connect with friends, compare progress and plan activities together. Live sharing is optional and works independently of Hub. Each friendship starts with all gameplay fields off. You can also exchange encrypted snapshots without connecting to a relay.

## Install and open

In Dalamud Settings → Experimental → Custom Plugin Repositories, add [the Sentinel catalog](https://raw.githubusercontent.com/MarshalTitan/Sentinel/main/repo.json). Open `/xlplugins` and install **Sentinel Duo**. Use `/sduo` to open, close or restore it.

| Command | View |
| --- | --- |
| `/sduo together` | Select a friend and compare readiness and progress |
| `/sduo add` | Create or accept a one-time invitation |
| `/sduo friends` | Manage friends, availability and permissions |
| `/sduo party` | Open the selected friend's local party association and live permissions |
| `/sduo collections` | Find shared gaps, record relics and manage wishlists |
| `/sduo activities` | Select interests and log runs |
| `/sduo history` | Review recent activity or undo the latest run |
| `/sduo share` | Manage manual snapshots, keys and local notifications |

**Appearance** offers Modern 3 Obsidian and Modern 2, plus text sizing. Window position, size, opacity and minimized state persist. Use the header to minimize or restore.

## Add a friend

1. Sign in on the character you want to use. Open `/sduo` and select **Add friend**. Leave the prefilled Sentinel relay address (`wss://sentinel-duo.onrender.com/v1`) in place, or use a [private relay](relay/README.md) you trust. The hosted service may need a minute to wake after inactivity. The copied invite includes that address. Pasting it fills in the address for review and makes no network connection. Verify the address with your friend before accepting.
2. Choose a local nickname for your friend. Your friend can choose a different nickname for you. Neither name is transmitted. After pairing, each friend can see when you are online.
3. One player chooses **Create invite** and sends the copied code through a trusted private channel. The other selects **Enter invite code**, pastes the code and chooses **Accept invite**. Both players must stay signed in and connected. The code expires in ten minutes and works for one connection. Keep it private and clear clipboard history on both devices.
4. Confirm that the right person connected. Anyone with the code can accept first. Each of you opens **Friends**, selects the other person and chooses fields independently. Try job and level first. A dash or Unknown can mean withheld, unavailable or not yet observed.
5. Under **Together**, click a friend to use their shared readings on the dashboard, in **Collections** and in **Activities**. Select **Permissions** to change settings for that friend. Select **Friends → Snapshot view** to return to the saved manual partner. Accepting a manual snapshot also switches to that view.

Up to 16 friendships are saved per character. A successful connection resumes after relogging, plugin reloads and network interruptions. Both players must be online together to receive live changes. Old readings are marked as last known when the peer goes offline. Sharing continues during PvP. At a zone transition, Duo withdraws location and other readings and sends a loading indication to friends with that permission. It samples again on arrival, including while the window is minimized or closed. **Synced** shows how old the last accepted update is. When a peer is offline or stale, the previous reading is marked **Last known**. A transport heartbeat alone does not make cached data current.

If a saved friend keeps switching between **Offline** and **Reconnecting** when you share collections, update Duo on both computers to **0.2.0.1** or newer. Keep the friend and existing permissions. Choose **Available** on both sides, open `/sduo together` and check that **Last known** changes to **Synced**. With job sharing enabled, change jobs to check the other view. **Disconnect** removes your saved friendship.

### Per-friend controls

| Setting | Effect |
| --- | --- |
| **Available** | Show availability and send only your selected fields. |
| **Busy** | Keep sharing the selected fields and suppress the Ready signal. |
| **Unavailable** | Remain connected and send a status-only replacement. Withdraw earlier fields on the next successful delivery. |
| **Offline** | Close this connection and keep your friendship. The other person can still see last-known information. Choose Available to reconnect. |
| **Disconnect → Remove friend** | Stop this connection and delete its credential, permissions and cache. A connected peer receives a removal request. An offline peer may need to remove their copy. Pair again with a fresh code. |

Ready is a separate, temporary signal set on your own dashboard card. Enable **Ready status** for each recipient. The manual snapshot permissions remain separate. Wishlist IDs can reveal an interest in a collection even if you keep its completion history private. Gil and MGP each have their own switch. Weekly tomestones show the amount earned and the current cap.

**Optional totals** require a second permission in the source plugin. In Goals, choose **Tracking → Share totals with Duo** to supply tracked, completed and pinned counts. In Reset, choose **Customize → Share counts with Duo** for daily and weekly counts. Enable the corresponding switch for each friend in Duo. Task names and private notes stay local. A disabled or unavailable provider leaves that field empty.

### Live activity and party invitations in 0.3.0.1

Update both players before enabling the new fields. Earlier Duo versions deliberately reject unrecognized message fields. If one partner needs to stay on an older release, leave the new switches off for that friendship. Existing connections, basic permissions and offline snapshots remain separate.

- Under **Friends**, select a person and click **Party & live**. Each switch applies to this friend. HP, MP, CP, GP, death, combat, party size, queue time, content and PvP each use local readings. **Duty** reveals the duty name even if zone sharing is off. A location can also reveal the duty. **Job**, **Location**, **Activity**, gear and food remain under **Basic fields**. No opponent, party member or combat target is transmitted.
- Duty titles and content types resolve on the receiving client from game data. Duty and queue times start at the first observation if Duo missed the start. The duty state and completion event determine progress, with no guessed percentage. Some instances have only a territory name. HP and party size can reveal life status or solo play even when the separate field is off.
- For a single achievement, enter its row ID, check the title, choose **Use this achievement** and enable **Selected achievement**. To share a measured counter too, enable **Share counter** for that goal in Sentinel Goals. Enter 0 to clear. **Active plugin and progress** uses the first active supported Sentinel workflow. **Workflow time remaining** uses only reported estimates. No workflow labels or custom notes go over the connection.
- Both friends must turn on **Hub availability and activity** before the selected live friend's availability and shared activity category can be read through local summary IPC. Disable either side to revoke. The Hub invite shortcut opens Duo. It cannot send a party invite.
- Enable any local notification under **Party & live**. Your friend must share the corresponding category. A workflow notification requires a matching completion signal or a confirmed final count, a duty clear requires the game's completion signal and returning online does not replay old completion notifications.

#### Party

Save your in-game friend's character and home world in **First Last@HomeWorld** format under **Party & live**. This is a local association, protected with Windows user encryption and separate for each character and friend. Clear the field and click **Remove** to forget it. Check the association before sending. If the client has no friend data yet, load the in-game friend list once.

On **Together**, choose **Invite to Party** on that friend's card. Duo checks the party, availability, leadership, zone, combat, queue and invitation cooldown, then looks up the local friend and asks the game for a normal or cross-world invitation. **Invitation sent** means the native client submitted the request. The game can still decline. To ask instead, both players enable **Party invite requests** and one chooses **Request Party Invite**. This sends only a short-lived request signal. Your friend must click **Invite to Party**. No automatic acceptance or invitations.

### Sentinel Atlas

Update both players to Duo **0.2.0.2** or newer before turning this on. Prior releases reject updates containing the Atlas permission. Leave the switch off for friends using those releases.

1. Both players open `/sduo friends`, select the other player and enable the collection groups they want to compare.
2. Each player enables **Atlas · Mutual gaps** for this friendship. This permission defaults off. Both players must be online and sharing as Available or Busy.
3. Open **Together** in Sentinel Atlas and enable Duo for your character. Wait for both collection scans to finish. If results stay empty, check your system clocks and confirm both players enabled the same groups. Load the in-game achievements list to confirm missing achievements.

The switch allows local Dalamud plugins to read the selected friend's mutual gaps. It sends the collection scan time to the friend along with the existing approved fields. Turning off the switch stops local reads immediately and withdraws permission from the peer on the next successful update. Selecting **Snapshot view** also stops local reads.

The read-only, no-argument `Sentinel.SentinelDuo.SharedMissing.v1` IPC returns an empty string when unavailable or a JSON object mapping jointly observed categories to unsigned row IDs. The supported keys are `Mounts`, `Minions` (Companion), `Achievements`, `Spells` (AozAction), `Fishing` and `BigFish` (Item), and `Sightseeing` (Adventure). An empty array means no confirmed mutual gaps among compared rows. Results exclude names, credentials, currency, raw ownership lists, manual entries, unknowns, disconnected or restored readings, and scans over three minutes old. Atlas displays the subset it can place in its own catalogue.

### Privacy and operation

Duo uses a separate credential for every friendship and an end-to-end TLS session inside the secure relay WebSocket. Windows user data protection encrypts credentials and cached live updates locally with character and friendship context. Protect the Windows account, configuration and backups. Losing access to that Windows profile can require a fresh invite. No account ID, character ID, character name, FC information, local nickname, invitation secret or custom text is included in live game updates. There is no player directory. The relay can observe IP addresses, timing and traffic sizes. A recipient can retain previously seen information. Removing a friend cannot erase someone else's copies or old backups.

The plugin sends replacements on change, transmits differences between updates and resends the allowed fields on reconnect. Network I/O and packet processing run outside the game thread. Game readings are sampled while needed, including when the window is closed. Collection work is spread over frames and refreshes after an unlock, on request or after two minutes. The food timer updates in displayed minutes. See [relay setup, operating costs and security](relay/README.md).

## Manual snapshot exchange

1. Each player signs in, opens **Together** and clicks **Set status** to cycle through Available, Ready, Busy and unset. Presence expires after 15 minutes. Select shared interests in **Activities**.
2. Open **Snapshots** and agree on what to exchange. Each player independently enables readings and progression groups. Availability, Interests and Wishlist have separate permissions. A wishlist may reveal item IDs in otherwise private groups.
3. Only one player uses **Create & copy key**. If you already have a key, use **Copy key**. Share that secret through a trusted private channel, separately from snapshots. The second player copies that text and chooses **Paste key**. If you each made a key, the recipient can now choose **Paste key** while their own key is active. Check the proposed fingerprint with the sender before choosing **Use partner key**. **Keep my key** cancels the change. Compare the two displayed fingerprints. Never post a key in public chat, an issue or a screenshot. Clear clipboard contents and any clipboard history on both devices.
4. For a quick first exchange, enable just **Job and level** on both sides. If you select a progression category, wait for **Collections** to finish reading. Use **Preview export**, check the fields and counts, then **Copy snapshot**. Send the encrypted text privately. The recipient copies it, chooses **Preview import**, reviews the scope and selects **Accept and save**. Repeat in reverse. Both players can use the same session key.
5. Exchange another snapshot after a change. Each accepted snapshot replaces the previous one, so omitted categories return to unknown. The same sender must supply a newer timestamp. Check device clocks if a legitimate exchange fails.

Manual snapshots require no network connection. Duo does not send chat or continuously read the clipboard. Only your local invite button can send a party invitation. Live friendship grants work independently of the manual export selection. A third party with the key can read and create messages. Verify the intended partner outside the plugin.

**Forget key** clears Duo's in-memory secret and pending previews. Logout and unload clear them too. For a later session, create and exchange a fresh key. **Forget snapshot → Forget partner** deletes the saved partner snapshot, rotates your anonymous sender ID and resets outgoing permissions and the optional summary. It preserves your own lists and history. Ask your partner to disconnect too. Neither player can remotely erase saved copies or clipboard history.

## Data and limits

- Local settings use separate profiles keyed by a truncated hash of the local character's content ID. The content ID and hash stay out of snapshots. Accepted partner snapshots are saved in the local Dalamud configuration **in plaintext**. Protect backups and the configuration directory. Session keys are never written there.
- The exchange format carries a random sender ID, timestamps, selected numeric readings, signed collection keys, optional wish IDs and optional activity codes. No character names, player-entered text, raw inventory, private favorites, run history or credentials are exported. Job and place names are resolved locally.
- Snapshots use AES-256-GCM with a random nonce. Duo authenticates before decompressing and limits envelope size, expanded size, JSON depth, fields and counts. One sender is accepted per local profile until disconnect. The import path rejects self, malformed, duplicate, superseded, over-30-day-old and more-than-one-minute-future snapshots. Accepted snapshots can remain saved longer. Stale availability never qualifies for farming now.
- The dashboard reads local job, level, world, zone, activity conditions, lowest repairable gear condition, Well Fed time, free main-bag slots and weekly capped tomestones. Exploring is the fallback when no tracked activity flag applies. Times are local. Partner timers show values at capture. They do not tick down as if the partner were connected.
- Readiness refreshes about once per second while a page is visible or a live friend has permission. Collection scanning spreads across frames with a 64-row budget and a time check between rows. It repeats every two minutes while visible or sharing a collection, or on **Refresh**. An interrupted scan retains the last complete reading.
- The collection list uses local game sheets and unlock state for mounts, minions, achievements, fashion accessories, Blue Mage spells, rod fishing, Big Fish and sightseeing. Open the game Achievements window before refreshing to resolve incomplete records. Fishing uses in-log FishParameter rows and the client's achievement-credit flag for Big Fish. Spearfishing is outside this version. Relics are manual, one finished weapon per series. Click your relic status to cycle missing, owned and unknown.
- A dash means unknown. Filter by ownership on both sides, group opportunities, availability, favorites or wishlists. A gold dot marks a partner wish. Stars remain local. Each wishlist holds up to 500 entries.
- Recommendations rank mutual interests, missing targets and wishes. Group routes cover selected Extreme mounts, spells, fishing and sightseeing. **Available to farm now** requires both ready, both interested and both missing a mapped Extreme mount or a supported fish in its forecast window. Check actual access, party size, unlocks, prerequisites, bait and travel before starting. No duty, weather or loot outcome is guaranteed.
- The eight fish forecasts cover Lancetfish, Iron Oxydoras, Gharlichthys, Cinder Surprise, Purse of Riches, Sidereal Whale, Skyfrond and Triple Threat. Source data comes from [FFXIV Fish Tracker](https://ff14fish.carbuncleplushy.com/) under the [included license](LICENSE-FishTracker.txt). Extreme sources come from [FFXIV Collect](https://ffxivcollect.com/) via Sentinel Hub's checked-in acquisition data. No live lookups are required.
- Activity counters are manual. History retains the latest 100 entries, with seven-day bars derived from those entries. Lifetime counters survive history truncation. Ready notifications occur on accepting a newly ready snapshot. Wishlist notifications compare known missing and newly owned records during refresh, manual relic entry or partner import. Enable both under **Snapshots → On this device**.
- The optional Hub summary is private by default. Live friend and snapshot permissions are independent. If enabled, any local plugin can query `Sentinel.SentinelDuo.Summary.v1` for the partner availability and suggested activity category. It excludes names, item IDs, location and keys.

## Build and test

Use .NET 10 and Dalamud API 15 development libraries. Supply the pinned SentinelCore and UI NuGet packages in the local `.packages` source, then run `dotnet run --project tests/Tests.csproj -c Release`. The console suite covers filtering, intent, timing, authenticated exchange, malformed data, limits, replay rejection, profile persistence and fresh/stale status. The anonymous screenshot fixture lives in the tests project only. Run `dotnet run --project relay/tests/Loopback.csproj -c Release` for a local transport test with multiple simultaneous friendships, reconnection, revocation and invite checks.

### In-game checks

- Connect two players, grant one field and compare both views. Withdraw the field and confirm it disappears. Verify that Busy still shares and Unavailable withdraws your readings. Go Offline, return to Available, change zones and sign in again.
- Connect a second friend with different permissions and verify that neither receives the other's readings. Switch characters, return, disable each optional provider and test a relay restart. Remove the first friend and verify everyone else stays connected.
- With two current clients, enable distinct permission sets, queue, enter PvP, switch territories with Duo closed and compare the location and age after loading. Confirm no other players appear. Test a normal and cross-world invite, already joined, party full, non-leader, duplicate click, request expiration, missing friend data and switching characters. Verify a withdrawn permission disappears and Hub's summary is private on either opt-out.
- Check the legacy snapshot workflow separately.

- Compare job, zone, gear, food, bag space and weekly totals against the game. Change job and zone, then check again.
- Export only job and mounts. Confirm every withheld field remains unknown. Try the wrong key, replay the accepted packet, then replace it with a narrower snapshot.
- Mark the same wishlist target and interests. Exchange ready snapshots, check the recommendation and allow readiness to expire. Compare all filters with known owned and missing entries.
- Record a relic, refresh after a verified unlock, check alerts, log and undo a run, then reload and change characters. Check separation of profiles and removal of the session key.
- Test Hub with the summary disabled and enabled. Disconnect and verify that the partner vanishes. Check both themes, window scaling and restore with Hub unloaded.

## Display preferences · 0.4.0.1

Hub can back up and preview the local built-in theme, opacity, text size, compact navigation and reduced motion. A restore only applies these five preferences. Hub overrides still take precedence. Sharing options, identity, credentials, personal data and history stay outside these exports.

Per-friend checklist marks now survive a reconnect. The generic Daily check clears at 15:00 UTC and the Weekly check at 08:00 UTC on Tuesday. Individual special deadlines may differ. Invitations and readiness remain temporary.
