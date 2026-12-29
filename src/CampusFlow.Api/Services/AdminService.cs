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
public class AdminService(AppDbContext db, UserRepository users, AuthService auth)
{
    public async Task<PagedResult<StudentAccountDto>> StudentsAsync(string? search, string? department, int? year, int page)
    {
        const int size = 25;
        page = Math.Max(1, page);
        var (items, total) = await users.SearchStudentsAsync(search, department, year, page, size);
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
            double Number(string label, double max, params string[] names)
            {
                var text = row.Get(names).TrimEnd('%').Trim();
                if (text.Length == 0) { problems.Add($"{label} is missing"); return 0; }
                if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 0 || v > max) { problems.Add($"{label} must be 0 to {max}"); return 0; }
                return v;
            }
            int Whole(string label, int fallback, params string[] names)
            {
                var text = row.Get(names);
                if (text.Length == 0) return fallback;
                if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)) problems.Add($"{label} must be a whole number");
                return v;
            }
            var form = new StudentForm
            {
                FullName = row.Get("Name", "Full name", "Student name"),
                Email = row.Get("Email", "Email address", "Mail"),
                RollNumber = row.Get("Roll number", "Roll no", "Roll", "Registration number", "Reg no"),
                Department = MatchDepartment(row.Get("Department", "Dept", "Branch")),
                Program = row.Get("Program", "Programme", "Course", "Degree") is { Length: > 0 } p ? p : "B.Tech",
                GraduationYear = Whole("Graduation year", 0, "Graduation year", "Passing year", "Batch", "Year"),
                Cgpa = Number("CGPA", 10, "CGPA", "GPA"),
                TenthPercent = Number("10th percentage", 100, "10th percentage", "10th percent", "10th", "Tenth", "SSC"),
                TwelfthPercent = Number("12th percentage", 100, "12th percentage", "12th percent", "12th", "Twelfth", "HSC", "Diploma", "Intermediate"),
                ActiveBacklogs = Whole("Active backlogs", 0, "Active backlogs", "Backlogs", "Arrears"),
                Phone = row.Get("Phone", "Mobile", "Phone number") is { Length: > 0 } ph ? ph : null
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
                if (form.Phone == null) form.Phone = owner.Student!.Phone;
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
        ["Name", "Email", "Roll number", "Department", "Program", "Graduation year", "CGPA", "10th percentage", "12th percentage", "Active backlogs", "Phone"],
        [["Example Student", "student@college.edu", "23CS0001", "CSE", "B.Tech", DateTime.UtcNow.Year + 1, 8.2, 91.5, 88, 0, ""]]);

    // ---------- Staff ----------

    public async Task<List<AccountDto>> StaffAsync() => (await users.StaffAsync()).Select(ToDto).ToList();

    public async Task<AccountLinkDto> CreateStaffAsync(OfficerForm form)
    {
        if (form.Role == UserRole.Student) throw ApiException.BadRequest("Choose a staff role.");
        if (await users.FindByEmailAsync(form.Email) != null) throw ApiException.Conflict("An account with this email already exists.");
        var user = new User { FullName = form.FullName.Trim(), Email = UserRepository.Clean(form.Email), Role = form.Role };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return await auth.SendLinkAsync(user);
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
            await db.Resumes.Where(r => r.StudentId == studentId).Select(r => new ResumeFileDto(r.FileName, r.Size, r.UploadedAt)).FirstOrDefaultAsync());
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
    }

    private static string MatchDepartment(string text) =>
        Catalog.Departments.FirstOrDefault(d => TabularFile.Normalise(d) == TabularFile.Normalise(text)) ?? text;

    private static AccountDto ToDto(User u) => new(u.Id, u.FullName, u.Email, u.Role, u.IsActive, u.ActivatedAt != null, u.CreatedAt, u.LastLoginAt);

    private static StudentForm Academic(StudentProfile s) => new()
    {
        FullName = s.User.FullName, Email = s.User.Email, RollNumber = s.RollNumber, Department = s.Department, Program = s.Program, GraduationYear = s.GraduationYear,
        Cgpa = s.Cgpa, TenthPercent = s.TenthPercent, TwelfthPercent = s.TwelfthPercent, ActiveBacklogs = s.ActiveBacklogs, Phone = s.Phone
    };
}
