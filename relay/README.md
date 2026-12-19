# Sentinel Duo live relay

The relay pairs two outgoing secure WebSockets. It needs one running instance and no database. It has no player directory, registration, payment API, account tokens, history or store-and-forward queue. A suspended or restarted server loses its active sockets. Saved friendships live in Duo on each computer. Reconnecting uses those credentials automatically.

## Set up a private instance

1. Use a host you trust that supports HTTPS and WebSocket upgrades on a stable hostname. Both players must be able to reach it. A private network with a trusted TLS certificate also works. You only need one host for a group.
2. With Docker installed, run these commands in the `relay` directory.

   ```sh
   docker build -t sentinel-duo-relay .
   docker run --restart unless-stopped -d --name sentinel-duo-relay -p 127.0.0.1:8080:8080 sentinel-duo-relay
   ```

3. Terminate HTTPS at a trusted reverse proxy. Forward `/v1` with WebSocket upgrades and the `duo.v2` subprotocol. Allow long-lived connections and at least 90 seconds of idle time. Keep the unencrypted upstream listener on loopback or a private network. Avoid logging request bodies, headers, room tags or frames. Add upstream access controls or IP rate limiting if hosting publicly. For a managed Docker service, set the root directory to `relay`, use its Dockerfile and configure one instance. The process listens on `PORT` or 8080.
4. A GET to `https://your-host/health` should return `duo.v2`. This checks HTTP reachability. Verify a real two-person connection separately. The client only accepts a trusted `wss://your-host/v1` address without a username, password, query, fragment or trailing slash.
5. Have both players use the same relay on **Add Friend**. One creates and privately shares a code. The other pastes the code, checks the relay address it fills in and accepts the invitation while the inviter is online. Each player chooses a nickname locally and enables the desired categories. No game data categories are selected by default. The address is saved separately per friend. Keep the same hostname when moving the service. Changing the hostname requires a new invite.

There is no software subscription. Self-hosting uses the machine, network and DNS you provide. A hosting provider may charge for uptime, outbound traffic or a domain and may sleep or throttle a free instance. The relay never initiates game actions. A wake-up or outage can delay pairing. The clipboard snapshot exchange works independently.

## Security and availability

- One ten-minute invitation carries a random 256-bit secret, an expiry and the inviter's P-256 public key pin. Treat it like a password. Whoever accepts it first can pair. Verify the recipient over a private channel before enabling data. Clear clipboard history after use.
- The outer TLS connection checks the relay's certificate. Each pair also uses a separate end-to-end TLS 1.2 or 1.3 session through that connection. The guest verifies the pinned host key, then proves possession of the invite inside that tunnel. The inviter issues a new random 256-bit secret and consumes the code on acceptance. On reconnect both sides reauthenticate with that friendship's credentials. The relay sees a pseudonymous rendezvous tag derived from the shared secret. Knowing the tag gives no access to the TLS session.
- The service and its network provider can observe IP addresses, connection roles, timing and traffic sizes and can block connections. They do not need access to shared game data. There is no offline message history. Public access to a self-hosted relay can consume capacity, so keep the upstream private and control access at the proxy. The built-in service limits connection attempts, upgraded connections, bytes per tunnel and frame counts. Multiple instances without routing by room cannot pair reliably.
- Credentials and cached **live** readings use Windows current-user data protection scoped to the character. Schannel can use temporary Windows key storage. Windows logon access, backups and other plugins running as the same user are within the trust boundary. A move to a new Windows profile or loss of keys may require pairing again. Legacy accepted clipboard snapshots follow their existing storage rules.
- An authenticated link sends only the newest permitted document, with changed byte ranges sent incrementally. Every reconnect starts with a complete replacement. Fields removed from the selection disappear from the next replacement. Interactive status updates arrive while both players are connected. An interruption, logout or explicit offline mode leaves only last-known data. Previously seen or copied information cannot be revoked remotely.
- Disconnect removes the local entry, clears its secret and stops future sharing. If a peer is online Duo also sends an authenticated disconnect signal. A peer who was offline at disconnect may still see their saved copy and should remove it locally. Pairing again requires a new code. Neither player should restore obsolete backups of revoked relationships.
- Never send a friend code, credential blob, raw config, diagnostic packet or private gameplay data to the relay operator. Use `/health`, a generic status and the client version for troubleshooting. The supplied service disables application logging.

## Run the transport tests

From the plugin repository root with .NET 10 installed run `dotnet run --project relay/tests/Loopback.csproj -c Release`. The test hosts a loopback-only TLS endpoint and exercises simultaneous friendships, host pinning, consumption, deltas, independent permissions, reload, network interruption, reconnection and revocation. Windows runs use real DPAPI. A separate test build on non-Windows systems uses a transient substitute. Neither the relay nor its test harness is included in the Dalamud installer.

To test your own deployed relay, append `-- --relay wss://your-host/v1` to the command. This opt-in check runs two synthetic clients against that endpoint and checks pairing, simultaneous maximum-size transfers, incremental updates, permission replacement, full resync after reconnection and revocation. It does not read or transmit any FFXIV profile.
