# Release checklist

What is left for the owner before CCMS goes live. Work from top to bottom. Setting names use `:`; as environment variables write two underscores instead (`Jwt__SigningKey`). Never put real values in Git.

## 1. Choose the server and provider

- [ ] **Pick where it runs.** It needs .NET 11, SQL Server, a disk that survives redeployment for attachments, keys and logs, HTTPS, and a web server or proxy that serves the web application and forwards `/api` on the same site.
  Done: provider, server size and domain are written down.
- [ ] **Check database limits and cost.** SQL Server Express is free but limits database size, memory and processors, and has no job scheduler. Read the current limits for the version you will install and compare them with the expected number of complaints. Attachments are files, not database rows.
  Done: the edition is chosen and its limits and licence cost are written down.
- [ ] **Check software licences.** PDF export uses QuestPDF under its Community licence. A government agency (other than an academic institution) or a publicly traded company is **not** eligible without a paid licence, whatever its revenue. See [export licences](EXPORT-LICENCES.md).
  Done: eligibility is confirmed in writing for whoever will run the system, or a licence is bought, or PDF export is removed.

## 2. Production settings (from outside Git)

- [ ] Set `ASPNETCORE_ENVIRONMENT` to `Production`. Do not copy `appsettings.Development.json` to the server.
  Done: `/swagger` returns "not found".

| Setting | What it controls |
|---|---|
| `ConnectionStrings:ComplaintDatabase` | The database. Use `Encrypt=True` and a login that is not `sa` or a server administrator |
| `Jwt:SigningKey` | Signs sign-in tokens. New random value, Base64, at least 32 bytes |
| `Jwt:Issuer`, `Jwt:Audience` | Names written into tokens |
| `Security:CodeHashKey` | Hashes emailed codes, backup codes and refresh tokens. Separate random value, Base64, at least 32 bytes. The application does not start without it |
| `PlatformAdmin:Email`, `PlatformAdmin:FullName`, `PlatformAdmin:Password` | The first platform administrator, created only when there is none. The address must not belong to an existing account |
| `DataProtection:KeyStore`, `DataProtection:KeyPath` | Where encryption keys are kept: `Folder` with a path outside the deployed files, or `Database` |
| `AttachmentStorage:RootPath` | Private folder for uploaded files, outside the web root |
| `LogFiles:Path` | Log files; the folder must be writable and persistent |
| `Email:SmtpHost`, `Email:SmtpPort`, `Email:SecurityMode` | Mail server and encryption (`StartTls` or `SslOnConnect`) |
| `Email:SmtpUsername`, `Email:SmtpPassword` | Mail account |
| `Email:SenderEmail`, `Email:SenderName` | Who emails come from |
| `Email:VerificationBaseUrl` | Public address of the web application, used for every link in emails |
| `AllowedHosts` | The domain names the API answers to. Set your domain instead of `*` |
| `Cors:AllowedOrigins` | Web addresses allowed to call the API. Not needed when both are on one site; otherwise HTTPS origins only |
| `ForwardedHeaders:KnownProxies`, `ForwardedHeaders:KnownNetworks`, `ForwardedHeaders:ForwardLimit` | Trusted proxy, so that limits and audit records see the visitor's address. Ask the provider |
| `VITE_API_BASE_URL` (when building the web application) | Leave unset when the API is on the same site |
| `VITE_DEFAULT_TIME_ZONE` (when building) | Time zone shown on screens; Africa/Lusaka if unset |

More detail: [hosting settings](HOSTING-SETTINGS.md).
Done: the application starts, `GET /api/health` answers `Healthy`, and the start-up log has no warning about keys or the platform administrator other than "password must be changed".

- [ ] **Create the database.** Back up first if it already holds data, then from `Main/Backend`: `dotnet ef database update --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api` with the production connection string. This release adds no migration.
  Done: the command finishes without errors.
- [ ] **Send the security headers from the web server** that serves the web application: the list is under "Browser protection headers" in [hosting settings](HOSTING-SETTINGS.md).
  Done: the browser's network tab shows them on the page itself.

## 3. Platform administrators

- [ ] Sign in as the first administrator, change the password, then remove `PlatformAdmin:Password` from the settings.
- [ ] **Create a second administrator** on the **Administrators** screen (`/admin/admins`). The only active administrator cannot be removed or suspended and has no way back in without the email address or a backup code.
- [ ] Each administrator creates backup codes under **My account** and keeps them somewhere safe.
  Done: two active administrators are listed and both have signed in.

## 4. Email

- [ ] **Test with Mailpit** on a test database, following [email testing](EMAIL-TESTING.md): register, reset a password, reply to a complaint.
  Done: each email appears at `http://localhost:8025` and its link works. This was not run during the release checks because Mailpit was not installed.
- [ ] **Configure the production mail account** and send yourself a verification email.
- [ ] **Check the queue, then turn on notification email.** On the **Health** screen (`/admin/health`) read "Waiting to be sent" and "Oldest waiting". Turning on `NotificationDelivery:Enabled` sends everything waiting. If old messages should not go out, decide that first.
  Done: `NotificationDelivery:Enabled` is `true` and the waiting count falls to zero.

## 5. Proxy and server

- [ ] Run **one** application server. Live updates, rate limits and the account email queue are held in memory.
- [ ] Allow WebSocket upgrades for `/api/hubs/live` in the proxy.
- [ ] **Keep query strings out of proxy and host access logs.** The live connection carries the sign-in token in its query string.
  Done: open the app, then search the proxy log for `access_token`: nothing is found.
- [ ] Redirect HTTP to HTTPS.

## 6. Backups and monitoring

- [ ] Schedule the nightly backup with a second copy off the server, as in [backup and restore](BACKUP-AND-RESTORE.md).
- [ ] **Test a restore on the chosen server** onto a spare database.
  Done: the script ends with "Restore complete" and an attachment downloads.
- [ ] Point an uptime monitor at `GET /api/health` with an email alert.
- [ ] **Job failure alerts:** CCMS does not send them. Read the **Health** screen regularly, or have the host alert on `[ERR]` lines in the log files and on a failed backup task.
  Done: you have seen one test alert arrive.

## 7. Checks that need the live site

- [ ] **OWASP ZAP baseline scan** (not run during the release checks: neither Docker nor ZAP was installed). With Docker:

  ```
  docker run --rm -v "${PWD}:/zap/wrk:rw" ghcr.io/zaproxy/zaproxy:stable zap-baseline.py -t https://<your-site> -r zap-report.html
  ```

  Without Docker: install ZAP from `https://www.zaproxy.org/download/`, then run `zap.bat -cmd -quickurl https://<your-site> -quickout zap-report.html` from its folder (this quick scan also attacks the site, so run it on a test copy only).
  Done: the report is read and each finding is fixed or accepted.
- [ ] **Real phone.** Register, submit a complaint with a photo, track it, sign in, use the menu, accept terms, download an export. Try both an Android phone and an iPhone if you can.
- [ ] **Screen reader.** Go through sign-in, complaint submission and a complaint page with NVDA (Windows), TalkBack or VoiceOver: headings make sense, fields are named, errors and success messages are spoken.
- [ ] Run Lighthouse once more against the live address.

## 8. Wording and sign-off

- [ ] **Each organization confirms its privacy and terms wording** on **Settings, Legal text** (`/settings/legal`). The platform's own texts are drafts: have them checked against Zambia's Data Protection Act, 2021. This is not legal advice.
- [ ] Read "Remaining gaps" in [release results](RELEASE-RESULTS.md) and **accept each one in writing**, or ask for it to be closed.
  Done: a dated note names each accepted gap and who accepted it.
