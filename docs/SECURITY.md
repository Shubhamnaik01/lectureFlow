# Security controls and boundaries

## Implemented controls

| Area | Behavior |
| --- | --- |
| Identity | Framework password hashing and validation. New passwords require at least 12 characters with uppercase, lowercase, a digit and a non-alphanumeric character. Input is capped at 256 characters. |
| Authentication attempts | Five failed password checks lock an account for 15 minutes. A per-IP fixed window permits 10 login requests per minute per process. Invalid, unknown, inactive and locked accounts receive a generic 401. Invalid DTOs receive 400. |
| Session | Data Protection protects the nonpersistent Identity ticket. The session cookie is HttpOnly, SameSite=Lax and Secure outside Development, with an absolute 30-minute lifetime. Each authenticated request checks the security stamp and active flag and refreshes role claims. |
| CSRF | A global MVC filter checks unsafe methods. A same-origin GET issues the request token and HttpOnly SameSite=Strict anti-forgery cookie. The frontend fetches a fresh token before every POST, PUT, PATCH and DELETE. |
| Authorization | A fallback policy protects endpoints by default. Public login, CSRF acquisition and built frontend assets are explicit. Role attributes protect each workspace route. The current-user endpoint only reads the caller's account. |
| Provisioning | An explicit local command uses externally supplied credentials, validates input and calls UserManager. A transaction and a PostgreSQL advisory lock serialize bootstrap attempts. The command refuses to promote an existing account and exits if an administrator already exists. No public registration or role-selection endpoint exists. |
| Account email format | Professor and student creation and editing, and administrator bootstrap, require a dotted domain with nonempty DNS labels. The server rejects invalid account requests with 400 even if a client bypasses the form. The check does not prove mailbox ownership or change existing accounts. |
| Database | Typed queries and Identity stores parameterize data values. The single raw command is a constant advisory-lock statement. Unique keys, composite ownership, required foreign keys and checks also constrain direct database writes. |
| HTTP and client | Production uses HTTPS redirection, HSTS and Secure cookies. The API rejects remaining plain HTTP requests. CSP limits scripts, styles, connections and assets to local resources. Framing is denied. Responses use nosniff, no-referrer and no-store for API data. React renders text safely and keeps credentials out of persistent browser storage. |
| Errors and secrets | Central exception handling produces generic Problem Details in production. Sensitive EF parameter logging and request-body/header logging are disabled by default. User Secrets and production environment configuration keep credentials outside the repository. |
| Dependencies | package-lock.json locks the npm graph. Project files and the local EF tool manifest specify stable versions. Run the audits in the README after updates. |

The implementation follows the framework's cookie and anti-forgery mechanisms. [Microsoft Identity guidance](https://learn.microsoft.com/en-us/aspnet/core/security/authentication/identity-api-authorization?view=aspnetcore-10.0) · [Microsoft anti-forgery guidance](https://learn.microsoft.com/en-us/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)

## Deployment responsibilities and limitations

- Configure a trusted HTTPS endpoint and certificate. Behind a TLS-terminating proxy, add forwarded-header handling restricted to that specific proxy before HTTPS and rate-limiting middleware. The current setup expects Kestrel to see HTTPS directly. A shared proxy IP will share one limiter bucket.
- Protect and persist the Data Protection key ring for the deployment identity. Replicas require a shared protected key ring and coordinated rate limiting. Log access and retention must exclude credentials, cookies, token headers and credential-bearing connection strings.
- Local User Secrets are a developer convenience stored in the user's profile. Protect that account. Supply production values through the deployment's secret store. Limit the runtime database identity to the data and sequences required by the application. Run migrations with a separately controlled schema owner.
- The sign-out endpoint clears the current browser cookie. A previously copied ticket can remain usable until expiry or security-stamp invalidation. Deactivating an account blocks its subsequent requests. Rotate the security stamp on sensitive account lifecycle changes, including reactivation.
- MFA, account recovery and security-event monitoring are outside this round. Generic responses reduce account disclosure, although lookup and password-check timings can differ. Rate limits are process-local.
- Professor subject operations and personal timetables now derive ownership from the signed-in Identity user. PostgreSQL exclusion constraints protect active weekly bookings.
- Dependency scans describe the advisories available at scan time. Deployment hardening, backup/restore verification and an independent security review remain operational work.

## Round 2 controls and limits

Administrator resource and lecture routes require the Admin role. Professor subject routes derive ownership from the signed-in Identity user. Professor and student timetable routes derive the professor or batch filter from that same identity. API requests never accept a personal timetable identity selector. All unsafe methods still pass the global anti-forgery filter.

Provisioning uses UserManager within a database transaction. An administrator supplies initial passwords, but the API never returns them. New professor and student accounts must change the initial password before using academic routes. A successful change invalidates the current session. Deactivation and reactivation rotate the security stamp. Active lectures block professor or batch deactivation. Active students block batch deactivation. Batch row locks coordinate these checks with student creation, transfer and activation. Scheduling locks both selected resource rows and PostgreSQL exclusion constraints reject concurrent overlaps.

Batch names and professor-owned subject names use database-generated lowercase trimmed values with unique indexes. Database foreign keys restrict deletion. Lecture records are cancelled by status and remain for history.

The Round 3 frontend includes management, subject and timetable workflows. It renders API text as React text, uses relative same-origin requests and does not persist passwords or session data. Direct frontend role routes are guarded for user experience; all underlying controller authorization remains mandatory. The student profile endpoint derives its batch from the current Identity principal and reveals no other student's record. Production deployment still requires protected Data Protection keys, trusted HTTPS and the proxy configuration described above. PostgreSQL migration privileges are required to create the btree_gist extension and exclusion constraints. Review existing batches and active lectures before applying the migration because incompatible data causes migration failure and needs deliberate correction.
