using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace LectureFlow.Api.Services;

public class TimetableService(LectureFlowDbContext db)
{
    public async Task<List<TimetableEntry>> ReadAsync(
        int? professorId = null, int? batchId = null, int? subjectId = null, DayOfWeek? day = null)
    {
        var lectures = db.Lectures.AsNoTracking().Where(l => l.Status == LectureStatus.Scheduled);
        if (professorId.HasValue)
            lectures = lectures.Where(l => l.ProfessorId == professorId.Value);
        if (batchId.HasValue)
            lectures = lectures.Where(l => l.BatchId == batchId.Value);
        if (subjectId.HasValue)
            lectures = lectures.Where(l => l.SubjectId == subjectId.Value);
        if (day.HasValue)
            lectures = lectures.Where(l => l.DayOfWeek == day.Value);

        return await (
            from lecture in lectures
            join professor in db.Professors on lecture.ProfessorId equals professor.Id
            join user in db.Users on professor.UserId equals user.Id
            join subject in db.Subjects on lecture.SubjectId equals subject.Id
            join batch in db.Batches on lecture.BatchId equals batch.Id
            orderby lecture.DayOfWeek, lecture.StartTime, lecture.Id
            select new TimetableEntry(lecture.Id, professor.Id, user.Name,
                subject.Id, subject.Name, batch.Id, batch.Name,
                lecture.DayOfWeek, lecture.StartTime, lecture.EndTime)).ToListAsync();
    }

    public Task<int?> ProfessorIdAsync(Guid userId) =>
        db.Professors.Where(p => p.UserId == userId).Select(p => (int?)p.Id).SingleOrDefaultAsync();

    public Task<int?> StudentBatchAsync(Guid userId) =>
        db.Students.Where(s => s.UserId == userId).Select(s => (int?)s.BatchId).SingleOrDefaultAsync();

    public Task<StudentProfileResponse?> StudentProfileAsync(Guid userId) =>
        (from student in db.Students.AsNoTracking()
         join batch in db.Batches.AsNoTracking() on student.BatchId equals batch.Id
         where student.UserId == userId
         select new StudentProfileResponse(batch.Id, batch.Name, batch.IsActive)).SingleOrDefaultAsync();
}
