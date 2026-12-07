# Working on LectureFlow

LectureFlow serves one institute. Implement only the round the user has authorized. Round 1 covers the schema, login, logout, identity, role workspaces and first-administrator bootstrap. Later rounds require explicit instructions. Administrators will provision accounts and schedule lectures, professors will own subjects, and students will read timetables through one batch membership.

## Implementation

- Use React, Vite, JavaScript, Tailwind CSS, React Router and Lucide icons. Use .NET 10, a controller-based ASP.NET Core API, EF Core, Npgsql, PostgreSQL and Identity. Inspect the environment before changing dependencies and use stable compatible releases.
- Route requests through controllers, focused services and a scoped DbContext. Use built-in dependency injection, dedicated DTOs, async database I/O and readable C#. Avoid generic repositories, custom units of work, CQRS, MediatR, microservices and infrastructure unrelated to the round.
- Model weekly lectures with a weekday and local start/end times. Enforce professor/subject ownership and safe deletion in PostgreSQL. Add database-level overlap protection in the scheduling round. Never materialize lectures per student.
- Exclude classrooms/capacity, attendance, exams, fees, payroll, multiple institutes, multiple batch memberships, automatic scheduling, email notifications, AI and date-specific exceptions.

## Access and data

- Default to authenticated endpoints. Use Identity cookies, server-assigned roles and ownership derived from the authenticated principal. Enforce resource authorization at the API and query boundary. Deactivation and role revocation must take effect on the next request.
- Require anti-forgery tokens on unsafe browser requests, including login and logout. Preserve login throttling, lockout, password validation, HTTPS, restrictive cookies and generic failures. Never expose Identity entities or accept client-selected roles.
- Keep secrets in User Secrets locally and externally managed environment variables in production. Exclude secrets from Git, logs, browser storage, client bundles and VITE variables. Use parameterized queries and safe React text rendering.
- Review migrations before applying them. Never delete, reset or overwrite existing databases. Use isolated PostgreSQL for tests and external credentials for real provisioning.

## Verification and reporting

- Exercise changed behavior through its normal entry points. Build the API and frontend, run xUnit integration tests, and check direct and transitive dependencies for known vulnerabilities. Keep real authorization, CSRF and database constraints enabled in tests.
- Keep README setup commands, architecture decisions and security limitations current. Report changed files, dependency purposes, schema, generated versus applied migrations, endpoints, authentication flow, controls, actual results, remaining setup and limitations, exact commands, concepts and a suggested commit message.
- The user performs all Git operations manually. Read-only inspection is permitted. Never initialize repositories, create remote repositories, stage, commit, push, merge, switch branches, rebase, reset or discard changes. Preserve unrelated files.
