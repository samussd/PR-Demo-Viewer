# Live rounds

How PR Demo Viewer watches a round while it is played. Players only need the read-me's "Live rounds"
section; this is for people and agents who change the code or run their own relay.

## The chain

```
game server --writes--> .bf2demo --uploader--> relay --HTTP GET--> app --file--> engine
```

- **The game server and the relay** are not part of this repository. [PR Live](https://github.com/samussd/PR-Live)
  is an example of both, an uploader for the game server and a relay. Its PROTOCOL.md documents the whole
  protocol, including how servers send.
- **The app** (`app/src/Live.cs`, `app/src/MainWindow.Live.cs`, `app/src/PasswordWindow.cs`) lists the relay's
  rounds and receives one into `<data>/live/<server>/<round>.bf2demo`. It keeps that file open for writing
  while it receives.
- **The engine** plays the growing file with `OPENBF2_DEMO_LIVE=1`, and treats the demo as live while another
  program has the file open for writing. See "Rounds on the air" in [demo-viewer.md](demo-viewer.md).

## What the app asks a relay

The player types the address. A name gets `https://`, an IP address or `localhost` gets `http://`, and a
path prefix is kept. Every request is a `GET` with `User-Agent: PR-Demo-Viewer`.

| Request | When | Answer |
| --- | --- | --- |
| `v1/live` | Connect, then every 5 s while the tab is open or a round is followed, once a minute otherwise | `{"lives": [round, ...]}` |
| `v1/live/{server}/{round}` | before each stream connection | one round |
| `v1/live/{server}/{round}/stream?from=N` | to receive | the demo's own bytes from byte N, as they come |

**A round's fields:**
- Needed: `id`, `server`, `round`, `map`, `size` (the bytes a viewer may have now), and `finished` (over,
  and all of it available).
- Shown: `serverName`, `started` (Unix seconds), `elapsedSec`, `viewers`, `delaySec` and `locked`.
- Unknown fields are ignored.

**The stream:** headers come within 30 s, then bytes or the end within 75 s. When the stream ends, the app
asks for the round again:
- `finished` and all `size` bytes received: the round is complete.
- Otherwise: the app streams again from what it has.
- A `size` smaller than what the app has: a new round with the same name, received from 0.

**Following:** when a round is complete and "Follow the next round" is on, the app takes a round of the same
`server`, on the air, that started no earlier and whose map is installed.

| Answer | The app |
| --- | --- |
| 404 | the round is gone; receiving stops |
| 401 | the password is missing or wrong; it asks for it |
| 429, 503 | refused; it stops and does not retry |
| anything else, or nothing | unreachable; it retries every 3 s |

**Password:** for a round with `"locked": true`, the app sends `X-PRLive-Password` with the base64 of the
password's UTF-8 bytes. It goes with the round and stream requests, never with the list. Only the relay
checks it.

## Rules the app keeps

- **Nothing of a live round stays.** The file goes when the player stops, picks another round or closes the
  viewer, and each start empties `<data>/live`. Received rounds never show in the tab Demos.
- **What is listed:** only rounds on the air.
- **Addresses:** there is no default relay address; the app remembers the addresses that answered.
- **Limits:** limits on viewers are the relay's. The app shows none and only reports a refusal.
- **Passwords:** kept in memory, per relay and server, until the program closes.
