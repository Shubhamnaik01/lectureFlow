using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace LectureFlow.Api.Data;

public class LectureFlowDbContext(DbContextOptions<LectureFlowDbContext> options)
    : IdentityDbContext<ApplicationUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Professor> Professors => Set<Professor>();
    public DbSet<Student> Students => Set<Student>();
    public DbSet<Batch> Batches => Set<Batch>();
    public DbSet<Subject> Subjects => Set<Subject>();
    public DbSet<Lecture> Lectures => Set<Lecture>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        base.OnModelCreating(model);
        var user = model.Entity<ApplicationUser>();
        user.Property(u => u.Name).HasMaxLength(120);
        user.Property(u => u.Email).IsRequired();
        user.Property(u => u.NormalizedEmail).IsRequired();
        user.HasIndex(u => u.NormalizedEmail).IsUnique();

        model.Entity<IdentityRole<Guid>>().HasData(
            Role("ce779f9a-be83-4edf-b320-045ebf6261cd", Models.Roles.Admin),
            Role("e686cbd6-13b0-4fed-ac5e-5f1324fa8df7", Models.Roles.Professor),
            Role("ce194b62-ef52-419f-9d0d-cffef3dbe7e3", Models.Roles.Student));

        model.Entity<Professor>().HasOne<ApplicationUser>().WithOne()
            .HasForeignKey<Professor>(p => p.UserId).OnDelete(DeleteBehavior.Restrict);
        var student = model.Entity<Student>();
        student.HasOne<ApplicationUser>().WithOne()
            .HasForeignKey<Student>(s => s.UserId).OnDelete(DeleteBehavior.Restrict);
        student.HasOne<Batch>().WithMany().HasForeignKey(s => s.BatchId).OnDelete(DeleteBehavior.Restrict);

        var batch = model.Entity<Batch>();
        batch.Property(b => b.Name).HasMaxLength(100);
        batch.Property<string>("NormalizedName").HasComputedColumnSql("""lower(btrim("Name"))""", stored: true);
        batch.HasIndex("NormalizedName").IsUnique();
        batch.Property(b => b.Description).HasMaxLength(500);
        batch.ToTable(t => t.HasCheckConstraint("CK_Batch_Name", """btrim("Name") <> ''"""));

        var subject = model.Entity<Subject>();
        subject.Property(s => s.Name).HasMaxLength(150);
        subject.Property(s => s.NormalizedName).HasComputedColumnSql("""lower(btrim("Name"))""", stored: true);
        subject.HasIndex(s => new { s.ProfessorId, s.NormalizedName }).IsUnique();
        subject.ToTable(t => t.HasCheckConstraint("CK_Subject_Name", """btrim("Name") <> ''"""));
        subject.HasOne<Professor>().WithMany().HasForeignKey(s => s.ProfessorId).OnDelete(DeleteBehavior.Restrict);
        subject.HasAlternateKey(s => new { s.ProfessorId, s.Id });

        var lecture = model.Entity<Lecture>();
        lecture.HasOne<Subject>().WithMany().HasForeignKey(l => new { l.ProfessorId, l.SubjectId })
            .HasPrincipalKey(s => new { s.ProfessorId, s.Id }).OnDelete(DeleteBehavior.Restrict);
        lecture.HasOne<Batch>().WithMany().HasForeignKey(l => l.BatchId).OnDelete(DeleteBehavior.Restrict);
        lecture.HasIndex(l => new { l.ProfessorId, l.DayOfWeek, l.StartTime });
        lecture.HasIndex(l => new { l.BatchId, l.DayOfWeek, l.StartTime });
        lecture.ToTable(t =>
        {
            t.HasCheckConstraint("CK_Lecture_Duration", "\"StartTime\" < \"EndTime\"");
            t.HasCheckConstraint("CK_Lecture_Day", "\"DayOfWeek\" BETWEEN 0 AND 6");
            t.HasCheckConstraint("CK_Lecture_Status", "\"Status\" IN (0, 1)");
        });
    }

    private static IdentityRole<Guid> Role(string id, string name) =>
        new() { Id = Guid.Parse(id), Name = name, NormalizedName = name.ToUpperInvariant(), ConcurrencyStamp = id };
}
