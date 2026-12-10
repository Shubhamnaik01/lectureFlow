# LectureFlow architecture

React sends JSON over same-origin HTTP to ASP.NET Core controllers. Controllers translate HTTP into calls to services. Identity and EF Core use a request-scoped DbContext to read and write PostgreSQL. Each layer has a concrete job and can be tested through the API.

## Repository map

| Location | Responsibility |
| --- | --- |
| frontend/src | API client, session context, role routes, format helpers and page data hook |
| frontend/src/components | Responsive shell, accessible dialogs, form controls and weekly timetable |
| frontend/src/pages | Admin, Professor, Student and account pages |
| frontend/vite.config.js | React and Tailwind builds, localhost API proxy |
| backend/LectureFlow.Api/Program.cs | Dependency registration, configuration checks, HTTP pipeline, one-time administrator CLI commands |
| Controllers and DTOs | Routes, status codes, validated input and public response shapes |
| Services | Identity configuration, session operations, transactional administrator provisioning and password reset |
| Models and Data | Identity user, academic entities and relational model |
| Migrations | Versioned PostgreSQL schema and EF's model snapshot |
| backend/LectureFlow.Tests | Real Identity and PostgreSQL exercised through the ASP.NET Core test host |
| backend/.config | Project-local EF CLI version |

## Relational model

| Entity | Identity and relationships |
| --- | --- |
| ApplicationUser | GUID primary key, required name, unique normalized email and active flag. Identity owns the password hash, security stamp and role joins. Login uses email as the username. |
| Professor | Integer key and unique required user FK. One profile per professor account. |
| Student | Integer key, unique required user FK and required batch FK. Many students can share one batch. |
| Batch | Integer key, required name, optional description and active flag. |
| Subject | Integer key and required professor FK. PostgreSQL computes a stored lowercased, space-trimmed name. A unique index scopes that value to its professor. |
| Lecture | Integer key, batch FK and a composite FK from (ProfessorId, SubjectId) to (ProfessorId, Id) on Subject. A lecture always identifies the professor who owns its subject. |

Academic foreign keys restrict deletes. An administrator can deactivate an account or retire a batch after resolving its active dependencies. The database separately enforces unique profile links. Account provisioning creates the user, role, profile and batch assignment in one transaction.

A weekly lecture stores .NET DayOfWeek (Sunday = 0), two TimeOnly values mapped to PostgreSQL time without time zone, and a constrained status (Scheduled = 0, Cancelled = 1). PostgreSQL requires a valid weekday and start strictly before end. Times are institute-local and cannot span midnight. To read a student's timetable, resolve the signed-in student's BatchId and filter that batch's lectures.

Both professor/day/start and batch/day/start have indexes. They support timetable lookups. The Round2Core migration adds separate PostgreSQL exclusion constraints for active professor and batch bookings with half-open time ranges. Adjacent bookings share an endpoint safely. The application pre-check supplies readable conflict details.

## Authentication and authorization

1. On load, React asks GET /api/auth/me for the current session. A 401 opens the login page. Connection failures show a retry action.
2. Before a write, the browser fetches GET /api/auth/csrf. ASP.NET Core sets a cookie and returns an identity-bound request token. The client immediately sends the token in X-CSRF-TOKEN.
3. POST /api/auth/login passes the validated email and password to Identity. A successful sign-in sets the protected session cookie and returns a small public user DTO. React keeps that DTO in memory.
4. Cookie middleware validates the security stamp and active flag and rebuilds claims from the current account. Authorization checks roles before controller execution. React routes users to their role's shell. A cross-role URL opens the access-restricted page, while the API still enforces the real boundary.
5. GET /api/auth/me takes its identity exclusively from HttpContext.User. Personal subject, timetable and student profile endpoints also derive ownership from this identity.
6. For logout, React obtains a fresh token for the current identity. POST /api/auth/logout expires the cookie and React clears its state.

The Vite proxy forwards `/api` locally. In deployment the frontend build is copied to API `wwwroot` before `dotnet publish`. Static assets are served directly; an unknown non-API route receives `index.html` for React Router. Unknown `/api` routes receive API 404 instead of HTML. Same-origin requests work with cookies and require no cross-origin allowlist. API responses are marked `no-store`; the hosting layer should review the static asset and `index.html` cache policy.

## From Express to ASP.NET Core

- A controller action fills the role of an Express route handler. Attributes attach the route, input model and authorization rules.
- Middleware runs in order. Authentication builds a ClaimsPrincipal, then authorization evaluates it against the selected endpoint's policy.
- Dependency injection constructs services and supplies them to controllers. AddScoped shares one instance per request, which suits a DbContext and its change tracker.
- DbSet and LINQ express typed queries. SaveChangesAsync writes a unit of changes. A migration translates a change in the model into versioned database operations.
- WebApplicationFactory hosts the real application's HTTP pipeline for tests. The test client manages real cookies and retrieves real anti-forgery tokens.

## Resource and scheduling flow

An administrator creates a professor or student through the resource controller. The resource service validates the batch when needed, starts a database transaction, asks Identity to create the user and assign its server-selected role, creates the profile and commits. A failed Identity operation or database write rolls back the transaction. New accounts carry `MustChangePassword`. The HTTP pipeline blocks their academic endpoints until Identity changes the initial password. Password changes update the security stamp and sign out the current browser.

An administrator can also permanently delete a professor or student. The service locks the profile and Identity user rows in that order, checks the expected role, and uses `UserManager.DeleteAsync` in the same transaction as profile removal. Professor deletion first checks every lecture status and removes unused subjects; scheduled or cancelled history prevents deletion. Student deletion keeps the batch and its lectures. Account edits, status changes, transfers, subject writes and scheduling use compatible profile locks. Restrictive foreign keys remain the final guard if another transaction introduces a reference. A missing profile returns 404; a dependency or role mismatch returns 409. Deactivation remains available when professor history must be retained.

Account creation and editing DTOs apply `DottedEmailAddressAttribute`, which checks the local part and requires a dotted domain with nonempty labels. The bootstrap command uses the same rule. The React account form mirrors it for immediate feedback, while controller validation remains authoritative for direct API requests. Existing account rows are not rewritten.

The separate `--reset-admin-password` process reads temporary environment variables, checks that the target already has the Admin role, and generates and consumes an Identity reset token locally. It resets the password, clears lockout state and rotates the security stamp in one database transaction. It does not add an HTTP route or create an account. An existing browser cookie fails its next security-stamp check. The operator uses a direct TLS-verified Neon connection and confirms the database target before running the command; see [deployment instructions](DEPLOYMENT.md#reset-an-existing-cloud-administrator-password).

Professor subject endpoints resolve the profile from the signed-in user's Identity ID. Every update or delete filters by both subject ID and that professor ID. Administrators have a read-only professor-subject route. Renaming a subject changes the name returned by lecture and timetable joins. A subject referenced by any lecture, including a cancelled one, stays in the database.

For scheduling, the administrator sends professor, subject, batch, weekday and local start/end time. The service locks the professor and batch rows, checks active status and subject ownership, then queries scheduled lectures with `requestedStart < existingEnd && requestedEnd > existingStart`. An edit excludes its own ID. It returns both professor and batch conflicts when applicable. Cancellation changes the status and keeps the lecture row for history. Rescheduling and cancellation also take a PostgreSQL row lock on the lecture inside their transactions. A waiting edit rechecks the committed status, so it cannot restore or silently rewrite a cancellation.

The database migration adds separate GiST exclusion constraints for professor and batch bookings on each weekday. Each represents `[start, end)` as a numeric range of seconds. Adjacent lectures can touch. Only status 0 (Scheduled) participates. PostgreSQL protects simultaneous inserts and edits even when separate API requests pass the earlier read check. The service translates exclusion violations into 409.

Student activation, deactivation and transfer lock the student profile before reading or changing its BatchId. Activation and transfer then lock the relevant batch. Batch deactivation locks the batch before checking for active students. This order makes a status check see the latest committed batch assignment and prevents an active student from ending up in an inactive batch during concurrent requests.

Student timetables resolve the current batch through the signed-in student profile on each request. A transfer updates that profile's BatchId, so the next timetable request reflects the new batch. The timetable service joins the one shared Lecture row to its subject, professor and batch and projects a public DTO with `AsNoTracking`.

## Frontend integration

`AuthContext` stores only the current public user response in memory. The route guard redirects new professor and student accounts to the required password-change form. The API client uses relative `/api` paths, same-origin cookies and a new anti-forgery token for every unsafe request. It parses plain-text and Problem Details errors, including structured scheduling conflicts. A 401 clears stale session state; a 403 leaves it intact. Successful password change signs out on the backend and the frontend returns to login.

The Admin overview derives counts from existing professor, student, batch and timetable endpoints. Directory pages use small client-side filters and call the matching controller actions for all changes. The scheduling form loads subjects after a professor is selected, sends numeric `DayOfWeek` and local `HH:mm:ss` values, and displays both conflict types from the 409 response without discarding input. It does not decide availability itself.

The timetable component sorts real lecture DTOs by weekday and start time. Its seven columns stack concurrent entries so independent lectures stay visible. A list view works on narrow screens and with assistive technology. There is no date navigation because lectures recur every week. Professor and Student pages use only their own authorized endpoints. `GET /api/student/profile` is a small read-only addition that returns the caller's batch name even if the batch has no lectures; it does not accept an ID parameter or need a migration.

## Production request and cookie flow

Kestrel can receive HTTPS directly or receive proxied traffic after TLS termination. By default, only configured trusted proxy IPs can supply forwarded scheme and client IP before HTTPS redirection, HSTS and login rate limiting. Other clients' forwarding headers are ignored; production application routes that still appear to be plain HTTP are rejected. In the opt-in Render Free web-service mode, the documented HTTPS-enforcing edge and inaccessible service port provide the trust boundary: the app sets the scheme to HTTPS before security middleware, ignores forwarded headers and shares one configurable login-attempt budget. This mode requires explicit configuration and is incompatible with trusted-proxy processing. Production cookies remain Secure. `GET /health/live` is an anonymous, database-independent process probe. See [deployment instructions](DEPLOYMENT.md) for the topology limits.

Identity tickets use ASP.NET Core Data Protection. The optional external key directory lets a deployment preserve protected tickets across restarts. In Production a PFX certificate encrypts the file-based key ring; the certificate password comes from external secret configuration. If the hosting platform does not keep the default key ring and this directory is not configured, users may have to sign in again after restart. The hosting operator chooses durable storage, access controls, backup and certificate rotation for its platform.
