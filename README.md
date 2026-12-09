# CCMS: Complaint Management System

CCMS is a multi-tenant complaint management system. Each organization runs its own complaint intake, assignment, workflow, deadlines and reporting, and no organization can see another organization's data.

## What it does

- **Organizations and roles:** organizations are separate tenants. Roles are Owner, Organization Administrator, Complaint Handler and Complainant, with a Platform Administrator outside any organization. See [ADR-001](docs/ADR-001-organization-roles-and-permissions.md).
- **Accounts:** registration with email verification, password reset by emailed code, recovery codes, lockout, short sign-in sessions that renew themselves, terms acceptance and account deletion.
- **Intake:** registered, guest and anonymous complaints, switched on or off per organization. Guests and anonymous complainants track a complaint with a private access token. Anonymous complaints are purged after a configurable retention period.
- **Complaint handling:** assignment, status and priority changes with full history, public replies and internal notes, categories and departments.
- **Workflows and deadlines:** published workflows, response and resolution deadlines (SLA) with escalation.
- **Attachments:** PDF, PNG, JPEG and text files stored privately outside the web root. Hidden data (location, device, owner) is removed from photos on upload, and file names are replaced with generic names on anonymous complaints.
- **Notifications and reports:** live in-app and email notifications with per-user preferences, organization reports with CSV, Excel and PDF export, and audit logs.
- **Platform administration:** account and organization suspension, unlocking, and service health.

## Technology

| Part | Technology |
|---|---|
| Backend | .NET 11, ASP.NET Core Web API with controllers, ASP.NET Core Identity, SignalR, Entity Framework Core 11, SQL Server, Serilog |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS 4, TanStack Query, React Router |
| Tests | xUnit with SQL Server (a local server or Docker), Vitest, Playwright |
| CI | GitHub Actions (`.github/workflows/ci.yml`) |

## Folder layout

```
CCMS/
├── Main/
│   ├── Backend/
│   │   ├── ComplaintManagement.slnx
│   │   ├── ComplaintManagement.Api/            controllers, live hub, middleware, background workers, startup
│   │   ├── ComplaintManagement.Application/    services, DTOs, validators and business rules
│   │   ├── ComplaintManagement.Domain/         entities
│   │   ├── ComplaintManagement.Infrastructure/ database, migrations, email, file storage, exports
│   │   └── ComplaintManagement.Tests/          backend tests
│   └── Frontend/                         the React app, its unit tests and browser tests
├── docs/                                 settings, API and release documents
│   └── archive/                          superseded documents and old files, kept for reference
├── scripts/                              backup and restore
├── global.json                           pins the .NET SDK version
└── README.md
```

## Prerequisites

- [.NET SDK 11](https://dotnet.microsoft.com/download/dotnet/11.0) (11.0.100 or a newer 11.0.x)
- [Node.js 24](https://nodejs.org/) or newer, with npm
- SQL Server (Express is enough for development) and its `sqlcmd` tool
- The EF Core tool: `dotnet tool install --global dotnet-ef`
- Docker is optional. It is only needed to run the database tests without a local SQL Server.

## Running it

### 1. Configure the API

Keep real values out of Git. Put them in `Main/Backend/ComplaintManagement.Api/appsettings.Development.json` (ignored by Git), in user secrets, or in environment variables (two underscores per level, for example `Jwt__SigningKey`).

| Setting | Purpose |
|---|---|
| `ConnectionStrings:ComplaintDatabase` | SQL Server connection string |
| `Jwt:SigningKey` | Base64 key of at least 32 random bytes for signing sign-in tokens |
| `Jwt:Issuer`, `Jwt:Audience` | Token issuer and audience names |
| `Security:CodeHashKey` | Key for hashing codes and refresh tokens. Required in production |
| `PlatformAdmin:Email`, `PlatformAdmin:Password`, `PlatformAdmin:FullName` | The first platform administrator |
| `Cors:AllowedOrigins` | Web application addresses allowed to call the API (for example `http://localhost:5173`) |
| `Email:*` | Mail server settings and `Email:VerificationBaseUrl`, the web address used in email links |
| `AttachmentStorage:RootPath` | Private folder for uploaded files, outside the repository and the web root |

Defaults for everything else are in `appsettings.json`. All settings are explained in [hosting settings](docs/HOSTING-SETTINGS.md).

### 2. Create or update the database

From `Main/Backend`:

```powershell
dotnet ef database update --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api
```

Migrations are in `ComplaintManagement.Infrastructure/Migrations`. To add one:

```powershell
dotnet ef migrations add <Name> --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api
```

Review the generated file before applying it, and back up first on any database that holds real data.

### 3. Start the backend and the frontend

```powershell
# API at http://localhost:5147 (Swagger at /swagger in development)
cd Main\Backend\ComplaintManagement.Api
dotnet run --launch-profile http

# Web application at http://localhost:5173, in a second terminal
cd Main\Frontend
npm install
npm run dev
```

The web application forwards `/api` calls to the API.

## Tests

### Backend

```powershell
cd Main\Backend
$env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"   # leave unset to use a Docker container instead
dotnet test -c Release
```

`CCMS_TEST_SQLSERVER` accepts a server name (Windows sign-in) or a full connection string. Each test gets its own database, and only databases created by the test run are dropped. See [the test notes](Main/Backend/ComplaintManagement.Tests/README.md).

### Frontend

Run these from `Main\Frontend`. On Windows, use a path that starts with a capital drive letter (`C:\`), or the unit tests fail to load.

```powershell
npm run lint
npm run build
npm test                          # unit tests (Vitest)
npx playwright install chromium   # first time only
npm run test:e2e                  # browser tests against a stand-in API
npm run test:real                 # browser journeys against the real API and a throwaway database
```

`npm run test:real` needs `.\SQLEXPRESS`, `sqlcmd` and the EF tool. It creates its own database named `CCMS_E2E_...`, starts the API and the web application, catches emails locally, and removes everything afterwards. It does not read your development settings and never touches your development database.

## Maintenance

**Back up and restore** the database together with the attachment folder: see [backup and restore](docs/BACKUP-AND-RESTORE.md).

**Clean photos stored before upload-time cleaning existed.** A dry run unless `--apply` is given. Back up first, and stop the API before using `--apply`.

```powershell
cd Main\Backend
dotnet run --project ComplaintManagement.Api -- --clean-stored-photos            # report only
dotnet run --project ComplaintManagement.Api -- --clean-stored-photos --apply    # clean and update saved size and hash
```

**Check dependencies for known vulnerabilities:**

```powershell
dotnet list Main\Backend\ComplaintManagement.slnx package --vulnerable --include-transitive
cd Main\Frontend; npm audit
```

## Continuous integration

Every push and pull request builds the backend, audits dependencies, runs the backend and frontend tests and runs the browser tests against the stand-in API. The real-stack journeys are run by hand before a release.

## Documentation

- Release: [release checklist](docs/RELEASE-CHECKLIST.md), [release results](docs/RELEASE-RESULTS.md), [implementation plan](docs/IMPLEMENTATION-PLAN.md)
- Operations: [hosting settings](docs/HOSTING-SETTINGS.md), [backup and restore](docs/BACKUP-AND-RESTORE.md), [email testing](docs/EMAIL-TESTING.md), [export licences](docs/EXPORT-LICENCES.md)
- API: [conventions](docs/API-CONVENTIONS.md), [all endpoints](docs/API-ENDPOINTS.md), [accounts](docs/ACCOUNTS-API.md), [intake](docs/COMPLAINT-INTAKE-API.md), [lifecycle](docs/COMPLAINT-LIFECYCLE-API.md), [communication](docs/COMPLAINT-COMMUNICATION-API.md), [attachments](docs/COMPLAINT-ATTACHMENTS-API.md), [membership](docs/ORGANIZATION-MEMBERSHIP-API.md), [reports and exports](docs/REPORTS-AND-EXPORTS-API.md)
- Design: [roles and permissions](docs/ADR-001-organization-roles-and-permissions.md), [current backend state](docs/BACKEND-PROGRESS.md)
