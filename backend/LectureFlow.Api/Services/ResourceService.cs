using LectureFlow.Api.Data;
using LectureFlow.Api.DTOs;
using LectureFlow.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace LectureFlow.Api.Services;

public class ResourceService(LectureFlowDbContext db, UserManager<ApplicationUser> users)
{
    public static bool Valid(string? value) => !string.IsNullOrWhiteSpace(value);
    public static bool Duplicate(DbUpdateException error) =>
        error.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation };

    public Task<List<BatchResponse>> Batches() => db.Batches.AsNoTracking().OrderBy(b => b.Name)
        .Select(b => new BatchResponse(b.Id, b.Name, b.Description, b.IsActive)).ToListAsync();
    public Task<BatchResponse?> Batch(int id) => db.Batches.AsNoTracking().Where(b => b.Id == id)
        .Select(b => new BatchResponse(b.Id, b.Name, b.Description, b.IsActive)).SingleOrDefaultAsync();
    public Task<List<StudentResponse>> BatchStudents(int id) => db.Students.AsNoTracking().Where(s => s.BatchId == id).Join(db.Users.AsNoTracking(), s => s.UserId, u => u.Id, (s, u) => new StudentResponse(s.Id, u.Name, u.Email!, u.IsActive, s.BatchId)).ToListAsync();

    public async Task<BatchResponse> CreateBatch(BatchInput input)
    {
        var batch = new Batch { Name = input.Name.Trim(), Description = input.Description?.Trim() };
        db.Batches.Add(batch);
        await db.SaveChangesAsync();
        return new(batch.Id, batch.Name, batch.Description, batch.IsActive);
    }

    public async Task<BatchResponse?> UpdateBatch(int id, BatchInput input)
    {
        var batch = await db.Batches.FindAsync(id);
        if (batch is null) return null;
        batch.Name = input.Name.Trim();
        batch.Description = input.Description?.Trim();
        await db.SaveChangesAsync();
        return new(batch.Id, batch.Name, batch.Description, batch.IsActive);
    }

    public async Task<bool?> SetBatchStatus(int id, bool active)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Batches"" WHERE ""Id"" = {id} FOR UPDATE");
        var batch = await db.Batches.FindAsync(id);
        if (batch is null) return null;
        if (!active && (await (from student in db.Students
                join user in db.Users on student.UserId equals user.Id
                where student.BatchId == id && user.IsActive select student.Id).AnyAsync()
            || await db.Lectures.AnyAsync(l => l.BatchId == id && l.Status == LectureStatus.Scheduled)))
            return false;
        batch.IsActive = active;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return true;
    }

    private IQueryable<ProfessorResponse> ProfessorsQuery() =>
        from professor in db.Professors.AsNoTracking()
        join user in db.Users.AsNoTracking() on professor.UserId equals user.Id
        orderby user.Name
        select new ProfessorResponse(professor.Id, user.Name, user.Email!, user.IsActive);
    private IQueryable<StudentResponse> StudentsQuery() =>
        from student in db.Students.AsNoTracking()
        join user in db.Users.AsNoTracking() on student.UserId equals user.Id
        orderby user.Name
        select new StudentResponse(student.Id, user.Name, user.Email!, user.IsActive, student.BatchId);
    public Task<List<ProfessorResponse>> Professors() => ProfessorsQuery().ToListAsync();
    public Task<ProfessorResponse?> Professor(int id) =>
        (from professor in db.Professors.AsNoTracking()
         join user in db.Users.AsNoTracking() on professor.UserId equals user.Id
         where professor.Id == id
         select new ProfessorResponse(professor.Id, user.Name, user.Email!, user.IsActive)).SingleOrDefaultAsync();
    public Task<List<StudentResponse>> Students() => StudentsQuery().ToListAsync();
    public Task<StudentResponse?> Student(int id) =>
        (from student in db.Students.AsNoTracking()
         join user in db.Users.AsNoTracking() on student.UserId equals user.Id
         where student.Id == id
         select new StudentResponse(student.Id, user.Name, user.Email!, user.IsActive, student.BatchId)).SingleOrDefaultAsync();
    public Task<List<SubjectResponse>> ProfessorSubjects(int id) =>
        db.Subjects.AsNoTracking().Where(s => s.ProfessorId == id).OrderBy(s => s.Name)
            .Select(s => new SubjectResponse(s.Id, s.ProfessorId, s.Name)).ToListAsync();
    public Task<bool> ActiveBatch(int id) => db.Batches.AnyAsync(b => b.Id == id && b.IsActive);

    public async Task<(int? Id, string? Error)> CreateAccount(AccountInput input, string role, int? batchId = null)
    {
        if (await users.FindByEmailAsync(input.Email.Trim()) is not null) return (null, "Email already exists.");
        await using var tx = await db.Database.BeginTransactionAsync();
        if (batchId.HasValue)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Batches"" WHERE ""Id"" = {batchId.Value} FOR UPDATE");
            if (!await ActiveBatch(batchId.Value)) return (null, "Active batch required.");
        }
        var user = new ApplicationUser { Name = input.Name.Trim(), Email = input.Email.Trim(), UserName = input.Email.Trim(),
            MustChangePassword = true };
        IdentityResult result;
        try { result = await users.CreateAsync(user, input.Password); }
        catch (DbUpdateException error) when (Duplicate(error)) { return (null, "Email already exists."); }
        if (!result.Succeeded) return (null, string.Join(" ", result.Errors.Select(e => e.Description)));
        result = await users.AddToRoleAsync(user, role);
        if (!result.Succeeded) return (null, "Account provisioning failed.");
        if (role == Roles.Professor) db.Professors.Add(new Professor { UserId = user.Id });
        else db.Students.Add(new Student { UserId = user.Id, BatchId = batchId!.Value });
        try
        {
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        catch (DbUpdateException error) when (Duplicate(error)) { return (null, "Email already exists."); }
        var id = role == Roles.Professor
            ? await db.Professors.Where(p => p.UserId == user.Id).Select(p => p.Id).SingleAsync()
            : await db.Students.Where(s => s.UserId == user.Id).Select(s => s.Id).SingleAsync();
        return (id, null);
    }

    public async Task<string?> UpdateAccount(int id, string role, AccountUpdate input)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockProfile(id, role);
        var userId = role == Roles.Professor
            ? await db.Professors.Where(p => p.Id == id).Select(p => (Guid?)p.UserId).SingleOrDefaultAsync()
            : await db.Students.Where(s => s.Id == id).Select(s => (Guid?)s.UserId).SingleOrDefaultAsync();
        if (userId is null) return "Missing";
        await LockUser(userId.Value);
        var user = await users.FindByIdAsync(userId.Value.ToString());
        if (user is null) return "Missing";
        var email = input.Email.Trim();
        var existing = await users.FindByEmailAsync(email);
        if (existing is not null && existing.Id != user.Id) return "Email already exists.";
        user.Name = input.Name.Trim();
        user.Email = email;
        user.UserName = email;
        IdentityResult result;
        try { result = await users.UpdateAsync(user); }
        catch (DbUpdateException error) when (Duplicate(error)) { return "Email already exists."; }
        if (!result.Succeeded) return string.Join(" ", result.Errors.Select(e => e.Description));
        await tx.CommitAsync();
        return null;
    }

    public async Task<bool?> SetAccountStatus(int id, string role, bool active)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        // Profile, then Identity user, is the common order for update, status and deletion.
        await LockProfile(id, role);
        var userId = role == Roles.Professor
            ? await db.Professors.Where(p => p.Id == id).Select(p => (Guid?)p.UserId).SingleOrDefaultAsync()
            : await db.Students.Where(s => s.Id == id).Select(s => (Guid?)s.UserId).SingleOrDefaultAsync();
        if (userId is null) return null;
        await LockUser(userId.Value);
        if (role == Roles.Professor && !active &&
            await db.Lectures.AnyAsync(l => l.ProfessorId == id && l.Status == LectureStatus.Scheduled))
            return false;
        var user = await users.FindByIdAsync(userId.Value.ToString());
        if (user is null) return null;
        if (active && role == Roles.Student)
        {
            var batchId = await db.Students.Where(s => s.Id == id).Select(s => s.BatchId).SingleAsync();
            await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Batches"" WHERE ""Id"" = {batchId} FOR UPDATE");
            if (!await ActiveBatch(batchId)) return false;
        }
        user.IsActive = active;
        if (!(await users.UpdateSecurityStampAsync(user)).Succeeded)
            throw new InvalidOperationException("Account status update failed.");
        await tx.CommitAsync();
        return true;
    }

    public async Task<string?> Transfer(int id, int batchId)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Students"" WHERE ""Id"" = {id} FOR UPDATE");
        var student = await db.Students.FindAsync(id);
        if (student is null) return "Missing";
        await db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Batches"" WHERE ""Id"" = {batchId} FOR UPDATE");
        if (!await ActiveBatch(batchId)) return "Active batch required.";
        student.BatchId = batchId;
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return null;
    }

    // The same profile lock is used by scheduling, account writes and deletion. The
    // restrictive foreign keys remain the final protection against late references.
    private Task LockProfile(int id, string role) => role == Roles.Professor
        ? db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Professors"" WHERE ""Id"" = {id} FOR UPDATE")
        : db.Database.ExecuteSqlInterpolatedAsync($@"SELECT 1 FROM ""Students"" WHERE ""Id"" = {id} FOR UPDATE");

    private Task LockUser(Guid id) => db.Database.ExecuteSqlInterpolatedAsync(
        $@"SELECT 1 FROM ""AspNetUsers"" WHERE ""Id"" = {id} FOR UPDATE");

    public async Task<string?> DeleteAccount(int id, string role)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await LockProfile(id, role);
        var professor = role == Roles.Professor ? await db.Professors.FindAsync(id) : null;
        var student = role == Roles.Student ? await db.Students.FindAsync(id) : null;
        var userId = professor?.UserId ?? student?.UserId;
        if (userId is null) return "Missing";

        await LockUser(userId.Value);
        var user = await users.FindByIdAsync(userId.Value.ToString());
        if (user is null || await users.IsInRoleAsync(user, Roles.Admin) ||
            !await users.IsInRoleAsync(user, role))
            return "Account role does not match the profile. Resolve the account before deletion.";

        if (professor is not null && await db.Lectures.AnyAsync(l => l.ProfessorId == id))
            return "This professor has lecture history. Keep the account inactive instead of deleting it.";

        if (professor is not null)
        {
            db.Subjects.RemoveRange(await db.Subjects.Where(s => s.ProfessorId == id).ToListAsync());
            db.Professors.Remove(professor);
        }
        else db.Students.Remove(student!);

        try
        {
            await db.SaveChangesAsync();
            var result = await users.DeleteAsync(user);
            if (!result.Succeeded)
                return "Account changed during deletion. Refresh and try again.";
            await tx.CommitAsync();
            return null;
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
            { SqlState: PostgresErrorCodes.ForeignKeyViolation } || error is DbUpdateConcurrencyException)
        {
            return "Account has dependent records or changed during deletion. Refresh and resolve dependencies first.";
        }
        catch (PostgresException error) when (error.SqlState == PostgresErrorCodes.ForeignKeyViolation)
        {
            return "Account has dependent records. Refresh and resolve dependencies first.";
        }
    }
}
