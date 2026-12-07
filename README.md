# LectureFlow

LectureFlow is a single-institute lecture scheduling portfolio project. Round 1 provides the PostgreSQL schema, Identity cookie authentication and a React portal with Admin, Professor and Student workspaces. Academic management and scheduling are planned for later rounds.

## Prerequisites

- .NET 10 SDK and ASP.NET Core runtime.
- PostgreSQL locally, using the existing postgres login. The automated tests also require initdb and pg_ctl on PATH.
- Node.js 22.12 or newer on a supported LTS line, with npm.
- PowerShell 7.1+ for the masked credential prompts below.

The backend uses ASP.NET Core controllers, Identity, EF Core and Npgsql. The frontend uses React, JavaScript, Vite, React Router, Tailwind CSS and Lucide icons.

## Database configuration and migration

Start from the lectureFlow repository root. The API reads ConnectionStrings:LectureFlow from .NET User Secrets in Development. This checkout already has the connection configured for the lectureflow database with the postgres login.

For a fresh checkout, enter your connection locally with this masked prompt. Use the format Host=localhost;Port=5432;Database=lectureflow;Username=postgres;Password=<your password>.

```powershell
$settings = @{
  'ConnectionStrings:LectureFlow' = Read-Host 'PostgreSQL connection string' -MaskInput
}
$settings | ConvertTo-Json | dotnet user-secrets set --project backend/LectureFlow.Api
Remove-Variable settings
```

Confirm that PostgreSQL accepts connections through pgAdmin. On this machine a reachable server was available while the Windows service reported Stopped. Use the running server. If PostgreSQL is genuinely unavailable, start your installed server through its usual management interface.

Run the existing migration. EF Core creates lectureflow if it is missing, then applies the schema and seeds the three roles.

```powershell
Set-Location backend
dotnet restore LectureFlow.slnx
dotnet tool restore
$env:ASPNETCORE_ENVIRONMENT = 'Development'
dotnet tool run dotnet-ef database update --project LectureFlow.Api
if ($LASTEXITCODE -ne 0) { throw 'Database update failed.' }
```

The existing migration is 20261207044830_InitialFoundation. Ordinary API startup does not apply migrations.

## First administrator

From the backend directory, enter the administrator credentials locally. Choose a password of 12–256 characters containing uppercase, lowercase, a digit and a symbol.

```powershell
$bootstrap = @{
  'BootstrapAdmin:Email' = Read-Host 'Administrator email'
  'BootstrapAdmin:Password' = Read-Host 'Administrator password' -MaskInput
}
$bootstrap | ConvertTo-Json | dotnet user-secrets set --project LectureFlow.Api
Remove-Variable bootstrap
dotnet run --project LectureFlow.Api -- --bootstrap-admin
if ($LASTEXITCODE -ne 0) { throw 'Administrator provisioning failed.' }
dotnet user-secrets remove 'BootstrapAdmin:Password' --project LectureFlow.Api
dotnet user-secrets remove 'BootstrapAdmin:Email' --project LectureFlow.Api
```

This command provisions the first administrator when none exists. The connection string stays in User Secrets. Passwords are managed by Identity.

## Start the application

From the repository root in one terminal:

```powershell
dotnet run --project backend/LectureFlow.Api
```

In a second terminal, also starting at the repository root:

```powershell
Set-Location frontend
npm.cmd ci
npm.cmd run dev
```

Open [LectureFlow](http://127.0.0.1:5173). The API listens at http://127.0.0.1:5080 and Vite forwards /api requests to it. Sign in with the provisioned administrator, check the Admin workspace, then use Sign out. Reloading the workspace after signing out should return you to login.

## Verification

From the backend directory:

```powershell
dotnet build LectureFlow.slnx
dotnet test LectureFlow.slnx --no-build
dotnet tool run dotnet-ef migrations has-pending-model-changes --project LectureFlow.Api
dotnet package list --vulnerable --include-transitive
```

The existing tests initialize isolated temporary PostgreSQL clusters with generated test credentials. They cover real Identity sign-in and sign-out, authorization, deactivation, lockout, rate limiting, anti-forgery protection, bootstrap provisioning and database constraints.

From the frontend directory:

```powershell
npm.cmd run build
npm.cmd audit
```

## Current verification status

- The existing migration was applied to the configured lectureflow database. Read-only SQL verified seven Identity tables, five academic tables, migration history, foreign keys, check constraints and the Admin, Professor and Student roles.
- The stored connection originally used ConnectionStrings:DefaultConnection. Its verified value was also saved under the required ConnectionStrings:LectureFlow key.
- Backend build passed with zero warnings and errors. Frontend production build passed directly from the renamed project directory.
- All 22 automated tests passed. NuGet and npm audits reported no known vulnerabilities.
- Both development servers started. Through Vite, anonymous current-user and Admin workspace requests returned 401, CSRF acquisition returned 200, login without CSRF returned 400, and an unknown account with valid CSRF returned 401.
- Administrator credentials are not configured and the database contains zero administrators. Persistent administrator login and logout remain pending local provisioning.
- The frontend HTML and React entry returned successfully. A fresh visual browser check was blocked by the browser tool connection failing. Login rendering was checked during initial implementation.


## Same-origin deployment

Build the frontend, then copy its dist contents into the API's wwwroot **before publishing**. From the repository root after the frontend build:

```powershell
New-Item -ItemType Directory -Force backend/LectureFlow.Api/wwwroot | Out-Null
Copy-Item -Path frontend/dist/* -Destination backend/LectureFlow.Api/wwwroot -Recurse -Force
dotnet publish backend/LectureFlow.Api -c Release
```

Deploy the publish directory with Production as the environment and configure Kestrel HTTPS with a trusted certificate. Supply `ConnectionStrings__LectureFlow` through the host's secret-backed environment. Use the reviewed migration with separately authorized database credentials. For a new deployment, provide `BootstrapAdmin__Email` and `BootstrapAdmin__Password` only to the one-time invocation `dotnet LectureFlow.Api.dll --bootstrap-admin`, then launch `dotnet LectureFlow.Api.dll` under the runtime identity. The double underscore maps to the nested configuration key. Keep all credentials outside Vite and the frontend bundle.

## API

| Method | Path | Access and result |
| --- | --- | --- |
| GET | /api/auth/csrf | Public. Sets an anti-forgery cookie and returns requestToken. |
| POST | /api/auth/login | Public with CSRF. Accepts email and password. Returns the session cookie and id, name, email, roles. |
| GET | /api/auth/me | Authenticated caller's public account fields. |
| POST | /api/auth/logout | Authenticated with CSRF. Clears cookies and returns 204. |
| GET | /api/workspaces/admin | Admin only. Returns the workspace role. |
| GET | /api/workspaces/professor | Professor only. Returns the workspace role. |
| GET | /api/workspaces/student | Student only. Returns the workspace role. |

State-changing browser requests send `X-CSRF-TOKEN` with the matching cookie. Authentication failures return 401, insufficient roles return 403, validation and CSRF failures return 400, and login throttling returns 429. There is no public registration endpoint.

[Architecture and interview concepts](docs/ARCHITECTURE.md) · [Security controls and limitations](docs/SECURITY.md) · [Instructions for future implementation rounds](AGENTS.md)
