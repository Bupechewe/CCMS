# Testing email on your own computer

Mailpit is a small program that accepts email and shows it in a web page. Nothing is delivered to real
addresses, so it is safe to use with test data.

## 1. Start Mailpit

Either download the Windows build from the Mailpit releases page (`https://github.com/axllent/mailpit/releases`)
and run `mailpit.exe`, or, with Docker:

```
docker run --rm -p 1025:1025 -p 8025:8025 axllent/mailpit
```

It listens for email on port `1025` and shows it at `http://localhost:8025`.

## 2. Point the API at it

In the same PowerShell window that will run the API, from `Main/Backend`:

```
$env:Email__SmtpHost = "localhost"
$env:Email__SmtpPort = "1025"
$env:Email__SecurityMode = "None"
$env:Email__SenderEmail = "no-reply@ccms.local"
$env:Email__SenderName = "CCMS"
$env:Email__VerificationBaseUrl = "http://localhost:5173"
$env:NotificationDelivery__Enabled = "true"
dotnet run --project ComplaintManagement.Api
```

These values apply to that window only and replace what is in your settings files, so a real mail account
configured there is not used. `Email:VerificationBaseUrl` is the address of the web application; links in emails
start with it.

`SecurityMode` `None` means no encryption and no sign-in. It is refused in the production environment.

Turning on `NotificationDelivery:Enabled` sends every notification email still waiting in the database, including
old ones. Use a test database, or send them to Mailpit first as above.

## 3. Read the emails

Open `http://localhost:8025`. Notification emails arrive within a few seconds of the event. Each one holds the
event name, the complaint title, a shortened reference and a link. It never holds the description, message text,
attachments or a tracking credential.

## 4. The automated check

`NotificationEmailTests.Mailpit_ReceivesAMessage` sends one message to Mailpit when it is running, and is
reported as skipped when it is not. All other tests use a fake sender and need no mail program.
