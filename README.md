# CCMS: Complaint Management System

CCMS is a multi-tenant complaint management system. Each organization runs its own complaint intake, assignment, workflow, deadlines and reporting, and no organization can see another organization's data.

## What it does

- **Organizations and roles:** organizations are separate tenants. Roles are Owner, Organization Administrator, Complaint Handler and Complainant, with a Platform Administrator outside any organization. See [ADR-001](docs/ADR-001-organization-roles-and-permissions.md).
- **Intake:** registered, guest and anonymous complaints, switched on or off per organization. Guests and anonymous complainants track a complaint with a private access token. Anonymous complaints are purged after a configurable retention period.
- **Complaint handling:** assignment, status and priority changes with full history, public replies and internal notes, categories and departments.
- **Workflows and deadlines:** draft and published workflows, response and resolution deadlines (SLA) with escalation.
- **Attachments:** PDF, PNG, JPEG and text files stored privately outside the web root. Hidden data (location, device, owner) is removed from photos on upload, and file names are replaced with generic names on anonymous complaints.
- **Notifications and reports:** in-app and email notifications with per-user preferences, organization analytics, and an audit log.

## Technology

| Part | Technology |
|---|---|
| Backend | .NET 11, ASP.NET Core Minimal APIs, Entity Framework Core 11, SQL Server |
| Frontend | React 19, TypeScript, Vite, Tailwind CSS, TanStack Query |
| Tests | xUnit with SQL Server (Docker or a local server), Vitest, Playwright |
| CI | GitHub Actions (`.github/workflows/ci.yml`) |

## Repository layout

```
CCMS/
├── Main/
│   ├── Backend/
│   │   ├── ComplaintManagement.slnx
│   │   ├── ComplaintManagement.Api/            controllers, middleware, background workers, startup
│   │   ├── ComplaintManagement.Application/    DTOs, service interfaces, workflow, SLA and notification rules
│   │   ├── ComplaintManagement.Domain/         entities
│   │   ├── ComplaintManagement.Infrastructure/ database, migrations, email, file storage, cleanup job
│   │   └── ComplaintManagement.Tests/          backend tests
│   └── Frontend/                         the React app
├── docs/                                 design notes, API notes and progress
│   └── archive/                          old backups and review images, kept for reference
├── global.json                           pins the .NET SDK version
└── README.md
```

## Prerequisites

- [.NET SDK 11](https://dotnet.microsoft.com/download/dotnet/11.0) (version 11.0.100 or newer 11.0.x)
- [Node.js 24](https://nodejs.org/) and npm
- SQL Server: SQL Server Express or any SQL Server instance for development
- Docker is optional. It is only needed to run the database tests without a local SQL Server.

## Getting started

### 1. Configure the API

The API needs a database connection string, a token signing key and the frontend address. Keep real values out of Git. Put them in `Main/Backend/ComplaintManagement.Api/appsettings.Development.json` (ignored by Git) or in user secrets.

| Setting | Purpose |
|---|---|
| `ConnectionStrings:ComplaintDatabase` | SQL Server connection string |
| `Jwt:SigningKey` | Base64 key of at least 32 bytes for signing sign-in tokens |
| `Jwt:Issuer` and `Jwt:Audience` | Token issuer and audience names |
| `Cors:AllowedOrigins` | Frontend addresses allowed to call the API (for example `http://localhost:5173`) |
| `Email:*` | SMTP settings and `Email:VerificationBaseUrl`, the frontend address used in email links |
| `AttachmentStorage:RootPath` | Private folder for uploaded files. Keep it outside the repository and outside the web root. |

Production deployments must provide these through environment variables or a secret store, never through files in Git.

### 2. Create the database

Install the EF Core tool once with `dotnet tool install --global dotnet-ef`. Then, from `Main/Backend`:

```powershell
dotnet ef database update --project ComplaintManagement.Infrastructure --startup-project ComplaintManagement.Api
```

Back up the database before applying migrations to any database that holds real data.

### 3. Run the API and the frontend

```powershell
# API (http://localhost:5147)
cd Main\Backend\ComplaintManagement.Api
dotnet run --launch-profile http

# Frontend (http://localhost:5173), in a second terminal
cd Main\Frontend
npm install
npm run dev
```

The frontend proxies `/api` calls to the API at `http://localhost:5147`. In development the API also serves Swagger.

## Tests

### Backend

The backend tests start a throwaway SQL Server database per test. Choose one of these:

```powershell
# Docker: starts a SQL Server container automatically
dotnet test Main\Backend\ComplaintManagement.Tests

# A local SQL Server (for example Express): no Docker needed
$env:CCMS_TEST_SQLSERVER = ".\SQLEXPRESS"
dotnet test Main\Backend\ComplaintManagement.Tests
```

`CCMS_TEST_SQLSERVER` accepts a server name (Windows sign-in) or a full connection string. Each test gets its own database, and only databases the test run created are ever dropped. See [the test notes](Main/Backend/ComplaintManagement.Tests/README.md).

### Frontend

```powershell
cd Main\Frontend
npm test            # unit tests (Vitest)
npm run lint
npm run build
npx playwright install chromium   # first time only
npm run test:e2e    # browser tests (Playwright)
```

## Maintenance commands

**Clean photos stored before upload-time cleaning existed.** This removes hidden data from old photos. It is a dry run unless `--apply` is given. Back up the database and the attachment folder first, and stop the API before using `--apply`.

```powershell
cd Main\Backend
dotnet run --project ComplaintManagement.Api -- --clean-stored-photos            # report only
dotnet run --project ComplaintManagement.Api -- --clean-stored-photos --apply    # clean and update saved size and hash
```

**Check dependencies for known vulnerabilities:**

```powershell
dotnet list Main\Backend\ComplaintManagement.Api package --vulnerable --include-transitive
cd Main\Frontend; npm audit
```

## Continuous integration

Every push and pull request builds the backend, runs the audit, backend and frontend tests, and runs the Playwright browser tests.

## Documentation

- [Backend progress tracker](docs/BACKEND-PROGRESS.md)
- [Roles and permissions decision](docs/ADR-001-organization-roles-and-permissions.md)
- API notes: [intake](docs/COMPLAINT-INTAKE-API.md), [lifecycle](docs/COMPLAINT-LIFECYCLE-API.md), [communication](docs/COMPLAINT-COMMUNICATION-API.md), [attachments](docs/COMPLAINT-ATTACHMENTS-API.md), [membership](docs/ORGANIZATION-MEMBERSHIP-API.md)
- Implementation notes: [access](docs/ACCESS-IMPLEMENTATION.md), [public entry](docs/PUBLIC-ENTRY-IMPLEMENTATION.md)
