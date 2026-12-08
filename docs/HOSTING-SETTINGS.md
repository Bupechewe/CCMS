# Hosting settings

The plan is to serve the web application and the API from one site. The hosting provider is not chosen yet, so
everything below is a setting, not a fixed choice. Set values in `appsettings.json`, in an environment file that
is not committed, or as environment variables (use two underscores for each level, for example
`DataProtection__KeyStore`).

Secrets (database connection string, sign-in signing key, email password) are never committed.

## Settings to decide before going live

### Trusted proxy headers (`ForwardedHeaders`)

Many hosts put a proxy or load balancer in front of the application. The API then sees the proxy's address
instead of the visitor's, so every visitor shares one rate limit and the audit log records the wrong address.

| Setting | Meaning | Default |
|---|---|---|
| `ForwardedHeaders:KnownProxies` | List of proxy IP addresses to trust | empty |
| `ForwardedHeaders:KnownNetworks` | List of proxy networks, such as `10.0.0.0/8` | empty |
| `ForwardedHeaders:ForwardLimit` | How many proxies are in the chain | `1` |

It is off while both lists are empty. Only list addresses that belong to your own proxy: anything listed can
claim any visitor address. Ask the provider which addresses their proxy uses.

### Encryption keys (`DataProtection`)

These keys protect emailed verification and password reset links, paging positions and saved retry results.
If they are lost on redeployment, links already sent stop working.

| Setting | Meaning |
|---|---|
| `DataProtection:KeyStore` | `Folder`, `Database`, or empty for the .NET default location |
| `DataProtection:KeyPath` | The folder, when `KeyStore` is `Folder` |

* `Folder` suits one server with a disk that survives redeployment. Keep the folder outside the deployed files,
  readable only by the application's account.
* `Database` suits hosts with no lasting disk, or more than one server.
* In both cases the keys are stored without extra encryption, so protect the folder or database and its backups.
* Changing from empty to either value makes links and saved results issued before the change unusable, once.
  People can request a new link.
* In production the application logs a warning while this is empty.

### Browser protection headers

The API sends its own security headers. When the web application is served by a separate web server or static
host in front of the same site, that server must send these headers with the web pages, because the policy tag
inside the built page cannot block framing:

```
Content-Security-Policy: default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'self'; form-action 'self'
X-Content-Type-Options: nosniff
X-Frame-Options: DENY
Referrer-Policy: no-referrer
Permissions-Policy: camera=(), microphone=(), geolocation=(), payment=(), usb=()
Strict-Transport-Security: max-age=2592000
```

If the web application is built with a full `VITE_API_BASE_URL` on another address, that address is added to
`connect-src` in the built page; add it to the header too. The API does not serve the web application's files
today; how they are served is decided together with the provider.

`Security:HstsMaxAgeDays` (default 30) sets how long browsers insist on HTTPS. It applies in the production
environment only. Raise it once HTTPS has been stable for a while.

### Email and notification delivery

| Setting | Meaning | Default |
|---|---|---|
| `Email:SmtpHost`, `Email:SmtpPort` | Mail server | none; port `587` |
| `Email:SecurityMode` | `StartTls`, `SslOnConnect`, or empty to choose by port. `None` is for local testing and is refused in production | empty |
| `Email:SmtpUsername`, `Email:SmtpPassword` | Mail account. Keep the password out of Git | none |
| `Email:SenderEmail`, `Email:SenderName` | From address and name | none |
| `Email:VerificationBaseUrl` | Address of the web application, used for links in emails | none |
| `NotificationDelivery:Enabled` | Sends queued notification emails | `false` |
| `NotificationDelivery:MaxAttempts` | Tries before an email is given up (1 to 10) | `5` |

While delivery is off, notification emails are queued. Turning it on sends the whole queue, so check how old it is
first. Account emails (verification, password reset, invitations) are sent at once and do not use this switch.
See `EMAIL-TESTING.md` for local testing.

### Live updates (`LiveUpdates`)

Open pages are told that something changed over a connection to `/api/hubs/live`.

| Setting | Meaning | Default |
|---|---|---|
| `LiveUpdates:SessionCheckSeconds` | How often open connections are checked for a session that has ended | `15` |

* Let the proxy pass WebSocket upgrades for `/api/hubs/live`. Without them the application still works, more slowly.
* A browser cannot add a header to a WebSocket, so the sign-in token is in the `access_token` query value of this
  address. The application's logs never record query strings. Configure the proxy or host so that its access logs
  do not record them either.
* `connect-src 'self'` covers the connection when the web application and API share one site. For an API on another
  address, add both its `https://` and `wss://` forms.
* Connections are tracked in memory, so run one application server. More than one needs a shared SignalR backplane
  and sticky sessions.

## Other settings with defaults

| Setting | Meaning | Default |
|---|---|---|
| `LogFiles:Path` | Log file name; the date is added. Empty turns file logging off | `logs/ccms-.log` |
| `LogFiles:RetainedFileCount` | How many log files are kept | `14` |
| `LogFiles:MaxFileSizeMb` | A larger file starts a new one | `20` |
| `Database:CommandTimeoutSeconds` | Longest a database command may run | `30` |
| `Idempotency:RetentionHours` | How long a retried submission returns the first result (1 to 720) | `24` |
| `Idempotency:CleanupIntervalMinutes` | How often expired retry records are deleted; `0` turns it off | `60` |
| `AttachmentStorage:RootPath` | Private folder for uploaded files, outside the web root | outside the repository |

The log folder must be writable and should be on a disk that survives redeployment.

## Checking a deployment

`GET /api/health` answers `{"status":"Healthy"}` with code 200, or `{"status":"Unhealthy"}` with code 503. It
checks the database, that email settings are present and that the attachment folder is writable. The reason for a
failure is written to the log only. Point an uptime monitor at this address.

When someone reports an error, ask for the "Reference" shown on the screen and search the logs for it.

## Upgrading the database

Back up the database, then apply the migrations before starting the new version.

* The foundations release adds three tables: encryption keys, retry records and sign-in audit records.
* The notifications release lets a notification preference belong to an account with no organization.
