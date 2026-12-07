# LectureFlow architecture

React sends JSON over same-origin HTTP to ASP.NET Core controllers. Controllers translate HTTP into calls to services. Identity and EF Core use a request-scoped DbContext to read and write PostgreSQL. Each layer has a concrete job and can be tested through the API.

## Repository map

| Location | Responsibility |
| --- | --- |
| frontend/src | Login form, session context, role routes, loading and error handling |
| frontend/vite.config.js | React and Tailwind builds, localhost API proxy |
| backend/LectureFlow.Api/Program.cs | Dependency registration, configuration checks, HTTP pipeline, bootstrap command |
| Controllers and DTOs | Routes, status codes, validated input and public response shapes |
| Services | Identity configuration, session operations, transactional administrator provisioning |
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

Academic foreign keys restrict deletes. A future administrator can deactivate an account or retire a batch while keeping its references. The database separately enforces unique profile links. Future account provisioning must create a user's intended role, profile and batch assignment in one transaction.

A weekly lecture stores .NET DayOfWeek (Sunday = 0), two TimeOnly values mapped to PostgreSQL time without time zone, and a constrained status (Scheduled = 0, Cancelled = 1). PostgreSQL requires a valid weekday and start strictly before end. Times are institute-local and cannot span midnight. To read a student's timetable, resolve the signed-in student's BatchId and filter that batch's lectures.

Both professor/day/start and batch/day/start have indexes. They support timetable lookups. Concurrent overlap rejection is Round 2 work. A planned PostgreSQL migration can add separate exclusion constraints for active professor and batch bookings with half-open time ranges. Adjacent bookings would then share an endpoint safely. An application pre-check alone cannot guarantee this under concurrent requests.

## Authentication and authorization

1. On load, React asks GET /api/auth/me for the current session. A 401 opens the login page. Connection failures show a retry action.
2. Before a write, the browser fetches GET /api/auth/csrf. ASP.NET Core sets a cookie and returns an identity-bound request token. The client immediately sends the token in X-CSRF-TOKEN.
3. POST /api/auth/login passes the validated email and password to Identity. A successful sign-in sets the protected session cookie and returns a small public user DTO. React keeps that DTO in memory.
4. Cookie middleware validates the security stamp and active flag and rebuilds claims from the current account. Authorization checks roles before controller execution. The workspace page loads its matching protected API route. A cross-role URL opens the access-restricted page.
5. GET /api/auth/me takes its identity exclusively from HttpContext.User. There is no user ID selector. Future academic reads and writes need an explicit ownership or batch predicate before returning or changing a record.
6. For logout, React obtains a fresh token for the current identity. POST /api/auth/logout expires the cookie and React clears its state.

The Vite proxy forwards /api locally. In deployment the API can serve built static files from wwwroot and send index.html for client-side navigation. API paths have a separate fallback. Same-origin requests work with cookies and require no cross-origin allowlist.

## From Express to ASP.NET Core

- A controller action fills the role of an Express route handler. Attributes attach the route, input model and authorization rules.
- Middleware runs in order. Authentication builds a ClaimsPrincipal, then authorization evaluates it against the selected endpoint's policy.
- Dependency injection constructs services and supplies them to controllers. AddScoped shares one instance per request, which suits a DbContext and its change tracker.
- DbSet and LINQ express typed queries. SaveChangesAsync writes a unit of changes. A migration translates a change in the model into versioned database operations.
- WebApplicationFactory hosts the real application's HTTP pipeline for tests. The test client manages real cookies and retrieves real anti-forgery tokens.
