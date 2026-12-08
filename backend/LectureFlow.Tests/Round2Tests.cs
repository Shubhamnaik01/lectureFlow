using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using LectureFlow.Api.Data;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class Round2Tests(PostgresFixture database) : IDisposable
{
    private readonly WebApplicationFactory<Program> factory = database.CreateFactory();
    private const string Password = "NewStrongPassword9!";
    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private async Task<(string Email, string Password)> Seed(string role, int? batchId = null)
    {
        var email = $"{Guid.NewGuid():N}@example.test";
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var user = new ApplicationUser { Name = role + " test", Email = email, UserName = email };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, role)).Succeeded);
        if (role == Roles.Professor) db.Professors.Add(new Professor { UserId = user.Id });
        if (role == Roles.Student) db.Students.Add(new Student { UserId = user.Id, BatchId = batchId!.Value });
        await db.SaveChangesAsync();
        return (email, Password);
    }
    private static async Task<HttpResponseMessage> Write(HttpClient client, HttpMethod method, string path, object? body = null, bool csrf = true)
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
    private async Task<HttpClient> Login(string role, int? batchId = null)
    {
        var account = await Seed(role, batchId);
        var client = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(client, HttpMethod.Post, "/api/auth/login",
            new { email = account.Email, password = account.Password })).StatusCode);
        return client;
    }
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    {
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }
    private static int Id(JsonElement json) => json.GetProperty("id").GetInt32();

    [Fact]
    public async Task Account_creation_and_editing_require_dotted_email_domains()
    {
        using var admin = await Login(Roles.Admin);
        var batchResponse = await Write(admin, HttpMethod.Post, "/api/admin/batches",
            new { name = "Email test " + Guid.NewGuid().ToString("N") });
        Assert.Equal(HttpStatusCode.Created, batchResponse.StatusCode);
        var batchId = Id(await Json(batchResponse));

        var professorEmail = $"first.last+it-{Guid.NewGuid():N}@faculty.campus.example.ac.in";
        var studentEmail = $"student_name-{Guid.NewGuid():N}@students.example.edu";
        var professor = await Write(admin, HttpMethod.Post, "/api/admin/professors",
            new { name = "Professor", email = professorEmail, password = Password });
        var student = await Write(admin, HttpMethod.Post, "/api/admin/students",
            new { name = "Student", email = studentEmail, password = Password, batchId });
        Assert.Equal(HttpStatusCode.Created, professor.StatusCode);
        Assert.Equal(HttpStatusCode.Created, student.StatusCode);
        var professorId = Id(await Json(professor));
        var studentId = Id(await Json(student));

        var professorUpdatedEmail = $"prof.updated+it-{Guid.NewGuid():N}@dept.institute.edu";
        var studentUpdatedEmail = $"student.updated-{Guid.NewGuid():N}@sub.example.ac.in";
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Put,
            $"/api/admin/professors/{professorId}", new { name = "Professor", email = professorUpdatedEmail })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Put,
            $"/api/admin/students/{studentId}", new { name = "Student", email = studentUpdatedEmail })).StatusCode);

        string[] invalidEmails = ["paras@nvn", "name@example..edu", "name@.example.edu",
            "name@campus-.edu", "first..last@example.edu", "name@example.c"];
        foreach (var invalidEmail in invalidEmails)
        {
            var professorCreation = await Write(admin, HttpMethod.Post, "/api/admin/professors",
                new { name = "Invalid", email = invalidEmail, password = Password });
            var studentCreation = await Write(admin, HttpMethod.Post, "/api/admin/students",
                new { name = "Invalid", email = invalidEmail, password = Password, batchId });
            var professorEdit = await Write(admin, HttpMethod.Put, $"/api/admin/professors/{professorId}",
                new { name = "Professor", email = invalidEmail });
            var studentEdit = await Write(admin, HttpMethod.Put, $"/api/admin/students/{studentId}",
                new { name = "Student", email = invalidEmail });
            Assert.Equal(HttpStatusCode.BadRequest, professorCreation.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, studentCreation.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, professorEdit.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, studentEdit.StatusCode);
            Assert.Contains("dotted domain", await professorCreation.Content.ReadAsStringAsync());
        }

        var unchangedProfessor = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/professors/{professorId}");
        var unchangedStudent = await admin.GetFromJsonAsync<JsonElement>($"/api/admin/students/{studentId}");
        Assert.Equal(professorUpdatedEmail, unchangedProfessor.GetProperty("email").GetString());
        Assert.Equal(studentUpdatedEmail, unchangedStudent.GetProperty("email").GetString());
    }

    [Fact]
    public async Task Student_profile_shows_own_batch_even_without_lectures_and_rejects_other_roles()
    {
        using var admin = await Login(Roles.Admin);
        var name = "Empty group " + Guid.NewGuid().ToString("N");
        var batch = await Write(admin, HttpMethod.Post, "/api/admin/batches", new { name });
        Assert.Equal(HttpStatusCode.Created, batch.StatusCode);
        var batchId = Id(await Json(batch));
        using var student = await Login(Roles.Student, batchId);
        var profile = await student.GetFromJsonAsync<JsonElement>("/api/student/profile");
        Assert.Equal(batchId, profile.GetProperty("batchId").GetInt32());
        Assert.Equal(name, profile.GetProperty("batchName").GetString());
        Assert.True(profile.GetProperty("batchIsActive").GetBoolean());
        Assert.Empty((await student.GetFromJsonAsync<JsonElement>("/api/student/timetable")).EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync("/api/student/profile")).StatusCode);
        using var anonymous = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/student/profile")).StatusCode);
    }

    [Fact]
    public async Task Accounts_batches_and_password_change_enforce_roles_and_transactions()
    {
        using var admin = await Login(Roles.Admin);
        using var professor = await Login(Roles.Professor);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(professor, HttpMethod.Post, "/api/admin/batches",
            new { name = "Denied" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post, "/api/admin/batches",
            new { name = " " })).StatusCode);
        var batchName = "Group " + Guid.NewGuid().ToString("N");
        var batch = await Write(admin, HttpMethod.Post, "/api/admin/batches", new { name = batchName });
        Assert.True(batch.StatusCode == HttpStatusCode.Created, await batch.Content.ReadAsStringAsync());
        var batchId = Id(await Json(batch));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Post, "/api/admin/batches",
            new { name = batchName.ToUpperInvariant() })).StatusCode);
        var studentEmail = $"{Guid.NewGuid():N}@example.test";
        var invalid = await Write(admin, HttpMethod.Post, "/api/admin/students",
            new { name = "Student", email = studentEmail, password = Password, batchId = -1 });
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var created = await Write(admin, HttpMethod.Post, "/api/admin/students",
            new { name = "Student", email = studentEmail, password = Password, batchId });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var studentId = Id(await Json(created));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Post, "/api/admin/students",
            new { name = "Another", email = studentEmail, password = Password, batchId })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Patch, $"/api/admin/batches/{batchId}/status",
            new { isActive = false })).StatusCode);
        using var student = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(student, HttpMethod.Post, "/api/auth/login",
            new { email = studentEmail, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/student/timetable")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(student, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = "wrong", newPassword = "AnotherStrongPassword9!" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(student, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = Password, newPassword = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(student, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = Password, newPassword = "AnotherStrongPassword9!" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await student.GetAsync("/api/auth/me")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(student, HttpMethod.Post, "/api/auth/login",
            new { email = studentEmail, password = "AnotherStrongPassword9!" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await student.GetAsync("/api/student/timetable")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch, $"/api/admin/students/{studentId}/status",
            new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await student.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task Professor_subjects_and_scheduling_conflicts_are_enforced()
    {
        using var admin = await Login(Roles.Admin);
        var batch = await Write(admin, HttpMethod.Post, "/api/admin/batches",
            new { name = "Group " + Guid.NewGuid().ToString("N") });
        var batchId = Id(await Json(batch));
        var professorEmail = $"{Guid.NewGuid():N}@example.test";
        var professorResponse = await Write(admin, HttpMethod.Post, "/api/admin/professors",
            new { name = "Dr Smith", email = professorEmail, password = Password });
        Assert.True(professorResponse.StatusCode == HttpStatusCode.Created, await professorResponse.Content.ReadAsStringAsync());
        var professorId = Id(await Json(professorResponse));
        using var professor = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(professor, HttpMethod.Post, "/api/auth/login",
            new { email = professorEmail, password = Password })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(professor, HttpMethod.Post, "/api/professor/subjects",
            new { name = "Math" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(professor, HttpMethod.Post, "/api/auth/change-password",
            new { currentPassword = Password, newPassword = "AnotherStrongPassword9!" })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(professor, HttpMethod.Post, "/api/auth/login",
            new { email = professorEmail, password = "AnotherStrongPassword9!" })).StatusCode);
        var subject = await Write(professor, HttpMethod.Post, "/api/professor/subjects", new { name = "Math" });
        Assert.Equal(HttpStatusCode.Created, subject.StatusCode);
        var subjectId = Id(await Json(subject));
        Assert.Equal(HttpStatusCode.Conflict, (await Write(professor, HttpMethod.Post, "/api/professor/subjects",
            new { name = " math " })).StatusCode);
        var slot = new { professorId, subjectId, batchId, dayOfWeek = 1, startTime = "09:00:00", endTime = "10:00:00" };
        var lecture = await Write(admin, HttpMethod.Post, "/api/admin/lectures", slot);
        Assert.Equal(HttpStatusCode.Created, lecture.StatusCode);
        var lectureId = Id(await Json(lecture));
        var conflict = await Write(admin, HttpMethod.Post, "/api/admin/lectures", slot);
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal(2, (await Json(conflict)).GetProperty("conflicts").GetArrayLength());
        Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/professors/{professorId}/status", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(professor, HttpMethod.Delete,
            $"/api/professor/subjects/{subjectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/lectures/{lectureId}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Write(admin, HttpMethod.Post, "/api/admin/lectures", slot)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await professor.GetAsync("/api/professor/timetable")).StatusCode);
    }

    [Fact]
    public async Task Unauthenticated_writes_and_cross_role_access_fail()
    {
        using var anonymous = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync("/api/admin/batches")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Write(anonymous, HttpMethod.Post,
            "/api/admin/batches", new { name = "No token" }, csrf: false)).StatusCode);
        using var student = await Login(Roles.Student, await CreateBatchDirect());
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/admin/professors")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await student.GetAsync("/api/professor/subjects")).StatusCode);
    }

    private async Task<int> CreateBatchDirect()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var batch = new Batch { Name = Guid.NewGuid().ToString("N") };
        db.Batches.Add(batch);
        await db.SaveChangesAsync();
        return batch.Id;
    }

    private async Task<int> CreateStudentDirect(int batchId, bool active)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var email = $"{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { Name = "Concurrency student", Email = email, UserName = email, IsActive = active };
        Assert.True((await users.CreateAsync(user, Password)).Succeeded);
        Assert.True((await users.AddToRoleAsync(user, Roles.Student)).Succeeded);
        var student = new Student { UserId = user.Id, BatchId = batchId };
        db.Students.Add(student);
        await db.SaveChangesAsync();
        return student.Id;
    }

    private async Task WaitForLockCount(int expected)
    {
        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        while (!timeout.IsCancellationRequested)
        {
            await using var command = new NpgsqlCommand("""
                SELECT count(*) FROM pg_stat_activity
                WHERE datname = current_database() AND wait_event_type = 'Lock'
                  AND pid <> pg_backend_pid()
                """, connection);
            if ((long)(await command.ExecuteScalarAsync(timeout.Token))! >= expected) return;
            await Task.Delay(50, timeout.Token);
        }
        throw new TimeoutException($"Expected {expected} blocked database requests.");
    }

    private async Task<(bool StudentActive, bool BatchActive, int BatchId)> StudentState(int id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var state = await (from student in db.Students.AsNoTracking()
                           join user in db.Users.AsNoTracking() on student.UserId equals user.Id
                           join batch in db.Batches.AsNoTracking() on student.BatchId equals batch.Id
                           where student.Id == id
                           select new { StudentActive = user.IsActive, BatchActive = batch.IsActive, student.BatchId })
            .SingleAsync();
        return (state.StudentActive, state.BatchActive, state.BatchId);
    }

    [Fact]
    public async Task Concurrent_student_activation_transfer_and_batch_deactivation_preserve_active_batch()
    {
        using var activationAdmin = await Login(Roles.Admin);
        using var transferAdmin = await Login(Roles.Admin);
        using var batchAdmin = await Login(Roles.Admin);
        var originalBatch = await CreateBatchDirect();
        var destinationBatch = await CreateBatchDirect();
        var student = await CreateStudentDirect(originalBatch, active: false);

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("SELECT 1 FROM \"Batches\" WHERE \"Id\" = @id FOR UPDATE", connection, transaction))
        {
            command.Parameters.AddWithValue("id", originalBatch);
            await command.ExecuteNonQueryAsync();
        }
        Task<HttpResponseMessage>? activation = null;
        Task<HttpResponseMessage>? transfer = null;
        Task<HttpResponseMessage>? deactivate = null;
        var released = false;
        try
        {
            activation = Write(activationAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/status",
                new { isActive = true });
            await WaitForLockCount(1);
            transfer = Write(transferAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/batch",
                new { batchId = destinationBatch });
            await Task.WhenAny(transfer, Task.Delay(400));
            deactivate = Write(batchAdmin, HttpMethod.Patch, $"/api/admin/batches/{destinationBatch}/status",
                new { isActive = false });
            Assert.Equal(HttpStatusCode.NoContent, (await deactivate).StatusCode);
            await transaction.CommitAsync();
            released = true;
            Assert.Equal(HttpStatusCode.NoContent, (await activation).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await transfer).StatusCode);
        }
        finally
        {
            if (!released) await transaction.RollbackAsync();
        }
        var state = await StudentState(student);
        Assert.True(state.StudentActive);
        Assert.True(state.BatchActive);
        Assert.Equal(originalBatch, state.BatchId);
    }

    [Fact]
    public async Task Concurrent_student_deactivation_transfer_and_batch_deactivation_preserve_invariant()
    {
        using var statusAdmin = await Login(Roles.Admin);
        using var transferAdmin = await Login(Roles.Admin);
        using var batchAdmin = await Login(Roles.Admin);
        var originalBatch = await CreateBatchDirect();
        var destinationBatch = await CreateBatchDirect();
        var student = await CreateStudentDirect(originalBatch, active: true);
        var results = await Task.WhenAll(
            Write(statusAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/status", new { isActive = false }),
            Write(transferAdmin, HttpMethod.Patch, $"/api/admin/students/{student}/batch", new { batchId = destinationBatch }),
            Write(batchAdmin, HttpMethod.Patch, $"/api/admin/batches/{originalBatch}/status", new { isActive = false }));
        Assert.Equal(HttpStatusCode.NoContent, results[0].StatusCode);
        Assert.Equal(HttpStatusCode.OK, results[1].StatusCode);
        Assert.Contains(results[2].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
        var state = await StudentState(student);
        Assert.False(state.StudentActive && !state.BatchActive);
    }

    [Fact]
    public async Task Cancellation_wins_over_a_waiting_reschedule_of_the_same_lecture()
    {
        using var cancelAdmin = await Login(Roles.Admin);
        using var editAdmin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var batch = await CreateBatchDirect();
        var created = await Write(cancelAdmin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = professor, subjectId = subject, batchId = batch,
                dayOfWeek = 2, startTime = "09:00:00", endTime = "10:00:00" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = Id(await Json(created));

        await using var connection = new NpgsqlConnection(database.ConnectionString);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using (var command = new NpgsqlCommand("SELECT 1 FROM \"Lectures\" WHERE \"Id\" = @id FOR UPDATE", connection, transaction))
        {
            command.Parameters.AddWithValue("id", id);
            await command.ExecuteNonQueryAsync();
        }
        var released = false;
        try
        {
            var cancellation = Write(cancelAdmin, HttpMethod.Patch, $"/api/admin/lectures/{id}/cancel");
            await WaitForLockCount(1);
            var reschedule = Write(editAdmin, HttpMethod.Put, $"/api/admin/lectures/{id}",
                new { professorId = professor, subjectId = subject, batchId = batch,
                    dayOfWeek = 2, startTime = "11:00:00", endTime = "12:00:00" });
            await WaitForLockCount(2);
            await transaction.CommitAsync();
            released = true;
            Assert.Equal(HttpStatusCode.NoContent, (await cancellation).StatusCode);
            var edit = await reschedule;
            Assert.Equal(HttpStatusCode.Conflict, edit.StatusCode);
            Assert.Contains("Cancelled lectures cannot be edited", await edit.Content.ReadAsStringAsync());
        }
        finally
        {
            if (!released) await transaction.RollbackAsync();
        }
        var lecture = await cancelAdmin.GetFromJsonAsync<JsonElement>($"/api/admin/lectures/{id}");
        Assert.Equal("Cancelled", lecture.GetProperty("status").GetString());
        Assert.Equal("09:00:00", lecture.GetProperty("startTime").GetString());
    }

    [Fact]
    public async Task Concurrent_conflicting_bookings_allow_exactly_one_commit()
    {
        using var firstAdmin = await Login(Roles.Admin);
        using var secondAdmin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var otherProfessor = await CreateProfessorDirect();
        var batchA = await CreateBatchDirect();
        var batchB = await CreateBatchDirect();
        var subjectA = await CreateSubjectDirect(professor);
        var subjectB = await CreateSubjectDirect(otherProfessor);
        var sameProfessorA = new { professorId = professor, subjectId = subjectA, batchId = batchA,
            dayOfWeek = 2, startTime = "11:00:00", endTime = "12:00:00" };
        var sameProfessorB = new { professorId = professor, subjectId = subjectA, batchId = batchB,
            dayOfWeek = 2, startTime = "11:00:00", endTime = "12:00:00" };
        var results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures", sameProfessorA),
            Write(secondAdmin, HttpMethod.Post, "/api/admin/lectures", sameProfessorB));
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            results.Select(r => r.StatusCode).OrderBy(s => (int)s));

        var batchConflictA = new { professorId = professor, subjectId = subjectA, batchId = batchA,
            dayOfWeek = 3, startTime = "11:00:00", endTime = "12:00:00" };
        var batchConflictB = new { professorId = otherProfessor, subjectId = subjectB, batchId = batchA,
            dayOfWeek = 3, startTime = "11:00:00", endTime = "12:00:00" };
        results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures", batchConflictA),
            Write(secondAdmin, HttpMethod.Post, "/api/admin/lectures", batchConflictB));
        Assert.Equal(new[] { HttpStatusCode.Created, HttpStatusCode.Conflict },
            results.Select(r => r.StatusCode).OrderBy(s => (int)s));
    }

    [Theory]
    [InlineData(9, "09:00:00", "10:00:00", HttpStatusCode.Conflict)]
    [InlineData(9, "09:30:00", "09:45:00", HttpStatusCode.Conflict)]
    [InlineData(9, "08:30:00", "10:30:00", HttpStatusCode.Conflict)]
    [InlineData(9, "10:00:00", "11:00:00", HttpStatusCode.Created)]
    [InlineData(7, "09:00:00", "10:00:00", HttpStatusCode.BadRequest)]
    public async Task Lecture_intervals_and_weekdays_follow_weekly_rules(int existingHour,
        string start, string end, HttpStatusCode expected)
    {
        using var admin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var batch = await CreateBatchDirect();
        var subject = await CreateSubjectDirect(professor);
        var baseline = new { professorId = professor, subjectId = subject, batchId = batch,
            dayOfWeek = 1, startTime = "09:00:00", endTime = "10:00:00" };
        Assert.Equal(HttpStatusCode.Created,
            (await Write(admin, HttpMethod.Post, "/api/admin/lectures", baseline)).StatusCode);
        var probe = new { professorId = professor, subjectId = subject, batchId = batch,
            dayOfWeek = existingHour == 7 ? 7 : 1, startTime = start, endTime = end };
        Assert.Equal(expected, (await Write(admin, HttpMethod.Post, "/api/admin/lectures", probe)).StatusCode);
    }

    private async Task<int> CreateProfessorDirect()
    {
        var account = await Seed(Roles.Professor);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var user = (await users.FindByEmailAsync(account.Email))!;
        return await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Professors.Where(p => p.UserId == user.Id).Select(p => p.Id));
    }

    private async Task<int> CreateSubjectDirect(int professor)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var subject = new Subject { ProfessorId = professor, Name = Guid.NewGuid().ToString("N") };
        db.Subjects.Add(subject);
        await db.SaveChangesAsync();
        return subject.Id;
    }

    [Fact]
    public async Task Transfer_and_reschedule_change_personal_timetables()
    {
        using var admin = await Login(Roles.Admin);
        var firstBatch = await CreateBatchDirect();
        var secondBatch = await CreateBatchDirect();
        var professor = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var student = await Seed(Roles.Student, firstBatch);
        using var studentClient = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(studentClient, HttpMethod.Post, "/api/auth/login",
            new { email = student.Email, password = student.Password })).StatusCode);
        var firstSlot = new { professorId = professor, subjectId = subject, batchId = firstBatch,
            dayOfWeek = 4, startTime = "08:00:00", endTime = "09:00:00" };
        var secondSlot = new { professorId = professor, subjectId = subject, batchId = secondBatch,
            dayOfWeek = 4, startTime = "09:00:00", endTime = "10:00:00" };
        var created = await Write(admin, HttpMethod.Post, "/api/admin/lectures", firstSlot);
        var lectureId = Id(await Json(created));
        Assert.Single((await studentClient.GetFromJsonAsync<JsonElement>("/api/student/timetable")).EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Put,
            $"/api/admin/lectures/{lectureId}", secondSlot)).StatusCode);
        Assert.Empty((await studentClient.GetFromJsonAsync<JsonElement>("/api/student/timetable")).EnumerateArray());
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = (await users.FindByEmailAsync(student.Email))!;
        var studentId = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Students.Where(s => s.UserId == user.Id).Select(s => s.Id));
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/students/{studentId}/batch", new { batchId = secondBatch })).StatusCode);
        Assert.Single((await studentClient.GetFromJsonAsync<JsonElement>("/api/student/timetable")).EnumerateArray());
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/lectures/{lectureId}/cancel")).StatusCode);
        Assert.Empty((await studentClient.GetFromJsonAsync<JsonElement>("/api/student/timetable")).EnumerateArray());
    }

    [Fact]
    public async Task Failed_provisioning_does_not_leave_an_account()
    {
        using var admin = await Login(Roles.Admin);
        var email = $"{Guid.NewGuid():N}@example.test";
        var failed = await Write(admin, HttpMethod.Post, "/api/admin/professors",
            new { name = "Faculty", email, password = "short" });
        Assert.Equal(HttpStatusCode.BadRequest, failed.StatusCode);
        using var scope = factory.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await users.FindByEmailAsync(email));
        Assert.Equal(HttpStatusCode.Created, (await Write(admin, HttpMethod.Post, "/api/admin/professors",
            new { name = "Faculty", email, password = Password })).StatusCode);
    }

    [Fact]
    public async Task Resource_updates_and_deactivation_observe_dependencies()
    {
        using var admin = await Login(Roles.Admin);
        var batch = await Write(admin, HttpMethod.Post, "/api/admin/batches",
            new { name = "Group " + Guid.NewGuid().ToString("N") });
        var batchId = Id(await Json(batch));
        var renamed = "Renamed " + Guid.NewGuid().ToString("N");
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Put,
            $"/api/admin/batches/{batchId}", new { name = renamed, description = "Term one" })).StatusCode);
        Assert.Equal(renamed, (await admin.GetFromJsonAsync<JsonElement>(
            $"/api/admin/batches/{batchId}")).GetProperty("name").GetString());
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/batches/{batchId}/status", new { })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/batches/{batchId}/status", new { isActive = false })).StatusCode);
        var email = $"{Guid.NewGuid():N}@example.test";
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post,
            "/api/admin/students", new { name = "Student", email, password = Password, batchId })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/batches/{batchId}/status", new { isActive = true })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Write(admin, HttpMethod.Post,
            "/api/admin/students", new { name = "Student", email, password = Password, batchId })).StatusCode);
        Assert.Single((await admin.GetFromJsonAsync<JsonElement>(
            $"/api/admin/batches/{batchId}/students")).EnumerateArray());
    }

    [Fact]
    public async Task Subject_ownership_and_professor_timetable_are_private()
    {
        using var admin = await Login(Roles.Admin);
        var first = await CreateProfessorDirect();
        var second = await CreateProfessorDirect();
        var firstAccount = await ProfessorCredentials(first);
        var secondAccount = await ProfessorCredentials(second);
        using var firstClient = Client();
        using var secondClient = Client();
        Assert.Equal(HttpStatusCode.OK, (await Write(firstClient, HttpMethod.Post, "/api/auth/login",
            new { email = firstAccount.Email, password = firstAccount.Password })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await Write(secondClient, HttpMethod.Post, "/api/auth/login",
            new { email = secondAccount.Email, password = secondAccount.Password })).StatusCode);
        var owned = await Write(firstClient, HttpMethod.Post, "/api/professor/subjects", new { name = "Biology" });
        var subjectId = Id(await Json(owned));
        Assert.Equal(HttpStatusCode.NotFound, (await Write(secondClient, HttpMethod.Put,
            $"/api/professor/subjects/{subjectId}", new { name = "Stolen" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await Write(secondClient, HttpMethod.Delete,
            $"/api/professor/subjects/{subjectId}")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await Write(admin, HttpMethod.Put,
            $"/api/professor/subjects/{subjectId}", new { name = "Admin edit" })).StatusCode);
        var batch = await CreateBatchDirect();
        var scheduled = await Write(admin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = first, subjectId, batchId = batch, dayOfWeek = 5,
                startTime = "09:00:00", endTime = "10:00:00" });
        Assert.Equal(HttpStatusCode.Created, scheduled.StatusCode);
        Assert.Single((await firstClient.GetFromJsonAsync<JsonElement>("/api/professor/timetable")).EnumerateArray());
        Assert.Empty((await secondClient.GetFromJsonAsync<JsonElement>("/api/professor/timetable")).EnumerateArray());
    }

    private async Task<(string Email, string Password)> ProfessorCredentials(int id)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var email = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Professors.Where(p => p.Id == id).Join(db.Users, p => p.UserId, u => u.Id, (p, u) => u.Email!));
        return (email, Password);
    }

    [Fact]
    public async Task Concurrent_nonconflicting_bookings_both_succeed()
    {
        using var firstAdmin = await Login(Roles.Admin);
        using var secondAdmin = await Login(Roles.Admin);
        var firstProfessor = await CreateProfessorDirect();
        var secondProfessor = await CreateProfessorDirect();
        var firstBatch = await CreateBatchDirect();
        var secondBatch = await CreateBatchDirect();
        var firstSubject = await CreateSubjectDirect(firstProfessor);
        var secondSubject = await CreateSubjectDirect(secondProfessor);
        var results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = firstProfessor, subjectId = firstSubject, batchId = firstBatch,
                    dayOfWeek = 2, startTime = "08:00:00", endTime = "09:00:00" }),
            Write(secondAdmin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = secondProfessor, subjectId = secondSubject, batchId = secondBatch,
                    dayOfWeek = 2, startTime = "08:00:00", endTime = "09:00:00" }));
        Assert.All(results, result => Assert.Equal(HttpStatusCode.Created, result.StatusCode));
    }

    [Fact]
    public async Task Concurrent_professor_deactivation_preserves_booking_invariant()
    {
        using var firstAdmin = await Login(Roles.Admin);
        using var secondAdmin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var batch = await CreateBatchDirect();
        var results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = professor, subjectId = subject, batchId = batch,
                    dayOfWeek = 6, startTime = "09:00:00", endTime = "10:00:00" }),
            Write(secondAdmin, HttpMethod.Patch, $"/api/admin/professors/{professor}/status",
                new { isActive = false }));
        Assert.Contains(results[0].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest });
        Assert.Contains(results[1].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var active = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Professors.Where(p => p.Id == professor)
                .Join(db.Users, p => p.UserId, u => u.Id, (p, u) => u.IsActive));
        var booked = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
            db.Lectures.Where(l => l.ProfessorId == professor && l.Status == LectureStatus.Scheduled));
        Assert.False(booked && !active);
    }

    [Fact]
    public async Task Concurrent_batch_deactivation_preserves_booking_invariant()
    {
        using var firstAdmin = await Login(Roles.Admin);
        using var secondAdmin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var batch = await CreateBatchDirect();
        var results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures",
                new { professorId = professor, subjectId = subject, batchId = batch,
                    dayOfWeek = 0, startTime = "09:00:00", endTime = "10:00:00" }),
            Write(secondAdmin, HttpMethod.Patch, $"/api/admin/batches/{batch}/status",
                new { isActive = false }));
        Assert.Contains(results[0].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.BadRequest });
        Assert.Contains(results[1].StatusCode, new[] { HttpStatusCode.NoContent, HttpStatusCode.Conflict });
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<LectureFlowDbContext>();
        var active = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.SingleAsync(
            db.Batches.Where(b => b.Id == batch).Select(b => b.IsActive));
        var booked = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions.AnyAsync(
            db.Lectures.Where(l => l.BatchId == batch && l.Status == LectureStatus.Scheduled));
        Assert.False(booked && !active);
    }

    [Fact]
    public async Task Concurrent_reschedules_allow_only_one_shared_professor_slot()
    {
        using var firstAdmin = await Login(Roles.Admin);
        using var secondAdmin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var firstBatch = await CreateBatchDirect();
        var secondBatch = await CreateBatchDirect();
        var first = await Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = professor, subjectId = subject, batchId = firstBatch,
                dayOfWeek = 1, startTime = "08:00:00", endTime = "09:00:00" });
        var second = await Write(firstAdmin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = professor, subjectId = subject, batchId = secondBatch,
                dayOfWeek = 1, startTime = "10:00:00", endTime = "11:00:00" });
        var firstId = Id(await Json(first));
        var secondId = Id(await Json(second));
        var results = await Task.WhenAll(
            Write(firstAdmin, HttpMethod.Put, $"/api/admin/lectures/{firstId}",
                new { professorId = professor, subjectId = subject, batchId = firstBatch,
                    dayOfWeek = 1, startTime = "12:00:00", endTime = "13:00:00" }),
            Write(secondAdmin, HttpMethod.Put, $"/api/admin/lectures/{secondId}",
                new { professorId = professor, subjectId = subject, batchId = secondBatch,
                    dayOfWeek = 1, startTime = "12:00:00", endTime = "13:00:00" }));
        Assert.Equal(new[] { HttpStatusCode.OK, HttpStatusCode.Conflict },
            results.Select(r => r.StatusCode).OrderBy(s => (int)s));
    }

    [Fact]
    public async Task Scheduling_validates_resources_duration_and_self_edit()
    {
        using var admin = await Login(Roles.Admin);
        var professor = await CreateProfessorDirect();
        var other = await CreateProfessorDirect();
        var subject = await CreateSubjectDirect(professor);
        var otherSubject = await CreateSubjectDirect(other);
        var batch = await CreateBatchDirect();
        var valid = new { professorId = professor, subjectId = subject, batchId = batch,
            dayOfWeek = 3, startTime = "13:00:00", endTime = "14:00:00" };
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = professor, subjectId = subject, batchId = batch,
                dayOfWeek = 3, startTime = "14:00:00", endTime = "13:00:00" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post, "/api/admin/lectures",
            new { professorId = professor, subjectId = otherSubject, batchId = batch,
                dayOfWeek = 3, startTime = "13:00:00", endTime = "14:00:00" })).StatusCode);
        var created = await Write(admin, HttpMethod.Post, "/api/admin/lectures", valid);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = Id(await Json(created));
        Assert.Equal(HttpStatusCode.OK, (await Write(admin, HttpMethod.Put,
            $"/api/admin/lectures/{id}", valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/lectures/{id}/cancel")).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await Write(admin, HttpMethod.Put,
            $"/api/admin/lectures/{id}", valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/professors/{professor}/status", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post,
            "/api/admin/lectures", valid)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Write(admin, HttpMethod.Patch,
            $"/api/admin/batches/{batch}/status", new { isActive = false })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await Write(admin, HttpMethod.Post,
            "/api/admin/lectures", valid)).StatusCode);
    }

    public void Dispose() => factory.Dispose();
}
