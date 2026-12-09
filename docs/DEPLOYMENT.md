# Render and Neon deployment preparation

This guide prepares a **separate portfolio deployment**. It does not deploy the app or alter the local database. The public service is blocked until the actual Render ingress proxy address and forwarding behavior can be verified; see [Proxy trust](#proxy-trust-is-a-deployment-blocker).

## Shape of the deployment

Browser HTTPS → Render edge → one Docker web service running ASP.NET Core → Neon PostgreSQL. The Docker image contains the built React files in the API's `wwwroot`, so the pages and relative `/api` requests share one origin. The service does not apply EF migrations or create an administrator on startup.

## Build and local container check

From the repository root:

```powershell
docker build --tag lectureflow:local .
docker image inspect lectureflow:local --format '{{.Config.User}} {{.Config.ExposedPorts}}'
docker run --rm --publish 10000:10000 --env ConnectionStrings__LectureFlow lectureflow:local
```

For the final command, first set `ConnectionStrings__LectureFlow` in that terminal to an **isolated test database** value. Passing only the variable name avoids placing its value in the Docker command line. The container listens on `0.0.0.0:$PORT`, defaulting to `10000`. `GET http://localhost:10000/health/live` returns `200` even without forwarding headers. All other production HTTP routes require a verified HTTPS scheme from a trusted proxy; a plain local request should return `400`. For a full local HTTP smoke test, configure an actual local proxy as a trusted address and send correct forwarding headers. Do not add a wildcard proxy trust setting.

The image has Node and the .NET SDK only in build stages. The final stage is the ASP.NET Core 10 runtime, runs as the image's non-root `app` UID and contains no credentials. `.dockerignore` excludes Git, local build output, `node_modules`, certificates and local secret files. Inspect the final image before publishing it if your workflow adds other generated files.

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

The bootstrap command refuses to create a second administrator. It uses the cloud connection only for this process. Confirm the new administrator can sign in **after** the Render proxy requirement is resolved. Never set the bootstrap variables on the long-running Render service.

## Render Web Service settings

After the proxy blocker is resolved, create a **Docker Web Service** from the linked GitHub repository `Shubhamnaik01/lectureFlow`, branch `main`, root/build context `.` and Dockerfile path `./Dockerfile`. Choose the **Free** instance, health check path `/health/live`, and `Production` environment. The image binds to `0.0.0.0:$PORT`; Render supplies `PORT` (default `10000`). Link the repository to enable automatic deployments from pushes to `main`; review that behavior before enabling it. Do not configure a paid disk or pre-deploy command. [Render web service settings](https://render.com/docs/web-services), [Free limitations](https://render.com/docs/free).

| Variable | Purpose |
| --- | --- |
| `ASPNETCORE_ENVIRONMENT=Production` | Enables production cookie, HTTPS and error behavior. Also set in the image. |
| `ConnectionStrings__LectureFlow` | **Secret**: Neon runtime-role Npgsql connection string with `SSL Mode=VerifyFull`. |
| `ReverseProxy__KnownProxies__0` | Actual verified Render ingress proxy IP; mandatory before public auth traffic. Add numbered entries only for other verified ingress addresses. |
| `PORT` | Render provides it; image defaults to `10000` for local runs. |

Omit `DataProtection__KeyDirectory` and certificate variables on Render Free: it has no persistent disk. ASP.NET Core still protects cookies, but restarts or idle spin-down can discard the key ring and require users to sign in again. The protected persistent-key mechanism remains available for another host. Render Free can spin down after inactivity, so the first request may be slow. [Render Free behavior](https://render.com/docs/free).

With the default container key directory, ASP.NET Core may warn that keys on the container's temporary filesystem are not encrypted at rest. The directory sits under the non-root application's home directory and disappears with the container. This portfolio tradeoff does not change cookie encryption or authorize saving key files in Git. A durable deployment should use the existing certificate-protected key directory on persistent, access-restricted storage.

### Proxy trust is a deployment blocker

Render terminates public TLS and forwards plain HTTP to the container. ASP.NET Core needs the original HTTPS scheme for Secure cookie and HTTPS enforcement, and it needs a trustworthy client IP for login throttling. LectureFlow only accepts `X-Forwarded-Proto` and `X-Forwarded-For` from configured `KnownProxies` addresses, one hop deep. Render's public docs describe forwarded headers but do not publish stable **ingress socket IPs** to configure here. Its outbound IP list is for traffic leaving Render and is not suitable. Do not set `ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`, a wildcard proxy, or a guessed private range: that would trust spoofed headers. [Microsoft forwarded-header guidance](https://learn.microsoft.com/en-us/aspnet/core/host-and-deploy/proxy-load-balancer?view=aspnetcore-10.0), [Render outbound IP explanation](https://render.com/docs/outbound-ip-addresses).

Before accepting public traffic, obtain the supported ingress trust configuration from Render and verify the actual socket peer address (including IPv4-mapped IPv6 form if relevant) and how Render handles caller-supplied forwarding headers. Configure only those addresses, then test a real HTTPS browser request, Secure cookies, CSRF, 401/403 behavior and rate limiting. If Render cannot guarantee a trustworthy ingress source and headers for this service, select a different hosting topology in a later task. The `/health/live` probe is an exact GET-only plain-HTTP exception, because Render does not promise to send browser forwarding headers on internal health requests. It reports process liveness, **not** Neon readiness or migration state. No other application route is exempt from HTTPS enforcement.

## Final checks and operations

1. Confirm `GET /health/live` returns 200 and contains no configuration details. Confirm a plain HTTP application request is rejected.
2. After proxy trust is configured, open the Render HTTPS URL. Check the login page and `/api/auth/csrf` response, Secure cookie flags and no redirect loop. An unknown `/api` path must return 404, and a React deep link must return the app shell.
3. Log in with the **new cloud administrator**. Create a small test batch/account only if you intend to keep those cloud records. Verify logout, CSRF rejection without a token, role access and lecture conflict behavior. Do not reuse the local administrator or import development data.
4. Monitor Render and Neon logs without logging connection strings, cookies or passwords. Check Neon storage and connection limits. Plan a backup before future migrations and test restoration into a separate database or branch. Neon plan retention and backup features can change; confirm the current limits in the console before relying on them.

If health checks fail, verify `PORT`, container startup and `/health/live` first. If browser traffic returns 400 or redirects repeatedly, stop and resolve the proxy trust requirement instead of disabling HTTPS. If database login fails, verify the runtime-role grants and Neon host/role. If `VerifyFull` fails, fix the host name or CA trust rather than using `Trust Server Certificate=true`. Migration errors involving `btree_gist` or table creation require the **migration owner**, not broader runtime grants.

## Preparation verification

The local Docker image built successfully with the frontend and .NET 10 API. Disposable production containers served the React root, a deep link, and `/api/auth/csrf` from one origin; an unknown `/api` route returned 404. The liveness probe returned 200 without forwarding headers, while a plain-HTTP application route returned 400. The image ran as a non-root user and included the ASP.NET Core 10 runtime without Node.js or the .NET SDK. A separate container responded on a nondefault `PORT`. The full isolated PostgreSQL-backed backend suite passed 51 tests on rerun, the frontend suite passed 3 tests, both builds passed, EF found no pending model changes, and the NuGet and npm audits reported no known vulnerabilities. The first backend attempt timed out while opening its temporary PostgreSQL test cluster under concurrent build load; no test assertions ran successfully in that attempt. None of these checks connected to Neon or verified Render's ingress proxy behavior.
