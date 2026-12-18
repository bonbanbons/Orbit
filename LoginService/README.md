# Alternative self-hosted .NET sign-in service

The Windows release uses the [hosted worker](../HostedService/README.md). This directory is for operators choosing a separate ASP.NET installation. The two services have different callback paths.

This optional .NET 10 service lets a publisher register one osu! OAuth application for all users of their Windows build. Players click **Connect**, authorize Orbit on osu.ppy.sh, and return to the local app. They never need to register an application or enter a password in Orbit.

The included service is source code. It needs a publisher-controlled HTTPS host and an osu! OAuth registration before hosted sign-in can work. Local analysis and training work offline.

## Configure a public build

1. Choose a dedicated HTTPS origin. Replace `https://login.example.org` below with that origin everywhere.
2. Register an [osu! OAuth application](https://osu.ppy.sh/home/account/edit#oauth) under your publisher account. Use the exact callback `https://login.example.org/callback`. The requested scopes are `public` and `identify`. Review the [API terms](https://osu.ppy.sh/docs/index.html#terms-of-use), expected traffic and privacy disclosures before releasing a public build.
3. From the Orbit source directory run `dotnet publish LoginService/LoginService.csproj -c Release -o publish/login`. Copy that folder to a host with the .NET 10 ASP.NET Core runtime. Use a dedicated service user. Set production environment variables using the host's secret manager.

| Variable | Value |
| --- | --- |
| `ORBIT_PUBLIC_URL` | `https://login.example.org`, with no path or query |
| `OSU_CLIENT_ID` | Numeric client ID issued by osu! |
| `OSU_CLIENT_SECRET` | OAuth secret from osu!, stored only in the service environment |
| `ASPNETCORE_ENVIRONMENT` | `Production` |
| `ASPNETCORE_URLS` | `http://127.0.0.1:5080` behind a same-host TLS reverse proxy |

4. Run `dotnet LoginService.dll` in the published folder under a process supervisor. Use one instance. Pending logins and single-use tickets live in process memory. A restart cancels pending logins. Existing device sessions can refresh after a restart if the origin and secret stay the same.
5. Route the HTTPS origin to the service. Serve only the configured host. Disable caching, request logging, body capture, error traces and query-string collection at the proxy, hosting platform and any monitoring layers. The OAuth redirect contains a temporary authorization code. Apply per-client throttling at the edge. A minimal Caddy site with access logs disabled by default looks like this.

   ```caddy
   login.example.org {
       reverse_proxy 127.0.0.1:5080
   }
   ```

6. Add `-p:OrbitLoginService=https://login.example.org` to the **tracker** publish command in the Orbit build process. Preserve the library reader and all other normal build flags. This embeds only the service origin. Never distribute the publisher's OAuth secret in an executable, configuration file or desktop environment variable. An absent or invalid origin disables the hosted button.

The service requires a dedicated origin with `GET /start`, `GET /callback`, `POST /exchange` and `POST /refresh`. Keep the desktop callback fixed at `http://127.0.0.1:39127/oauth/callback`. Register the HTTPS service callback on osu! instead of the desktop address.

## Trust and verification

- The desktop sends a random state and a SHA-256 challenge to the browser. An independent state and a secure, HTTP-only cookie bind the osu! callback to the browser for eight minutes.
- The callback redirects to the fixed desktop URL with a one-time ticket valid for 60 seconds. Redeeming a ticket requires the device's original random verifier over HTTPS. The upstream OAuth code, access token and refresh token stay out of the loopback URL in hosted mode.
- The publisher must be trusted with token exchanges. The service processes OAuth codes and tokens transiently. It signs refresh credentials so it can reject arbitrary refresh attempts before contacting osu! It runs without a database, telemetry or application request logs. It limits total requests and exchanges per minute. Secret rotation requires users to reconnect.
- The Windows app encrypts credentials using current-user DPAPI. It contacts osu! directly for profile, score, search, map and replay requests. These requests do not pass through the sign-in service. Disconnect removes the local grant and attempts to revoke the access token. A player can also revoke access from the osu! account page.
- Before release, verify on a clean Windows account that authorization redirects back to the app, recent scores sync, restarting retains the grant, and disconnect removes it. Check that denied authorization, an expired ticket and retrying a used callback fail safely. Check proxy logs for accidental sensitive information with mock data before using real credentials.

See the [official authorization code and refresh flow](https://osu.ppy.sh/docs/index.html#authorization-code-grant) for the upstream protocol.
