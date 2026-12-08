using LectureFlow.Api.Data;
using LectureFlow.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Xunit;

namespace LectureFlow.Tests;

[Collection("PostgreSQL")]
public class DatabaseTests(PostgresFixture fixture) : IDisposable
{
    private readonly LectureFlowDbContext db = new(new DbContextOptionsBuilder<LectureFlowDbContext>()
        .UseNpgsql(fixture.ConnectionString).Options);

    private async Task<Professor> ProfessorAsync()
    {
        var id = Guid.NewGuid();
        string email = $"{id:N}@example.test";
        db.Users.Add(new ApplicationUser
        {
            Id = id, Name = "Faculty", Email = email, NormalizedEmail = email.ToUpperInvariant(),
            UserName = email, NormalizedUserName = email.ToUpperInvariant()
        });
        var professor = new Professor { UserId = id };
        db.Professors.Add(professor);
        await db.SaveChangesAsync();
        return professor;
    }

    private async Task AssertConstraint(string sqlState)
    {
        var exception = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Equal(sqlState, Assert.IsType<PostgresException>(exception.InnerException).SqlState);
    }

    [Fact]
    public async Task Subject_uniqueness_is_normalized_and_scoped_to_professor()
    {
        var first = await ProfessorAsync();
        var second = await ProfessorAsync();
        db.Subjects.AddRange(new Subject { ProfessorId = first.Id, Name = " Algebra " },
            new Subject { ProfessorId = second.Id, Name = "Algebra" });
        await db.SaveChangesAsync();
        db.Subjects.Add(new Subject { ProfessorId = first.Id, Name = "ALGEBRA" });
        await AssertConstraint(PostgresErrorCodes.UniqueViolation);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("wrong owner")]
    [InlineData("zero duration")]
    [InlineData("reversed duration")]
    [InlineData("invalid day")]
    [InlineData("invalid status")]
    [InlineData("missing batch")]
    public async Task Lecture_integrity_is_enforced_by_postgres(string scenario)
    {
        var professor = await ProfessorAsync();
        var batch = new Batch { Name = $"Batch A {Guid.NewGuid():N}" };
        var subject = new Subject { ProfessorId = professor.Id, Name = "Physics" };
        db.AddRange(batch, subject);
        await db.SaveChangesAsync();
        var lecture = new Lecture
        {
            ProfessorId = professor.Id, SubjectId = subject.Id, BatchId = batch.Id,
            DayOfWeek = DayOfWeek.Monday, StartTime = new TimeOnly(9, 0), EndTime = new TimeOnly(10, 0)
        };
        var expected = PostgresErrorCodes.CheckViolation;
        switch (scenario)
        {
            case "wrong owner":
                lecture.ProfessorId = (await ProfessorAsync()).Id;
                expected = PostgresErrorCodes.ForeignKeyViolation;
                break;
            case "zero duration": lecture.EndTime = lecture.StartTime; break;
            case "reversed duration": lecture.EndTime = new TimeOnly(8, 0); break;
            case "invalid day": lecture.DayOfWeek = (DayOfWeek)7; break;
            case "invalid status": lecture.Status = (LectureStatus)42; break;
            case "missing batch":
                lecture.BatchId = -1;
                expected = PostgresErrorCodes.ForeignKeyViolation;
                break;
        }
        db.Lectures.Add(lecture);
        if (scenario == "valid")
        {
            await db.SaveChangesAsync();
            Assert.Equal(lecture.StartTime, await db.Lectures.Where(l => l.Id == lecture.Id).Select(l => l.StartTime).SingleAsync());
        }
        else await AssertConstraint(expected);
    }

    [Fact]
    public async Task A_user_has_at_most_one_professor_profile()
    {
        var professor = await ProfessorAsync();
        db.ChangeTracker.Clear();
        db.Professors.Add(new Professor { UserId = professor.UserId });
        await AssertConstraint(PostgresErrorCodes.UniqueViolation);
    }

    [Fact]
    public async Task Cannot_delete_a_batch_with_students()
    {
        var batch = new Batch { Name = $"Cohort {Guid.NewGuid():N}" };
        var email = $"{Guid.NewGuid():N}@example.test";
        var user = new ApplicationUser { Name = "Student", Email = email, NormalizedEmail = email.ToUpperInvariant() };
        db.AddRange(batch, user);
        await db.SaveChangesAsync();
        db.Students.Add(new Student { UserId = user.Id, BatchId = batch.Id });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        db.Batches.Remove(batch);
        await AssertConstraint(PostgresErrorCodes.ForeignKeyViolation);
    }

    public void Dispose() => db.Dispose();
}
