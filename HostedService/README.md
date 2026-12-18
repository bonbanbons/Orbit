# Orbit hosted sign-in

The Windows release starts sign-in at https://orbit-osu-connect.kind-owl-1483.chatgpt.site/start. The desktop app generates a state and a secret verifier, then sends the state and a hash of the verifier to the service. The browser goes to osu! for the public and identify scopes. The registered callback for this worker is `https://orbit-osu-connect.kind-owl-1483.chatgpt.site/osu/return`.

The service returns a short-lived ticket to the running app on the same PC. The desktop client exchanges the ticket with its verifier over HTTPS. Each ticket expires in 60 seconds and is consumed once. The service signs the refresh token returned to the desktop and validates the signature before renewing it. The desktop keeps saved tokens under Windows user protection. Requests for profile data, scores and replays go directly to osu!.

## Verification

The worker sends form-encoded token requests with manual redirect handling. It rejects redirects before credentials can be forwarded. The service counts failed exchanges by category in `orbit_limits` for ten minutes, with cleanup on later requests. These counters contain no code, token, player name or response body.

Use Node 24 from this directory and run `node scripts/check.mjs`. It uses in-memory SQLite and a simulated osu! token endpoint. It tests initial registration, encrypted credential storage, browser cookie binding, incorrect state, verifier matching, expired and reused tickets, and refresh. No credentials or account are needed. The public `GET /health` reports whether a registration has been stored. Complete a real sign-in to verify the registration with osu!.

## Deploying an independent instance

These steps apply only to a publisher operating a separate service.

1. Use an HTTPS origin controlled by the publisher and set ORIGIN in worker/index.js. Register the origin plus `/osu/return` exactly in [osu! account settings](https://osu.ppy.sh/home/account/edit#oauth). Review the [osu! API terms](https://osu.ppy.sh/docs/index.html#terms-of-use).
2. Apply drizzle/0000_orbit.sql to a D1 database and bind it as DB. For a Sites build, supply your project's private .openai/hosting.json with the project ID and the DB binding. Run `node scripts/build.mjs` and `node scripts/validate-artifact.mjs` before deploying. The worker uses Web Crypto and ES modules.
3. Generate two independent 32-byte random values using a cryptographic random generator. Set ORBIT_KEY to the hex encoding of the first in the host's secret store. Set PUBLISHER_DIGEST to the uppercase hexadecimal SHA-256 digest of the second value's raw bytes. Protect the second value as a one-time activation key.
4. From a private publisher tool, send an HTTPS POST to `/activate` with X-Orbit-Activation set to the uppercase hex encoding of that second value and form-encoded client_id and client_secret. Do not put secrets in command lines, URLs, build logs or shared files. This endpoint accepts only the first activation. Keep a secure backup of credentials. Rotation needs a planned database and secret update.
5. Build the desktop client with `./Build.ps1 -LoginService https://your-service.example` from the parent directory, substituting your real origin. Test the full flow with a consenting account.

The database holds encrypted app credentials and temporary encrypted grants. It also holds short-lived rate counters keyed by a hash. Expired records are pruned on subsequent traffic. Restrict access to the database, hosting environment and request logs. Keep query strings, tokens and request bodies out of logs. Changing ORBIT_KEY invalidates active flows and refresh signatures and requires replacing the encrypted application registration.
