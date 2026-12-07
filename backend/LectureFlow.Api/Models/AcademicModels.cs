namespace LectureFlow.Api.Models;

public class Professor
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
}

public class Student
{
    public int Id { get; set; }
    public Guid UserId { get; set; }
    public int BatchId { get; set; }
}

public class Batch
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Subject
{
    public int Id { get; set; }
    public int ProfessorId { get; set; }
    public required string Name { get; set; }
    public string NormalizedName { get; private set; } = null!;
}

public enum LectureStatus { Scheduled, Cancelled }

public class Lecture
{
    public int Id { get; set; }
    public int ProfessorId { get; set; }
    public int SubjectId { get; set; }
    public int BatchId { get; set; }
    public DayOfWeek DayOfWeek { get; set; }
    public TimeOnly StartTime { get; set; }
    public TimeOnly EndTime { get; set; }
    public LectureStatus Status { get; set; }
}
