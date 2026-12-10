# Render and Neon deployment preparation

The portfolio service is hosted on Render Free with a separate Neon database. The cloud database and administrator were created manually. The hosting change below is opt-in and must be enabled on the **Render Free web service** before the public app can use Render's HTTPS edge. These instructions do not change the local database.

## Shape of the deployment

Browser HTTPS → Render edge → one Docker web service running ASP.NET Core → Neon PostgreSQL. The Docker image contains the built React files in the API's `wwwroot`, so the pages and relative `/api` requests share one origin. The service does not apply EF migrations or create an administrator on startup.

## Build and local container check

The 10 December 2026 dependency patch was verified with Release build/publish, all 67 backend tests, all 4 frontend tests, an EF pending-model check and clean NuGet/npm audits. The public Microsoft container registry's Linux amd64 configuration for `aspnet:10.0.16` advertises both .NET and ASP.NET Core 10.0.16. The Docker CLI was unavailable on that machine (`docker` was not recognized), so the image build and installed-runtime execution below remain required before deployment. The browser automation helper also failed to start; manually check the professor and student Delete confirmation dialogs and the professor lecture-history 409 message against a safe test environment.

From the repository root:

```powershell
docker build --pull --tag lectureflow:local .
docker image inspect lectureflow:local --format '{{.Config.User}} {{.Config.ExposedPorts}}'
docker run --rm --entrypoint dotnet lectureflow:local --list-runtimes
docker run --rm --publish 10000:10000 --env ConnectionStrings__LectureFlow lectureflow:local
```

For the final command, first set `ConnectionStrings__LectureFlow` in that terminal to an **isolated test database** value. Passing only the variable name avoids placing its value in the Docker command line. The container listens on `0.0.0.0:$PORT`, defaulting to `10000`. `GET http://localhost:10000/health/live` returns `200` even without forwarding headers. With Render mode **off**, other production HTTP routes require a verified HTTPS scheme from a trusted proxy and plain local requests return `400`.

For an isolated local smoke test of Render mode, bind Docker's **host** port only to `127.0.0.1` and add `--env Hosting__RenderEdgeHttps=true --env RENDER=true --env RENDER_SERVICE_TYPE=web` to `docker run`. These Render markers are test inputs locally; they do not provide network isolation. Never publish this scheme-setting mode on a directly reachable HTTP port outside Render's documented Free web-service topology.

The image has Node and the .NET SDK only in build stages. The final stage is pinned to the patched ASP.NET Core **10.0.16** runtime, and the Dockerfile fails the build if that runtime is absent. Confirm the displayed `Microsoft.AspNetCore.App 10.0.16` line with the command above before deployment. The final stage runs as the image's non-root `app` UID and contains no credentials. `.dockerignore` excludes Git, local build output, `node_modules`, certificates and local secret files. Inspect the final image before publishing it if your workflow adds other generated files.

## Neon database and roles

Create a **new, dedicated** Neon project or database for this deployment; do not import local users or timetable data. Use the project's database owner only for schema migration and extension management. [Neon supports `btree_gist`](https://neon.com/docs/extensions/btree_gist), which `Round2Core` creates for its GiST exclusion constraints. The migrations also create the Identity tables. Ordinary transactions and row locks are PostgreSQL features. Use Neon's **direct, non-pooled** host (without `-pooler`) for migrations, administrator bootstrap and backups. [Neon recommends direct connections for schema work](https://neon.com/docs/connect/connection-pooling). The runtime can use Neon's pooled host after verifying the application's transactional behavior there; keeping the direct host for this small single-instance deployment is also valid.

Create a separate runtime login with SQL under the database owner. Neon Console-created roles receive `neon_superuser` membership by default; a SQL-created role does not. Neon requires a plaintext password to set an initial role password and says `psql`'s `\password` is unsupported. Use a **throwaway temporary password** for the SQL statement, then reset it in the Neon Console to the real, strong password so the usable password does not remain in SQL statement history. Do not put either password in this repository. [Neon role guidance](https://neon.com/docs/manage/roles).

After `InitialFoundation` and `Round2Core` have been applied by the migration owner, run the following **against the dedicated Neon database** as that owner, replacing the database name if you chose another one:

```sql
CREATE ROLE lectureflow_runtime WITH LOGIN PASSWORD '<throwaway-temporary-password>';
GRANT CONNECT ON DATABASE lectureflow_deploy TO lectureflow_runtime;
GRANT USAGE ON SCHEMA public TO lectureflow_runtime;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO lectureflow_runtime;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO lectureflow_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO lectureflow_runtime;
ALTER DEFAULT PRIVILEGES IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO lectureflow_runtime;
```

Reset the role password in the Neon Console before connecting the service. Verify `has_schema_privilege('lectureflow_runtime', 'public', 'CREATE')` is false and that it is not a member of `neon_superuser`. Do not give the long-running service the migration owner's connection string. After future migrations, review grants for new tables and sequences. These statements assume the migrations create objects in `public` under the same owner. They do not grant runtime schema modification rights.

Use an Npgsql connection string such as `Host=<direct-or-pooled-neon-host>;Port=5432;Database=lectureflow_deploy;Username=lectureflow_runtime;Password=<secret>;SSL Mode=VerifyFull;Trust Server Certificate=false`. The Neon host name must match its TLS certificate, and the container or local machine must trust the issuing CA. [Npgsql's VerifyFull mode](https://www.npgsql.org/doc/security) checks both certificate and hostname. Keep the value only in the host's secret-backed environment, never in `VITE_` variables or a tracked file.

## Apply migrations and bootstrap from your computer

Render Free has no shell or pre-deploy command, so perform these two explicit one-time operations **locally against the dedicated Neon database**, using the direct migration-owner connection. This procedure preserves your existing User Secrets. It neither copies nor changes the local development database.

Run the following in PowerShell 7.1+ from the repository root. Obtain the direct host, database name and migration-owner login from Neon's Connect dialog. The password prompts are masked. The script checks the Neon host, TLS mode and the database identity returned by the server before making changes. Read the target summary and type the database name to continue. If any check fails, stop rather than changing the local connection settings.

```powershell
dotnet build backend/LectureFlow.Api/LectureFlow.Api.csproj
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Add-Type -Path (Resolve-Path 'backend/LectureFlow.Api/bin/Debug/net10.0/Npgsql.dll')

$names = @('ConnectionStrings__LectureFlow', 'BootstrapAdmin__Email',
           'BootstrapAdmin__Password', 'ASPNETCORE_ENVIRONMENT')
$previous = @{}
foreach ($name in $names) {
  $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
try {
  $hostName = Read-Host 'Direct Neon host (no -pooler)'
  $databaseName = Read-Host 'Dedicated Neon database name'
  $ownerName = Read-Host 'Neon migration-owner username'
  $ownerPassword = Read-Host 'Neon migration-owner password' -MaskInput
  if ($hostName -notmatch '^[A-Za-z0-9.-]+\.neon\.tech$' -or $hostName -match '-pooler\.' -or
      [string]::IsNullOrWhiteSpace($databaseName) -or [string]::IsNullOrWhiteSpace($ownerName)) {
    throw 'Use the direct host and nonempty database and owner names from Neon.'
  }
  $connection = [Npgsql.NpgsqlConnectionStringBuilder]::new()
  $connection.Host = $hostName
  $connection.Port = 5432
  $connection.Database = $databaseName
  $connection.Username = $ownerName
  $connection.Password = $ownerPassword
  $connection.SslMode = [Npgsql.SslMode]::VerifyFull
  $connection.TrustServerCertificate = $false

  $db = [Npgsql.NpgsqlConnection]::new($connection.ConnectionString)
  try {
    $db.Open()
    $query = $db.CreateCommand()
    $query.CommandText = 'SELECT current_database(), current_user'
    $reader = $query.ExecuteReader()
    try {
      if (-not $reader.Read() -or $reader.GetString(0) -cne $databaseName -or
          $reader.GetString(1) -cne $ownerName) { throw 'Unexpected Neon database or role.' }
    } finally { $reader.Dispose(); $query.Dispose() }
  } finally { $db.Dispose() }
  Write-Host "Verified Neon host: $hostName; database: $databaseName; role: $ownerName"
  if ((Read-Host 'Type the dedicated Neon database name to approve migration') -cne $databaseName) {
    throw 'Database confirmation did not match.'
  }

  [Environment]::SetEnvironmentVariable('ConnectionStrings__LectureFlow', $connection.ConnectionString, 'Process')
  [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Production', 'Process')
  Push-Location backend
  try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) { throw 'EF tool restore failed.' }
    dotnet tool run dotnet-ef database update --project LectureFlow.Api
    if ($LASTEXITCODE -ne 0) { throw 'Neon migration failed; inspect before retrying.' }
    dotnet tool run dotnet-ef migrations list --project LectureFlow.Api
    if ($LASTEXITCODE -ne 0) { throw 'Migration verification failed.' }

    [Environment]::SetEnvironmentVariable('BootstrapAdmin__Email',
      (Read-Host 'New cloud administrator email'), 'Process')
    [Environment]::SetEnvironmentVariable('BootstrapAdmin__Password',
      (Read-Host 'New cloud administrator password' -MaskInput), 'Process')
    dotnet run --project LectureFlow.Api --no-launch-profile -- --bootstrap-admin
    if ($LASTEXITCODE -ne 0) { throw 'Cloud administrator bootstrap failed.' }
  } finally { Pop-Location }
} finally {
  foreach ($name in $names) {
    [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
  }
  if ($connection) { $connection.Password = '' }
  Remove-Variable ownerPassword,connection,db,query,reader -ErrorAction SilentlyContinue
}
```

The bootstrap command refuses to create a second administrator. It uses the cloud connection only for this process. Confirm the new administrator can sign in after enabling the Render Free edge mode and configuring the runtime connection. Never set the bootstrap variables on the long-running Render service.

## Reset an existing cloud administrator password

Use `--reset-admin-password` only from your computer when you control the dedicated Neon deployment database. It resets an **existing Admin account**; it does not create users, change roles or activate an inactive account. The command accepts `ResetAdmin__Email` and `ResetAdmin__NewPassword` only through process configuration, generates and consumes an Identity reset token in memory, clears lockout and failed-attempt state, and rotates the security stamp so old sessions are rejected. It prints no password or token. Do not add these variables to Render, User Secrets, a file or a command line.

The restricted Neon runtime role needs its existing `SELECT` and `UPDATE` grants on the Identity tables for this operation; schema-owner privileges are unnecessary. Use its **direct, non-pooled** Neon hostname. This PowerShell 7.1+ procedure builds the API, asks for passwords with masked prompts, verifies the TLS-protected database target, and restores every previous process variable even if the reset fails. Run it from the repository root. It does not execute migrations.

```powershell
dotnet build backend/LectureFlow.Api/LectureFlow.Api.csproj
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
Add-Type -Path (Resolve-Path 'backend/LectureFlow.Api/bin/Debug/net10.0/Npgsql.dll')

$names = @('ConnectionStrings__LectureFlow', 'ResetAdmin__Email',
           'ResetAdmin__NewPassword', 'ASPNETCORE_ENVIRONMENT',
           'Hosting__RenderEdgeHttps', 'Hosting__RenderSharedLoginPermitLimit')
$previous = @{}
foreach ($name in $names) {
  $previous[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}
try {
  $hostName = Read-Host 'Direct Neon host (no -pooler)'
  $databaseName = Read-Host 'Dedicated deployment database name'
  $runtimeUser = Read-Host 'Restricted Neon runtime username'
  $databasePassword = Read-Host 'Restricted Neon runtime password' -MaskInput
  $adminEmail = Read-Host 'Existing administrator email'
  $newAdminPassword = Read-Host 'New administrator password' -MaskInput
  if ($hostName -notmatch '^[A-Za-z0-9.-]+\.neon\.tech$' -or $hostName -match '-pooler\.' -or
      [string]::IsNullOrWhiteSpace($databaseName) -or [string]::IsNullOrWhiteSpace($runtimeUser)) {
    throw 'Use the direct Neon host and the dedicated deployment database.'
  }

  $connection = [Npgsql.NpgsqlConnectionStringBuilder]::new()
  $connection.Host = $hostName
  $connection.Port = 5432
  $connection.Database = $databaseName
  $connection.Username = $runtimeUser
  $connection.Password = $databasePassword
  $connection.SslMode = [Npgsql.SslMode]::VerifyFull
  $connection.TrustServerCertificate = $false
  $connection.Pooling = $false

  $db = [Npgsql.NpgsqlConnection]::new($connection.ConnectionString)
  try {
    $db.Open()
    $query = $db.CreateCommand()
    $query.CommandText = 'SELECT current_database(), current_user'
    $reader = $query.ExecuteReader()
    try {
      if (-not $reader.Read() -or $reader.GetString(0) -cne $databaseName -or
          $reader.GetString(1) -cne $runtimeUser) { throw 'Unexpected Neon database or role.' }
    } finally { $reader.Dispose(); $query.Dispose() }
  } finally { $db.Dispose() }
  Write-Host "Verified direct Neon deployment database: $databaseName"
  if ((Read-Host 'Type that database name to approve the password reset') -cne $databaseName) {
    throw 'Database confirmation did not match.'
  }

  [Environment]::SetEnvironmentVariable('ConnectionStrings__LectureFlow', $connection.ConnectionString, 'Process')
  [Environment]::SetEnvironmentVariable('ResetAdmin__Email', $adminEmail, 'Process')
  [Environment]::SetEnvironmentVariable('ResetAdmin__NewPassword', $newAdminPassword, 'Process')
  [Environment]::SetEnvironmentVariable('ASPNETCORE_ENVIRONMENT', 'Production', 'Process')
  [Environment]::SetEnvironmentVariable('Hosting__RenderEdgeHttps', 'false', 'Process')
  [Environment]::SetEnvironmentVariable('Hosting__RenderSharedLoginPermitLimit', $null, 'Process')
  dotnet run --project backend/LectureFlow.Api --no-build --no-launch-profile -- --reset-admin-password
  if ($LASTEXITCODE -ne 0) { throw 'Administrator password reset failed; check the target and policy.' }
} finally {
  foreach ($name in $names) {
    [Environment]::SetEnvironmentVariable($name, $previous[$name], 'Process')
  }
  if ($connection) { $connection.Password = '' }
  Remove-Variable databasePassword,newAdminPassword,connection,db,query,reader,previous -ErrorAction SilentlyContinue
}
```

After a successful run, sign in through Render with the new password. A running Render service must have its actual restricted runtime connection string instead of the intentional placeholder for sign-in to work. The previous password and existing cookies should no longer work. The temporary environment values are visible to processes with access to your user session while the command runs; use a private terminal and close it after completion. Never paste the values into chat or commit them.

Local verification of the command used only isolated PostgreSQL test clusters: the three focused reset tests and the complete 58-test backend suite passed. The tests exercised CLI success, non-Admin and missing-account rejection, password-policy rejection, lockout clearing, and old-session invalidation. The PowerShell example was syntax-checked but was **not executed against Neon**.

## Render Web Service settings

The existing Docker Web Service uses the linked GitHub repository `Shubhamnaik01/lectureFlow`, branch `main`, root/build context `.` and Dockerfile path `./Dockerfile`. Keep the **Free** instance, health check path `/health/live`, and `Production` environment. The image binds to `0.0.0.0:$PORT`; Render supplies `PORT` (default `10000`). Do not configure a paid disk or pre-deploy command. [Render web service settings](https://render.com/docs/web-services), [Free limitations](https://render.com/docs/free).

| Variable | Purpose |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT=Production` | Enables production cookie, HTTPS and error behavior. Also set in the image. |
| `ConnectionStrings__LectureFlow` | **Secret**: Neon runtime-role Npgsql connection string with `SSL Mode=VerifyFull`. |
| `Hosting__RenderEdgeHttps=true` | Explicitly enables the Render Free edge-HTTPS mode. Disabled by default. |
| `Hosting__RenderSharedLoginPermitLimit=10` | Optional shared login attempts per minute; allowed range 1–20. Default 10. |
| `PORT` | Render provides it; image defaults to `10000` for local runs. |

Render supplies `RENDER=true` and `RENDER_SERVICE_TYPE=web` automatically. The app refuses to start in edge mode without those values and `Production`. **Remove** `ReverseProxy__KnownProxies__*` and any `ASPNETCORE_FORWARDEDHEADERS_ENABLED` setting from this service; the two trust models cannot be combined. Keep the runtime-role Neon connection string in Render's secret environment, replacing the current intentionally unreachable placeholder only when ready for live database-backed verification. Do not put migration-owner or bootstrap credentials in Render. Saving an environment change may trigger a deploy; follow the Render dashboard's chosen save action deliberately.

Omit `DataProtection__KeyDirectory` and certificate variables on Render Free: it has no persistent disk. ASP.NET Core still protects cookies, but restarts or idle spin-down can discard the key ring and require users to sign in again. The protected persistent-key mechanism remains available for another host. Render Free can spin down after inactivity, so the first request may be slow. [Render Free behavior](https://render.com/docs/free).

With the default container key directory, ASP.NET Core may warn that keys on the container's temporary filesystem are not encrypted at rest. The directory sits under the non-root application's home directory and disappears with the container. This portfolio tradeoff does not change cookie encryption or authorize saving key files in Git. A durable deployment should use the existing certificate-protected key directory on persistent, access-restricted storage.

### Render Free edge-HTTPS trust

[Render's web-service documentation](https://render.com/docs/web-services) says its load balancer redirects public HTTP to HTTPS, terminates TLS, and forwards requests over HTTP to a service port that is not directly reachable from the public internet. [Render's private-network documentation](https://render.com/docs/private-network) says Free web services cannot receive private-network requests. [Render's TLS documentation](https://render.com/docs/tls) describes managed certificates for the `onrender.com` host. These guarantees support [Microsoft's manual scheme setting guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0#when-it-isnt-possible-to-add-forwarded-headers-and-all-requests-are-secure) for this particular topology: before HSTS and HTTPS-dependent middleware, the app marks the request scheme HTTPS **only when** `Hosting__RenderEdgeHttps=true` and the required Render/Production markers are present. The browser-to-Render hop remains HTTPS; the Render-to-container hop remains HTTP inside Render's service boundary. The `/health/live` endpoint remains available without a database query.

This mode ignores all caller-supplied `X-Forwarded-Proto` and `X-Forwarded-For` values and does not infer individual client IPs. Login attempts share one fixed-window budget across the process (10 per minute by default). A busy class demo or abusive client can temporarily throttle other users; Render Free runs one instance, and the budget resets on restart. Identity account lockout remains in effect. Choose a limit of 1–20 using `Hosting__RenderSharedLoginPermitLimit` based on expected demo traffic. This is an availability trade-off, not a per-client rate limit.

Do not use this mode on a paid Render service that can receive private-network requests, another hosting provider, or a directly exposed Kestrel port. The runtime checks Render's documented automatic environment markers but cannot prove the compute plan or independently attest the network boundary. If the topology changes, turn this mode off and configure a verified `ReverseProxy__KnownProxies__0` (and additional exact addresses if needed). The existing trusted-proxy path still processes only configured peers, one hop deep. Never set a wildcard proxy or unrestricted forwarded-header switch. [Microsoft forwarded-header guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0).

## Final checks and operations

1. Confirm `GET /health/live` returns 200 and contains no configuration details. In Render mode, test application routes through the public HTTPS URL. In default mode, a plain-HTTP application request must still be rejected.
2. After enabling Render mode, open the Render HTTPS URL. Check the login page and `/api/auth/csrf` response, Secure cookie flags and no redirect loop. An unknown `/api` path must return 404, and a React deep link, including `/change-password`, must return the app shell.
3. Log in with the **new cloud administrator**. Create a small test batch/account only if you intend to keep those cloud records. Verify logout, CSRF rejection without a token, role access and lecture conflict behavior. Do not reuse the local administrator or import development data.
4. Monitor Render and Neon logs without logging connection strings, cookies or passwords. Check Neon storage and connection limits. Plan a backup before future migrations and test restoration into a separate database or branch. Neon plan retention and backup features can change; confirm the current limits in the console before relying on them.

If health checks fail, verify `PORT`, container startup and `/health/live` first. If browser traffic still returns 400, confirm `Hosting__RenderEdgeHttps=true`, `Production` and the Render Free web-service topology; do not enable unrestricted forwarded headers. If database login fails after replacing the placeholder, verify the runtime-role grants and Neon host/role. If `VerifyFull` fails, fix the host name or CA trust rather than using `Trust Server Certificate=true`. Migration errors involving `btree_gist` or table creation require the **migration owner**, not broader runtime grants.

## Preparation verification

The Render edge-mode update passed 55/55 isolated PostgreSQL-backed backend tests, 3/3 frontend tests, the backend build and frontend production build. EF found no pending model changes; NuGet and npm audits reported no known vulnerable packages from their configured sources. The rebuilt Docker image served the SPA root, `/change-password`, a built JS asset and `/api/auth/csrf` in Render mode; unknown API paths returned 404, `/api/auth/me` returned 401, and spoofed forwarding headers did not change the result. Secure HttpOnly anti-forgery cookies, CSP and HSTS on a non-localhost host were observed. With Render mode off, plain HTTP and spoofed forwarding headers still returned 400 while liveness returned 200. A container with both Render mode and trusted proxies configured failed startup. These local checks used an unreachable placeholder database and did not contact the live Neon database or redeploy Render.
