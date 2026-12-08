using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LectureFlow.Api.Services;

public class LectureService(LectureFlowDbContext db)
{
    public Task<List<LectureResponse>> List(bool cancelled = false) =>
        db.Lectures.AsNoTracking().Where(l => l.Status == (cancelled ? LectureStatus.Cancelled : LectureStatus.Scheduled))
            .OrderBy(l => l.DayOfWeek).ThenBy(l => l.StartTime)
            .Select(l => new LectureResponse(l.Id, l.ProfessorId, l.SubjectId, l.BatchId, l.DayOfWeek,
                l.StartTime, l.EndTime, l.Status.ToString())).ToListAsync();

    public Task<LectureResponse?> Get(int id) => db.Lectures.AsNoTracking().Where(l => l.Id == id)
        .Select(l => new LectureResponse(l.Id, l.ProfessorId, l.SubjectId, l.BatchId, l.DayOfWeek,
            l.StartTime, l.EndTime, l.Status.ToString())).SingleOrDefaultAsync();

    public static bool Valid(LectureInput input) =>
        Enum.IsDefined(input.DayOfWeek) && input.StartTime < input.EndTime;

    public async Task<string?> ValidateResources(LectureInput input)
    {
        if (!await db.Professors.Join(db.Users, p => p.UserId, u => u.Id, (p, u) => new { p.Id, u.IsActive })
            .AnyAsync(x => x.Id == input.ProfessorId && x.IsActive))
            return "Active professor required.";
        if (!await db.Batches.AnyAsync(b => b.Id == input.BatchId && b.IsActive))
            return "Active batch required.";
        if (!await db.Subjects.AnyAsync(s => s.Id == input.SubjectId && s.ProfessorId == input.ProfessorId))
            return "Subject must belong to the selected professor.";
        return null;
    }

    public async Task<List<ScheduleConflict>> Conflicts(LectureInput input, int? excludeId = null)
    {
        var overlaps = await db.Lectures.AsNoTracking()
            .Where(l => l.Status == LectureStatus.Scheduled && l.Id != excludeId &&
                l.DayOfWeek == input.DayOfWeek && input.StartTime < l.EndTime &&
                input.EndTime > l.StartTime && (l.ProfessorId == input.ProfessorId || l.BatchId == input.BatchId))
            .ToListAsync();
        var professorName = await db.Professors.Where(p => p.Id == input.ProfessorId)
            .Join(db.Users, p => p.UserId, u => u.Id, (p, u) => u.Name).SingleAsync();
        var batchName = await db.Batches.Where(b => b.Id == input.BatchId).Select(b => b.Name).SingleAsync();
        var conflicts = new List<ScheduleConflict>();
        foreach (var item in overlaps)
        {
            if (item.ProfessorId == input.ProfessorId)
                conflicts.Add(new("ProfessorConflict", item.Id, professorName, item.DayOfWeek,
                    item.StartTime, item.EndTime, "Professor already has a lecture at this time."));
            if (item.BatchId == input.BatchId)
                conflicts.Add(new("BatchConflict", item.Id, batchName, item.DayOfWeek,
                    item.StartTime, item.EndTime, "Batch already has a lecture at this time."));
        }
        return conflicts;
    }

    public async Task<(LectureResponse? Lecture, string? Error, List<ScheduleConflict>? Conflicts)> Save(
        LectureInput input, int? id = null)
    {
        if (!Valid(input)) return (null, "Invalid weekday or lecture duration.", null);
        await using var tx = await db.Database.BeginTransactionAsync();
        // These row locks serialize scheduling with resource deactivation.
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Professors"" WHERE ""Id"" = {input.ProfessorId} FOR UPDATE");
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Batches"" WHERE ""Id"" = {input.BatchId} FOR UPDATE");
        Lecture? lecture = null;
        if (id.HasValue)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Lectures"" WHERE ""Id"" = {id.Value} FOR UPDATE");
            lecture = await db.Lectures.FindAsync(id.Value);
            if (lecture is null) return (null, "Missing", null);
            if (lecture.Status == LectureStatus.Cancelled) return (null, "Cancelled lectures cannot be edited.", null);
        }
        var resourceError = await ValidateResources(input);
        if (resourceError is not null) return (null, resourceError, null);
        var conflicts = await Conflicts(input, id);
        if (conflicts.Count > 0) return (null, null, conflicts);
        lecture ??= new Lecture();
        lecture.ProfessorId = input.ProfessorId;
        lecture.SubjectId = input.SubjectId;
        lecture.BatchId = input.BatchId;
        lecture.DayOfWeek = input.DayOfWeek;
        lecture.StartTime = input.StartTime;
        lecture.EndTime = input.EndTime;
        if (!id.HasValue) db.Lectures.Add(lecture);
        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
            return (await Get(lecture.Id), null, null);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ForeignKeyViolation })
        {
            await tx.RollbackAsync();
            return (null, "Professor, subject or batch no longer exists.", null);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.ExclusionViolation })
        {
            // A concurrent booking won the race. Retry the read after rollback.
            await tx.RollbackAsync();
            return (null, null, await Conflicts(input, id));
        }
    }

    public async Task<bool?> Cancel(int id)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Lectures"" WHERE ""Id"" = {id} FOR UPDATE");
        var lecture = await db.Lectures.FindAsync(id);
        if (lecture is null) return null;
        if (lecture.Status == LectureStatus.Cancelled) return false;
        lecture.Status = LectureStatus.Cancelled;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }
}
