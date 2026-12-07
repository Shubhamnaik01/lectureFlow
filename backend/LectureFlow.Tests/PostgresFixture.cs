using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using LectureFlow.Api.Data;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace LectureFlow.Tests;

// Start a private cluster even when a development database is already configured.
public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly DirectoryInfo root = Directory.CreateTempSubdirectory("lectureflow-test-");
    private string DataPath => Path.Combine(root.FullName, "pgdata");
    private bool started;
    public string ConnectionString { get; private set; } = null!;

    public async Task InitializeAsync()
    {
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var passwordFile = Path.Combine(root.FullName, "init-password");
        await File.WriteAllTextAsync(passwordFile, password);
        try
        {
            await RunAsync("initdb", ["-D", DataPath, "-A", "scram-sha-256", "-U", "lf_test",
                $"--pwfile={passwordFile}", "--encoding=UTF8", "--no-locale", "--no-sync"]);
        }
        finally { File.Delete(passwordFile); }
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        await RunAsync("pg_ctl", ["-D", DataPath, "-w", "-l", Path.Combine(root.FullName, "postgres.log"),
            "-o", $"-h 127.0.0.1 -p {port}", "start"]);
        started = true;
        ConnectionString = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = port, Database = "postgres", Username = "lf_test",
            Password = password, Pooling = false, Timeout = 5
        }.ConnectionString;

        using var factory = CreateFactory();
        using var scope = factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>().Database.MigrateAsync();
    }

    public WebApplicationFactory<Program> CreateFactory() =>
        new TestApiFactory(ConnectionString);

    private sealed class TestApiFactory(string connection) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.UseSetting("ConnectionStrings:LectureFlow", connection);
        }
    }

    public async Task DisposeAsync()
    {
        if (started)
            await RunAsync("pg_ctl", ["-D", DataPath, "-w", "-m", "fast", "stop"]);
        // Directory.CreateTempSubdirectory always returns a fresh, private directory.
        root.Delete(recursive: true);
    }

    private static async Task RunAsync(string command, string[] arguments)
    {
        var start = new ProcessStartInfo(command)
        {
            UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException($"Could not start {command}.");
        // pg_ctl starts a long-lived child. Redirected output pipes can remain open on Windows.
        await process.WaitForExitAsync();
        if (process.ExitCode != 0) throw new InvalidOperationException($"{command} failed with exit code {process.ExitCode}.");
    }
}

[CollectionDefinition("PostgreSQL")]
public class DatabaseCollection : ICollectionFixture<PostgresFixture> { }
