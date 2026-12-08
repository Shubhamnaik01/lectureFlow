namespace LectureFlow.Api.DTOs;

public record TimetableEntry(
    int Id, int ProfessorId, string ProfessorName,
    int SubjectId, string SubjectName, int BatchId, string BatchName,
    DayOfWeek DayOfWeek, TimeOnly StartTime, TimeOnly EndTime);

public record StudentProfileResponse(int BatchId, string BatchName, bool BatchIsActive);
