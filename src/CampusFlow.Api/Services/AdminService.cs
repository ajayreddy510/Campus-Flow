using System.ComponentModel.DataAnnotations;
using System.Globalization;
using CampusFlow.Api.Core;
using CampusFlow.Api.Data;
using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Services;

/// <summary>Student and staff accounts. Officers manage students; only admins manage staff.</summary>
public class AdminService(AppDbContext db, UserRepository users, AuthService auth, MarksService marks, TwoStepService twoStep)
{
    public async Task<PagedResult<StudentAccountDto>> StudentsAsync(string? search, string? department, int? year, string? status, int page)
    {
        const int size = 25;
        page = Math.Max(1, page);
        var (items, total) = await users.SearchStudentsAsync(search, department, year, status, page, size);
        var placed = await users.PlacedStudentIdsAsync();
        return new(items.Select(s => new StudentAccountDto(ToDto(s.User), Academic(s), placed.Contains(s.UserId))).ToList(), total, page, size);
    }

    public async Task<AccountLinkDto> CreateStudentAsync(StudentForm form)
    {
        var user = new User { Role = UserRole.Student, Student = new StudentProfile() };
        await ApplyAsync(user, form);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return await auth.SendLinkAsync(user);
    }

    public async Task UpdateStudentAsync(int id, StudentForm form)
    {
        var user = await users.FindAsync(id);
        if (user?.Student == null) throw ApiException.NotFound("Student");
        await ApplyAsync(user, form);
        await db.SaveChangesAsync();
    }

    public async Task<ImportResultDto> ImportStudentsAsync(IFormFile? file, bool commit)
    {
        var rows = await TabularFile.ReadAsync(file);
        var all = await db.Users.Include(u => u.Student).ToListAsync();
        var byEmail = all.ToDictionary(u => u.Email);
        var byRoll = all.Where(u => u.Student != null).ToDictionary(u => u.Student!.RollNumber.ToLowerInvariant());
        var report = new List<ImportRowDto>();
        var created = new List<User>();
        var seen = new HashSet<string>();
        int updated = 0, unchanged = 0;

        foreach (var row in rows)
        {
            var problems = new List<string>();
            var rollText = row.Get("Roll number", "Roll no", "Roll", "Registration number", "Reg no");
            // A later sheet can hold only roll numbers and what is new, such as marks. The rest stays as it was.
            var known = byRoll.GetValueOrDefault(rollText.Trim().ToLowerInvariant());
            var had = known?.Student;
            string Text(string? old, params string[] names) => row.Get(names) is { Length: > 0 } t ? t : old ?? "";
            double Number(string label, double max, double? old, params string[] names)
            {
                var text = row.Get(names).TrimEnd('%').Trim();
                if (text.Length == 0) return old ?? 0; // Not added yet.
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || v > max) { problems.Add($"{label} must be 0 to {max}"); return 0; }
                return v;
            }
            int Whole(string label, int? fallback, params string[] names)
            {
                var text = row.Get(names);
                if (text.Length == 0) return fallback ?? 0;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) problems.Add($"{label} must be a whole number");
                return v;
            }
            var form = new StudentForm
            {
                FullName = Text(known?.FullName, "Name", "Full name", "Student name"),
                Email = Text(known?.Email, "Email", "Email address", "Mail"),
                RollNumber = rollText,
                Department = MatchDepartment(Text(had?.Department, "Department", "Dept", "Branch")),
                Program = Text(had?.Program ?? "B.Tech", "Program", "Programme", "Course", "Degree"),
                GraduationYear = Whole("Graduation year", had?.GraduationYear, "Graduation year", "Passing year", "Batch", "Year"),
                Cgpa = Number("CGPA", 10, had?.Cgpa, "CGPA", "GPA"),
                TenthPercent = Number("10th percentage", 100, had?.TenthPercent, "10th percentage", "10th percent", "10th", "Tenth", "SSC"),
                TwelfthPercent = Number("12th percentage", 100, had?.TwelfthPercent, "12th percentage", "12th percent", "12th", "Twelfth", "HSC", "Diploma", "Intermediate"),
                ActiveBacklogs = Whole("Active backlogs", had?.ActiveBacklogs, "Active backlogs", "Backlogs", "Arrears"),
                Phone = Text(had?.Phone, "Phone", "Mobile", "Phone number") is { Length: > 0 } ph ? ph : null,
                PersonalEmail = Text(had?.PersonalEmail, "Personal email", "Personal email address") is { Length: > 0 } pe ? pe : null
            };
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(form, new ValidationContext(form), results, true);
            problems.AddRange(results.Select(r => r.ErrorMessage ?? "A value is invalid"));

            var email = UserRepository.Clean(form.Email);
            var roll = form.RollNumber.Trim().ToLowerInvariant();
            var key = form.RollNumber.Length > 0 ? form.RollNumber : form.Email;
            var owner = byRoll.GetValueOrDefault(roll);
            var emailOwner = byEmail.GetValueOrDefault(email);
            if (problems.Count == 0)
            {
                if (!seen.Add("r:" + roll) | !seen.Add("e:" + email)) problems.Add("This roll number or email appears twice in the file");
                else if (emailOwner != null && emailOwner != owner) problems.Add("This email belongs to another account");
            }
            if (problems.Count > 0) { report.Add(new(row.Number, key, form.FullName, "", false, string.Join(". ", problems) + ".")); continue; }

            if (owner == null)
            {
                var user = new User { Role = UserRole.Student, Student = new StudentProfile() };
                Assign(user, form);
                created.Add(user);
                report.Add(new(row.Number, key, form.FullName, "New account", true, null));
            }
            else
            {
                Assign(owner, form);
                // Entry() compares this one record with what was loaded.
                var changed = db.Entry(owner).State == EntityState.Modified || db.Entry(owner.Student!).State == EntityState.Modified;
                if (changed) updated++; else unchanged++;
                report.Add(new(row.Number, key, form.FullName, changed ? "Update details" : "No change", true, null));
            }
        }

        if (commit)
        {
            db.Users.AddRange(created);
            await db.SaveChangesAsync();
            await auth.EmailActivationLinksAsync(created);
        }
        var valid = report.Count(r => r.Ok);
        return new(commit, rows.Count, valid, rows.Count - valid, created.Count, updated, unchanged, report);
    }

    public static byte[] StudentTemplate() => TabularFile.ToXlsx("Students",
        ["Name", "Email", "Roll number", "Department", "Program", "Graduation year", "CGPA", "10th percentage", "12th percentage", "Active backlogs", "Phone", "Personal email"],
        [["Example Student", "student@college.edu", "23CS0001", "CSE", "B.Tech", DateTime.UtcNow.Year + 1, 8.2, 91.5, 88, 0, "", ""]]);

    // ---------- Who has signed in ----------

    public async Task<SignInProgressDto> SignInsAsync(int? year) => new(
        (await db.Students.Where(s => s.User.IsActive && (year == null || s.GraduationYear == year)).GroupBy(s => s.Department).Select(g => new
        {
            g.Key, Students = g.Count(), SignedIn = g.Sum(s => s.User.ActivatedAt != null ? 1 : 0), WithMarks = g.Sum(s => s.Cgpa > 0 && s.TenthPercent > 0 && s.TwelfthPercent > 0 ? 1 : 0)
        }).ToListAsync()).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => new SignInRowDto(g.Key, g.Students, g.SignedIn, g.WithMarks)).ToList(),
        await db.Students.Where(s => s.User.IsActive).Select(s => s.GraduationYear).Distinct().OrderByDescending(y => y).ToListAsync());

    public async Task<byte[]> NotSignedInAsync(int? year) => TabularFile.ToXlsx("Not signed in", ["Department", "Roll number", "Name", "College email", "Personal email", "Phone", "Graduation year"],
        (await db.Students.Where(s => s.User.IsActive && s.User.ActivatedAt == null && (year == null || s.GraduationYear == year)).OrderBy(s => s.Department).ThenBy(s => s.RollNumber)
            .Select(s => new { s.Department, s.RollNumber, s.User.FullName, s.User.Email, s.PersonalEmail, s.Phone, s.GraduationYear }).ToListAsync())
        .Select(s => new object?[] { s.Department, s.RollNumber, s.FullName, s.Email, s.PersonalEmail ?? "", s.Phone ?? "", s.GraduationYear }));

    // ---------- Staff ----------

    /// <summary>For an officer who lost their phone and recovery codes.</summary>
    public async Task TurnOffTwoStepAsync(int id, int actorId)
    {
        var user = await users.FindAsync(id) ?? throw ApiException.NotFound("Account");
        if (user.Id == actorId) throw ApiException.Conflict("Turn off your own two-step sign-in on your account page.");
        if (!user.TwoStepOn) return;
        await twoStep.TurnOffAsync(user);
        db.Log(ActivityArea.Accounts, ActivityTrail.Name(user), "Two-step sign-in turned off by the admin");
        await db.SaveChangesAsync();
    }

    public async Task<List<AccountDto>> StaffAsync() => (await users.StaffAsync()).Select(ToDto).ToList();

    /// <summary>Always an officer. There is one admin, created on the first start, and the database refuses a second.</summary>
    public async Task<AccountLinkDto> CreateStaffAsync(OfficerForm form)
    {
        if (await users.FindByEmailAsync(form.Email) != null) throw ApiException.Conflict("An account with this email already exists.");
        var user = new User { FullName = form.FullName.Trim(), Email = UserRepository.Clean(form.Email), Role = UserRole.Officer };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return await auth.SendLinkAsync(user);
    }

    // ---------- Sample data ----------

    private IQueryable<User> SampleUsers => db.Users.Where(u => u.Role != UserRole.Admin && u.Email.EndsWith("@campusflow.example"));
    private IQueryable<PlacementDrive> SampleDrives => db.Drives.Where(d => SampleUsers.Any(u => u.Role == UserRole.Officer && u.Id == d.CreatedById));

    public async Task<SampleDataDto> SampleDataAsync() => new(
        await SampleUsers.CountAsync(u => u.Role == UserRole.Student), await SampleUsers.AnyAsync(u => u.Role == UserRole.Officer),
        (await SampleDrives.OrderBy(d => d.CompanyName).Select(d => new { d.CompanyName, d.RoleTitle }).ToListAsync()).Select(d => $"{d.CompanyName} ({d.RoleTitle})").ToList());

    /// <summary>Removes the sample students, and the sample officer and their drives when asked. Everything belonging to them goes too.</summary>
    public async Task RemoveSampleDataAsync(bool withOfficer)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        if (withOfficer) await SampleDrives.ExecuteDeleteAsync();
        var going = SampleUsers.Where(u => withOfficer || u.Role == UserRole.Student);
        await db.Outbox.Where(o => going.Any(u => u.Id == o.UserId)).ExecuteDeleteAsync();
        await going.ExecuteDeleteAsync();
        db.Log(ActivityArea.Settings, "Sample data", withOfficer ? "Sample students, officer and drives removed" : "Sample students removed");
        // Without this mark, an empty database would get the samples again at the next start.
        if (!await db.Secrets.AnyAsync(s => s.Name == Seeder.RemovedMark)) db.Secrets.Add(new AppSecret { Name = Seeder.RemovedMark, Value = DateTime.UtcNow.ToString("O") });
        await db.SaveChangesAsync();
        await tx.CommitAsync();
    }

    // ---------- Any account ----------

    public async Task SetActiveAsync(int id, bool active, int actorId, bool actorIsAdmin)
    {
        var user = await RequireManageableAsync(id, actorIsAdmin);
        if (user.Id == actorId) throw ApiException.Conflict("You cannot deactivate your own account.");
        user.IsActive = active;
        await db.SaveChangesAsync();
        if (!active) await db.RefreshTokens.Where(t => t.UserId == id).ExecuteDeleteAsync();
    }

    public async Task<AccountLinkDto> NewLinkAsync(int id, bool actorIsAdmin)
    {
        var user = await RequireManageableAsync(id, actorIsAdmin);
        if (!user.IsActive) throw ApiException.Conflict("Reactivate the account first.");
        // Whoever holds the link can set the password, so it matters who made it.
        db.Log(ActivityArea.Accounts, ActivityTrail.Name(user), user.ActivatedAt == null ? "Activation link created" : "Password reset link created");
        return await auth.SendLinkAsync(user);
    }

    private async Task<User> RequireManageableAsync(int id, bool actorIsAdmin)
    {
        var user = await users.FindAsync(id) ?? throw ApiException.NotFound("Account");
        // A link lets its holder set the password, so officers must not be able to get one for staff.
        return user.Role == UserRole.Student || actorIsAdmin ? user : throw ApiException.Forbidden("Only an admin can manage staff accounts.");
    }

    // ---------- Student's own profile ----------

    public async Task<StudentProfileDto> ProfileAsync(int studentId)
    {
        var s = await users.FindStudentAsync(studentId) ?? throw ApiException.NotFound("Profile");
        return new(Academic(s), new ProfileForm { Phone = s.Phone, Skills = s.Skills, ResumeUrl = s.ResumeUrl, LinkedInUrl = s.LinkedInUrl, GitHubUrl = s.GitHubUrl }, await users.IsPlacedAsync(studentId),
            await db.Resumes.Where(r => r.StudentId == studentId).Select(r => new ResumeFileDto(r.FileName, r.Size, r.UploadedAt)).FirstOrDefaultAsync(), await marks.MineAsync(studentId));
    }

    public async Task UpdateProfileAsync(int studentId, ProfileForm f)
    {
        var s = await users.FindStudentAsync(studentId) ?? throw ApiException.NotFound("Profile");
        (s.Phone, s.Skills, s.ResumeUrl, s.LinkedInUrl, s.GitHubUrl) = (f.Phone, f.Skills, f.ResumeUrl, f.LinkedInUrl, f.GitHubUrl);
        await db.SaveChangesAsync();
    }

    // ---------- Helpers ----------

    private async Task ApplyAsync(User user, StudentForm f)
    {
        var email = UserRepository.Clean(f.Email);
        var roll = f.RollNumber.Trim().ToLower();
        if (await db.Users.AnyAsync(u => u.Email == email && u.Id != user.Id)) throw ApiException.Conflict("An account with this email already exists.");
        if (await db.Students.AnyAsync(s => s.RollNumber.ToLower() == roll && s.UserId != user.Id)) throw ApiException.Conflict("A student with this roll number already exists.");
        Assign(user, f);
    }

    private static void Assign(User user, StudentForm f)
    {
        user.FullName = f.FullName.Trim();
        user.Email = UserRepository.Clean(f.Email);
        var s = user.Student!;
        s.RollNumber = f.RollNumber.Trim();
        s.Department = f.Department;
        s.Program = f.Program;
        s.GraduationYear = f.GraduationYear;
        s.Cgpa = f.Cgpa;
        s.TenthPercent = f.TenthPercent;
        s.TwelfthPercent = f.TwelfthPercent;
        s.ActiveBacklogs = f.ActiveBacklogs;
        s.Phone = f.Phone;
        s.PersonalEmail = string.IsNullOrWhiteSpace(f.PersonalEmail) ? null : f.PersonalEmail.Trim();
    }

    private static string MatchDepartment(string text) =>
        Catalog.Departments.FirstOrDefault(d => TabularFile.Normalise(d) == TabularFile.Normalise(text)) ?? text;

    private static AccountDto ToDto(User u) => new(u.Id, u.FullName, u.Email, u.Role, u.IsActive, u.ActivatedAt != null, u.CreatedAt, u.LastLoginAt, u.TwoStepOn);

    private static StudentForm Academic(StudentProfile s) => new()
    {
        FullName = s.User.FullName, Email = s.User.Email, RollNumber = s.RollNumber, Department = s.Department, Program = s.Program, GraduationYear = s.GraduationYear,
        Cgpa = s.Cgpa, TenthPercent = s.TenthPercent, TwelfthPercent = s.TwelfthPercent, ActiveBacklogs = s.ActiveBacklogs, Phone = s.Phone, PersonalEmail = s.PersonalEmail
    };
}
