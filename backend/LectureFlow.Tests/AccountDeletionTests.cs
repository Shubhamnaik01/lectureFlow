using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LectureFlow.Api.Data;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class AccountDeletionTests(PostgresFixture database) : IDisposable
{
    private readonly WebApplicationFactory<Program> factory = database.CreateFactory();
    private const string Password = "NewStrongPassword9!";

    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> Write(HttpClient client, HttpMethod method,
        string path, object? body = null, bool csrf = true)
    {
        using var request = new HttpRequestMessage(method, path);
        if (csrf)
        {
            var token = await client.GetFromJsonAsync<JsonElement>("/api/auth/csrf");
            request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("requestToken").GetString());
        }
        if (body is not null) request.Content = JsonContent.Create(body);
        return await client.SendAsync(request);
    }

    private async Task<(HttpClient Client, string Email)> Login(string role, int? batchId = null)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        using (var scope = factory.Services.CreateScope())
        {
            var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
            var user = new ApplicationUser { Name = role, Email = email, UserName = email };
            Assert.True((await users.CreateAsync(user, Password)).Succeeded);
            Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
            if (role == Roles.Professor) db.Professors.Add(new Professor { UserId = user.Id });
            if (role == Roles.Student) db.Students.Add(new Student { UserId = user.Id, BatchId = batchId!.Value });
            await db.SaveChangesAsync();
        }
        var client = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(client, HttpMethod.Post, "/api/auth/login",
            new { email, password = Password })).StatusCode);
        return (client, email);
    }

    private static async Task<int> Id(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
    }

    private async Task<int> Batch(HttpClient admin) => await Id(await Write(admin, HttpMethod.Post,
        "/api/admin/batches", new { name = $"Delete test {Guid.NewGuid():N}" }));

    private async Task<(int Id, string Email)> Professor(HttpClient admin)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var id = await Id(await Write(admin, HttpMethod.Post, "/api/admin/professors",
            new { name = "Faculty", email, password = Password }));
        return (id, email);
    }

    private async Task<(int Id, string Email)> Student(HttpClient admin, int batchId)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        var id = await Id(await Write(admin, HttpMethod.Post, "/api/admin/students",
            new { name = "Learner", email, password = Password, batchId }));
        return (id, email);
    }

    [Fact]
    public async Task Deleting_unused_professor_removes_subjects_and_user_and_allows_email_reuse()
    {
        var (admin, _) = await Login(Roles.Admin);
        using (admin)
        {
            var (id, email) = await Professor(admin);
            var (other, _) = await Professor(admin);
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                db.Subjects.Add(new Subject { ProfessorId = id, Name = "Unused subject" });
                await db.SaveChangesAsync();
            }
            Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Delete,
                $"/api/admin/professors/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/admin/professors/{id}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/professors/{other}")).StatusCode);
            using var verificationScope = factory.Services.CreateScope();
            var verificationDb = verificationScope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
            var users = verificationScope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
            Assert.False(await verificationDb.Subjects.AnyAsync(s => s.ProfessorId == id));
            Assert.Null(await users.FindByEmailAsync(email));
            Assert.Equal(HttpStatusCode.Created, (await Write(admin, HttpMethod.Post,
                "/api/admin/professors", new { name = "Replacement", email, password = Password })).StatusCode);
        }
    }

    [Fact]
    public async Task Student_deletion_preserves_batch_and_lectures_and_invalidates_session()
    {
        var (admin, _) = await Login(Roles.Admin);
        using (admin)
        {
            var batch = await Batch(admin);
            var (studentId, email) = await Student(admin, batch);
            var (otherStudentId, _) = await Student(admin, batch);
            var (professor, _) = await Professor(admin);
            int subject;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                var item = new Subject { ProfessorId = professor, Name = "Mathematics" };
                db.Subjects.Add(item);
                await db.SaveChangesAsync();
                subject = item.Id;
            }
            var lecture = await Id(await Write(admin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = professor, subjectId = subject, batchId = batch,
                    dayOfWeek = 2, startTime = "09:00:00", endTime = "10:00:00" }));
            using var deletedClient = Client();
            Assert.Equal(HttpStatusCode.OK, (await Write(deletedClient, HttpMethod.Post, "/api/auth/login",
                new { email, password = Password })).StatusCode);
            Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Delete,
                $"/api/admin/students/{studentId}")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await deletedClient.GetAsync("/api/auth/me")).StatusCode);
            using var newClient = Client();
            Assert.Equal(HttpStatusCode.Unauthorized, (await Write(newClient, HttpMethod.Post,
                "/api/auth/login", new { email, password = Password })).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/students/{otherStudentId}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/batches/{batch}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/lectures/{lecture}")).StatusCode);
            Assert.Equal(HttpStatusCode.Created, (await Write(admin, HttpMethod.Post, "/api/admin/students",
                new { name = "Replacement", email, password = Password, batchId = batch })).StatusCode);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Professor_with_scheduled_or_cancelled_lecture_cannot_be_deleted(bool cancel)
    {
        var (admin, _) = await Login(Roles.Admin);
        using (admin)
        {
            var batch = await Batch(admin);
            var (professor, _) = await Professor(admin);
            int subject;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                var item = new Subject { ProfessorId = professor, Name = "History" };
                db.Subjects.Add(item);
                await db.SaveChangesAsync();
                subject = item.Id;
            }
            var lecture = await Id(await Write(admin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = professor, subjectId = subject, batchId = batch,
                    dayOfWeek = 3, startTime = "11:00:00", endTime = "12:00:00" }));
            if (cancel) Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
                $"/api/admin/lectures/{lecture}/cancel")).StatusCode);
            var result = await Write(admin, HttpMethod.Delete, $"/api/admin/professors/{professor}");
            Assert.Equal(HttpStatusCode.Conflict, result.StatusCode);
            Assert.Contains("lecture history", await result.Content.ReadAsStringAsync());
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/professors/{professor}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/lectures/{lecture}")).StatusCode);
        }
    }

    [Fact]
    public async Task Missing_forbidden_unauthenticated_and_missing_csrf_are_rejected()
    {
        var (admin, _) = await Login(Roles.Admin);
        using (admin)
        {
            var batch = await Batch(admin);
            var (professor, _) = await Professor(admin);
            var (student, _) = await Student(admin, batch);
            Assert.Equal(HttpStatusCode.NotFound, (await Write(admin, HttpMethod.Delete,
                "/api/admin/professors/2147483647")).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await Write(admin, HttpMethod.Delete,
                "/api/admin/students/2147483647")).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Delete,
                $"/api/admin/professors/{professor}", csrf: false)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Delete,
                $"/api/admin/students/{student}", csrf: false)).StatusCode);
            var (professorClient, _) = await Login(Roles.Professor);
            var (studentClient, _) = await Login(Roles.Student, batch);
            using (professorClient) using (studentClient) using (var anonymous = Client())
            {
                foreach (var path in new[] { $"/api/admin/professors/{professor}", $"/api/admin/students/{student}" })
                {
                    Assert.Equal(HttpStatusCode.Forbidden, (await Write(professorClient, HttpMethod.Delete, path)).StatusCode);
                    Assert.Equal(HttpStatusCode.Forbidden, (await Write(studentClient, HttpMethod.Delete, path)).StatusCode);
                    Assert.Equal(HttpStatusCode.Unauthorized, (await Write(anonymous, HttpMethod.Delete, path)).StatusCode);
                }
            }
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/professors/{professor}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync($"/api/admin/students/{student}")).StatusCode);
        }
    }

    [Fact]
    public async Task Admin_role_is_never_deleted_through_a_professor_profile()
    {
        var (admin, email) = await Login(Roles.Admin);
        using (admin)
        {
            int profile;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
                var user = (await users.FindByEmailAsync(email))!;
                var item = new Professor { UserId = user.Id };
                db.Professors.Add(item);
                await db.SaveChangesAsync();
                profile = item.Id;
            }
            Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Delete,
                $"/api/admin/professors/{profile}")).StatusCode);
            Assert.Equal(HttpStatusCode.OK, (await admin.GetAsync("/api/auth/me")).StatusCode);
        }
    }

    [Fact]
    public async Task Concurrent_professor_delete_and_booking_leave_consistent_history()
    {
        var (admin, _) = await Login(Roles.Admin);
        var (secondAdmin, _) = await Login(Roles.Admin);
        using (admin) using (secondAdmin)
        {
            var batch = await Batch(admin);
            var (professor, _) = await Professor(admin);
            int subject;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                var item = new Subject { ProfessorId = professor, Name = "Concurrent subject" };
                db.Subjects.Add(item);
                await db.SaveChangesAsync();
                subject = item.Id;
            }
            var results = await Task.WhenAll(
                Write(admin, HttpMethod.Delete, $"/api/admin/professors/{professor}"),
                Write(secondAdmin, HttpMethod.Post, "/api/admin/lectures",
                    new { professorId = professor, subjectId = subject, batchId = batch,
                        dayOfWeek = 4, startTime = "13:00:00", endTime = "14:00:00" }));
            Assert.Contains(results[0].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
            Assert.Contains(results[1].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest });
            using var verificationScope = factory.Services.CreateScope();
            var verificationDb = verificationScope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
            var exists = await verificationDb.Professors.AnyAsync(p => p.Id == professor);
            var booked = await verificationDb.Lectures.AnyAsync(l => l.ProfessorId == professor);
            Assert.False(booked && !exists);
            Assert.Equal(results[0].StatusCode == HttpStatusCode.NoContent, !exists);
        }
    }

    [Fact]
    public async Task Concurrent_student_delete_transfer_and_status_do_not_return_server_errors()
    {
        var (admin, _) = await Login(Roles.Admin);
        var (secondAdmin, _) = await Login(Roles.Admin);
        var (thirdAdmin, _) = await Login(Roles.Admin);
        using (admin) using (secondAdmin) using (thirdAdmin)
        {
            var firstBatch = await Batch(admin);
            var secondBatch = await Batch(admin);
            var (student, _) = await Student(admin, firstBatch);
            var results = await Task.WhenAll(
                Write(admin, HttpMethod.Delete, $"/api/admin/students/{student}"),
                Write(secondAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/batch",
                    new { batchId = secondBatch }),
                Write(thirdAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/status",
                    new { isActive = false }));
            Assert.Equal(HttpStatusCode.NoContent, results[0].StatusCode);
            Assert.Contains(results[1].StatusCode, new[] { HttpStatusCode.OK, HttpStatusCode.NotFound });
            Assert.Contains(results[2].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.NotFound });
            Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/admin/students/{student}")).StatusCode);
        }
    }

    [Fact]
    public async Task Concurrent_professor_deletion_subject_creation_and_account_update_are_safe()
    {
        var (admin, _) = await Login(Roles.Admin);
        var (otherAdmin, _) = await Login(Roles.Admin);
        var (professorClient, email) = await Login(Roles.Professor);
        using (admin) using (otherAdmin) using (professorClient)
        {
            int professorId;
            using (var scope = factory.Services.CreateScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
                professorId = await db.Professors.Join(db.Users, p => p.UserId, u => u.Id,
                    (p, u) => new { p.Id, u.Email }).Where(x => x.Email == email)
                    .Select(x => x.Id).SingleAsync();
            }
            var results = await Task.WhenAll(
                Write(admin, HttpMethod.Delete, $"/api/admin/professors/{professorId}"),
                Write(professorClient, HttpMethod.Post, "/api/professor/subjects",
                    new { name = "Concurrent subject" }),
                Write(otherAdmin, HttpMethod.Put, $"/api/admin/professors/{professorId}",
                    new { name = "Updated faculty", email }));
            Assert.Equal(HttpStatusCode.NoContent, results[0].StatusCode);
            Assert.Contains(results[1].StatusCode,
                new[] { HttpStatusCode.Created, HttpStatusCode.NotFound, HttpStatusCode.Unauthorized });
            Assert.Contains(results[2].StatusCode,
                new[] { HttpStatusCode.OK, HttpStatusCode.NotFound, HttpStatusCode.Conflict });
            Assert.Equal(HttpStatusCode.Unauthorized, (await professorClient.GetAsync("/api/auth/me")).StatusCode);
            using var newClient = Client();
            Assert.Equal(HttpStatusCode.Unauthorized, (await Write(newClient, HttpMethod.Post,
                "/api/auth/login", new { email, password = Password })).StatusCode);
            using var verificationScope = factory.Services.CreateScope();
            var verificationDb = verificationScope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
            Assert.False(await verificationDb.Subjects.AnyAsync(s => s.ProfessorId == professorId));
        }
    }

    public void Dispose() => factory.Dispose();
}
