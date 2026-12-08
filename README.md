# LectureFlow

LectureFlow is a single-institute lecture scheduling portfolio project. The .NET API and PostgreSQL database manage accounts, batches, subjects and conflict-safe recurring lectures. The React portal provides complete Admin, Professor and Student workflows.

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

Open [LectureFlow](http://127.0.0.1:5173). The API listens at http://127.0.0.1:5080 and Vite forwards /api requests to it. Sign in with the provisioned administrator to manage batches, accounts and lectures.

## Verification

From the backend directory:

```powershell
dotnet build LectureFlow.slnx
dotnet test LectureFlow.slnx --no-build
dotnet tool run dotnet-ef migrations has-pending-model-changes --project LectureFlow.Api
dotnet package list --vulnerable --include-transitive
```

The existing tests initialize isolated temporary PostgreSQL clusters with generated test credentials. They cover real Identity sign-in and sign-out, authorization, deactivation, lockout, rate limiting, anti-forgery protection, bootstrap provisioning and database constraints.

Round 3 verification (2026-12-08): backend build succeeded with 0 warnings and 0 errors; the full isolated PostgreSQL integration suite passed 44/44 after the account email validation tests; EF Core reported no pending model changes. The student profile endpoint is covered by an authorization and empty-batch integration test.

From the frontend directory:

```powershell
npm.cmd run build
npm.cmd test
npm.cmd audit
```

The Round 3 frontend production build and API-client/email-format tests passed (3/3). The NuGet and npm audits reported no known vulnerabilities from their configured advisory sources at verification time.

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
| POST | /api/auth/login | Public with CSRF. Accepts email and password. Returns the session cookie and id, name, email, roles, mustChangePassword. |
| GET | /api/auth/me | Authenticated caller's public account fields. |
| POST | /api/auth/logout | Authenticated with CSRF. Clears cookies and returns 204. |
| GET | /api/workspaces/admin | Admin only. Returns the workspace role. |
| GET | /api/workspaces/professor | Professor only. Returns the workspace role. |
| GET | /api/workspaces/student | Student only. Returns the workspace role. |

State-changing browser requests send `X-CSRF-TOKEN` with the matching cookie. Authentication failures return 401, insufficient roles return 403, validation and CSRF failures return 400, and login throttling returns 429. There is no public registration endpoint.

[Architecture and interview concepts](docs/ARCHITECTURE.md) · [Security controls and limitations](docs/SECURITY.md) · [Instructions for future implementation rounds](AGENTS.md)
## Round 2 API and workflows

Round 2 adds administrator resource management, professor-owned subjects, weekly lecture scheduling and personal timetables. The API retains Identity cookies and the existing anti-forgery header. Before every POST, PUT, PATCH or DELETE, call `GET /api/auth/csrf` and send its `requestToken` as `X-CSRF-TOKEN` with the same browser cookies.

New professor and student accounts receive an initial password from an administrator and a server-assigned role. Their first login returns `mustChangePassword: true`. Until they change it, normal application endpoints return 403. The frontend opens the password-change form. `POST /api/auth/change-password` accepts `{"currentPassword":"...","newPassword":"..."}`, applies the Identity password policy, invalidates the session and requires a new login. Administrators created during Round 1 keep normal access.

New professor and student addresses, edits to those addresses, and administrator bootstrap require a dotted domain with nonempty labels, such as `name+tag@faculty.institute.ac.in`. The form shows this requirement before sending an invalid address; direct API requests receive 400. This checks syntax, not mailbox ownership. Existing account records are left unchanged.

| Role | Method and route | Request or behavior |
| --- | --- | --- |
| Admin | GET/POST `/api/admin/batches` | List or create `{"name":"FY BSc IT – A","description":"Optional"}`. |
| Admin | GET/PUT `/api/admin/batches/{id}` | Read or update batch details with the same name and description fields. |
| Admin | PATCH `/api/admin/batches/{id}/status` | Send `{"isActive":false}`. Active students or scheduled lectures cause 409. |
| Admin | GET `/api/admin/batches/{id}/students` | List student account summaries. |
| Admin | GET/POST `/api/admin/professors` | List or create with `name`, `email`, `password`. Response contains ID, name, email and active status. |
| Admin | GET/PUT `/api/admin/professors/{id}` | Read or update `name` and `email`. |
| Admin | PATCH `/api/admin/professors/{id}/status` | Activate or deactivate. Scheduled lectures prevent deactivation. |
| Admin | GET `/api/admin/professors/{id}/subjects` | List subjects for scheduling. |
| Admin | GET/POST `/api/admin/students` | List or create with `name`, `email`, `password`, `batchId`. |
| Admin | GET/PUT `/api/admin/students/{id}` | Read or update `name` and `email`. |
| Admin | PATCH `/api/admin/students/{id}/status` | Activate or deactivate. Activation requires an active assigned batch. |
| Admin | PATCH `/api/admin/students/{id}/batch` | Transfer with `{"batchId":2}` to an active batch. |
| Professor | GET/POST `/api/professor/subjects` | List own subjects or create `{"name":"Physics"}`. |
| Professor | PUT/DELETE `/api/professor/subjects/{id}` | Rename or remove an unreferenced own subject. Any lecture reference prevents deletion. |
| Admin | GET/POST `/api/admin/lectures` | List scheduled lectures or create with `professorId`, `subjectId`, `batchId`, `dayOfWeek`, `startTime`, `endTime`. |
| Admin | GET/PUT `/api/admin/lectures/{id}` | Read or update the same scheduling fields. Cancelled lectures cannot be edited. |
| Admin | PATCH `/api/admin/lectures/{id}/cancel` | Mark a lecture cancelled. |
| Admin | GET `/api/admin/lectures?cancelled=true` | Read cancelled lectures. |
| Admin | GET `/api/admin/timetable` | Active lectures, optionally filtered by `professorId`, `batchId`, `subjectId` and `dayOfWeek`. |
| Professor | GET `/api/professor/timetable` | Active lectures assigned to the signed-in professor. |
| Student | GET `/api/student/timetable` | Active lectures for the signed-in student's current batch. |
| Student | GET `/api/student/profile` | The signed-in student's batch ID, name and active status, including when no lectures exist. |

For example, `/api/student/profile` returns `{"batchId":2,"batchName":"FY BSc IT – A","batchIsActive":true}` for the authenticated student. It has no client-selected student or batch ID.

Weekdays use Sunday = 0 through Saturday = 6. Times use 24-hour institute-local values such as `09:00:00`. A successful lecture creation returns 201 and a DTO with `status: "Scheduled"`. A conflict returns 409 with `{"conflicts":[{"type":"ProfessorConflict","existingLectureId":12,"resourceName":"Dr Smith","dayOfWeek":1,"startTime":"09:00:00","endTime":"10:00:00","explanation":"Professor already has a lecture at this time."}]}`. A request can return both professor and batch conflicts.

The application checks overlap when `requestedStart < existingEnd && requestedEnd > existingStart`. The Round2Core migration adds PostgreSQL exclusion constraints for scheduled lectures by professor and weekday and by batch and weekday. Half-open ranges allow back-to-back lectures. Resource row locks coordinate scheduling with account and batch deactivation. Existing overlapping scheduled lectures or duplicate normalized batch names must be resolved before this migration can apply.

The Round2Core migration was applied to the configured local lectureflow database after read-only checks found no duplicate batch names or overlapping active lectures. The existing administrator account remained present. For another environment, run `dotnet tool run dotnet-ef database update --project LectureFlow.Api` from `backend` after reviewing the migration and confirming the configured database. The API does not migrate on startup. Use `dotnet test LectureFlow.slnx` for isolated PostgreSQL integration tests and `npm.cmd run build` from `frontend` for the web bundle.

## Web portal workflows

- **Admin:** Overview counts use current API data. Manage professors, students and batches from searchable lists and detail dialogs. Create accounts with initial passwords, change account status, transfer students, view professor subjects and batch students, then create, reschedule or cancel lectures. The lecture form retrieves the selected professor's subjects. A 409 scheduling response keeps the form open and shows professor and batch conflicts with their existing times.
- **Professor:** Review owned subjects, weekly lectures, assigned batches and teaching duration. Create, rename and remove unreferenced subjects. Read the personal timetable.
- **Student:** See the assigned batch even before its first lecture is scheduled. Read the batch timetable without selecting another student's or batch's identity.
- **All roles:** Restore an existing session on reload, change password in Account settings and sign out. New professor and student accounts must change their initial password before academic pages open; a successful change signs them out for a fresh login.

Routes are `/admin`, `/admin/professors`, `/admin/students`, `/admin/batches`, `/admin/lectures`, `/admin/timetable`, `/professor`, `/professor/subjects`, `/professor/timetable`, `/student`, `/student/timetable`, `/account`, `/change-password` and `/login`. The weekly timetable has seven weekday columns, including Sunday, and a list view. Entries show their actual local start and end times. Simultaneous lectures appear as separate cards. Narrow screens use the list view and a navigation drawer.

The frontend uses relative `/api` requests with cookies. Before each POST, PUT, PATCH or DELETE it obtains a fresh anti-forgery token. It keeps the public current-user DTO in React Context memory, not browser storage. A 401 clears the stale session; a 403 displays an access error without assuming sign-out. The student profile endpoint was added for the empty-timetable case; it only returns the authenticated student's own batch.

### Manual walkthrough

Use temporary accounts in a development or isolated test database; avoid changing real account credentials for a demonstration.

1. Sign in as Admin. Create a batch, professor and student. Give the new account passwords privately to their owners.
2. Sign in as the professor. Complete the required password change and sign in again. Create a subject and confirm it appears in My subjects.
3. Sign in as Admin. Schedule a lecture for that professor, subject and batch. Try an overlapping time to see conflict details; try an adjacent time to confirm back-to-back scheduling. Reschedule, view the institutional timetable and cancel a lecture.
4. Sign in as the student. Complete the initial password change, then check the assigned batch and timetable. Refresh the page to confirm session restoration. Test sign out and direct navigation to another role's route.
5. Resize the browser to a narrow viewport to check the drawer, forms and timetable list. Verify an empty timetable in a new batch. All changes are sent to the real API; there are no mock records.

Production hosting and infrastructure hardening remain Round 4 responsibilities.
