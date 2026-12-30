using CampusFlow.Api.Models;
using CampusFlow.Api.Repositories;
using CampusFlow.Api.Services;
using CampusFlow.Shared;
using Microsoft.EntityFrameworkCore;

namespace CampusFlow.Api.Data;

/// <summary>Creates the first admin from environment variables and, when asked, a set of sample data.</summary>
public static class Seeder
{
    /// <summary>Present in the Secrets table once an admin has removed the sample data.</summary>
    public const string RemovedMark = "sample-data-removed";

    public static async Task RunAsync(AppDbContext db, IConfiguration config, bool development, ILogger log)
    {
        var adminEmail = config["ADMIN_EMAIL"] is { Length: > 0 } e ? e : development ? "admin@campusflow.example" : null;
        var adminPassword = config["ADMIN_PASSWORD"] is { Length: > 0 } p ? p : development ? "Campus@123" : null;
        if (!await db.Users.AnyAsync(u => u.Role == UserRole.Admin))
        {
            if (adminEmail == null || adminPassword == null) log.LogWarning("No admin exists. Set ADMIN_EMAIL and ADMIN_PASSWORD, then restart.");
            else
            {
                db.Users.Add(Account("Placement Admin", adminEmail, UserRole.Admin, AuthService.HashPassword(adminPassword)));
                await db.SaveChangesAsync();
            }
        }

        // The way back in when the only admin has lost both their phone and their recovery codes. The password is still needed.
        if (config.GetValue<bool>("RESET_ADMIN_TWO_STEP"))
        {
            foreach (var admin in await db.Users.Where(u => u.Role == UserRole.Admin && u.TwoStepOn).ToListAsync())
            {
                (admin.TwoStepOn, admin.TwoStepSecret) = (false, null);
                db.RecoveryCodes.RemoveRange(await db.RecoveryCodes.Where(c => c.UserId == admin.Id).ToListAsync());
                db.Log(ActivityArea.Accounts, ActivityTrail.Name(admin), "Two-step sign-in turned off by the RESET_ADMIN_TWO_STEP setting");
            }
            await db.SaveChangesAsync();
            log.LogWarning("RESET_ADMIN_TWO_STEP is on, so the admin's two-step sign-in is turned off at every start. Remove it now.");
        }

        if (!(config.GetValue<bool?>("SEED_DEMO_DATA") ?? development) || await db.Drives.AnyAsync() || await db.Students.AnyAsync() || await db.Secrets.AnyAsync(s => s.Name == RemovedMark)) return;
        var demoPassword = config["DEMO_PASSWORD"] is { Length: > 0 } d ? d : development ? "Campus@123" : null;
        if (demoPassword == null) { log.LogWarning("SEED_DEMO_DATA is on but DEMO_PASSWORD is empty, so no sample data was added."); return; }
        db.KeepActivity = false;
        await SeedDemoAsync(db, AuthService.HashPassword(demoPassword));
        db.KeepActivity = true;
    }

    private static User Account(string name, string email, UserRole role, string? hash) => new()
    {
        FullName = name, Email = UserRepository.Clean(email), Role = role, PasswordHash = hash, ActivatedAt = hash == null ? null : DateTime.UtcNow
    };

    private static async Task SeedDemoAsync(AppDbContext db, string hash)
    {
        var now = DateTime.UtcNow;
        var year = now.Month >= 7 ? now.Year + 1 : now.Year;
        var officer = Account("Meera Nair", "officer@campusflow.example", UserRole.Officer, hash);
        db.Users.Add(officer);

        (string Name, string Dept, double Cgpa, int Backlogs)[] people =
        [
            ("Ananya Rao", "CSE", 8.7, 0), ("Rahul Verma", "CSE", 7.4, 0), ("Farhan Ali", "IT", 8.1, 0), ("Divya Menon", "ECE", 7.9, 0), ("Karan Singh", "MECH", 6.8, 1),
            ("Sneha Iyer", "IT", 9.1, 0), ("Vikram Das", "EEE", 7.2, 0), ("Pooja Kulkarni", "CSE", 6.4, 2), ("Arjun Pillai", "ECE", 8.3, 0), ("Nisha Gupta", "AI & DS", 8.9, 0),
            ("Rohit Shetty", "CSE", 7.8, 0), ("Lakshmi Prasad", "CIVIL", 7.5, 0), ("Imran Sheikh", "IT", 6.9, 1), ("Tanvi Joshi", "AI & DS", 7.7, 0), ("Suresh Babu", "MECH", 8.0, 0),
            ("Keerthi Reddy", "CSE", 9.3, 0), ("Aditya Bose", "EEE", 6.6, 0), ("Harini Subramanian", "ECE", 8.8, 0)
        ];
        var students = people.Select((s, i) =>
        {
            var user = Account(s.Name, $"student{i + 1}@campusflow.example", UserRole.Student, i < 15 ? hash : null);
            user.Student = new StudentProfile
            {
                RollNumber = $"{year % 100 - 4:00}CF{i + 1:000}", Department = s.Dept, Program = "B.Tech", GraduationYear = i % 6 == 5 ? year + 1 : year, Cgpa = s.Cgpa,
                TenthPercent = 72 + i * 7 % 25, TwelfthPercent = 70 + i * 5 % 26, ActiveBacklogs = s.Backlogs, Skills = "C#, SQL, Git"
            };
            return user;
        }).ToList();
        db.Users.AddRange(students);
        await db.SaveChangesAsync();

        PlacementDrive Drive(string company, string role, JobType type, string location, double? lpa, double? stipend, double cgpa, int backlogs, string[] depts, int deadlineHours, DriveStatus status, string about, params string[] stages)
        {
            var deadline = now.AddHours(deadlineHours);
            var d = new PlacementDrive
            {
                CompanyName = company, RoleTitle = role, JobType = type, Location = location, PackageLpa = lpa, StipendMonthly = stipend, MinCgpa = cgpa, MinTenthPercent = 60, MinTwelfthPercent = 60,
                MaxActiveBacklogs = backlogs, Departments = [.. depts], GraduationYears = [year], RegistrationDeadline = deadline, DriveDate = deadline.AddDays(5), Status = status, CreatedById = officer.Id,
                CreatedAt = now.AddDays(-20), PublishedAt = status == DriveStatus.Draft ? null : deadline.AddDays(-14) < now ? deadline.AddDays(-14) : now.AddDays(-1), Description = about,
                Stages = stages.Select((s, i) => new DriveStage { Order = i + 1, Name = s, ScheduledAt = deadline.AddDays(5 + i * 3), Instructions = i == 0 ? "Bring your college ID and a charged laptop. Report 20 minutes early at the placement block." : null }).ToList()
            };
            db.Drives.Add(d);
            return d;
        }

        var open1 = Drive("Northwind Systems", "Software Engineer", JobType.FullTime, "Bengaluru", 9.5, null, 7, 0, ["CSE", "IT", "ECE", "AI & DS"], 24 * 5, DriveStatus.Open,
            "Build and run the ordering platform used by 4,000 retailers.\n\nYou will write C# services, review code with a mentor and own a feature within your first quarter. We look for clear thinking and solid fundamentals over any specific framework.", "Online assessment", "Technical interview", "HR interview");
        var open2 = Drive("Kaveri Analytics", "Data Analyst Intern", JobType.InternshipPlusFullTime, "Hyderabad", 6.8, 30000, 6.5, 1, [], 40, DriveStatus.Open,
            "Six-month internship turning supply-chain data into weekly decisions, with a full-time offer for strong performers.\n\nYou will write SQL every day and present findings to clients.", "Aptitude test", "Case discussion", "HR interview");
        var open3 = Drive("Meridian Motors", "Graduate Engineer Trainee", JobType.FullTime, "Chennai", 5.5, null, 6.5, 0, ["MECH", "EEE", "ECE"], 24 * 9, DriveStatus.Open,
            "A one-year rotation through design, production and quality on our electric two-wheeler line.", "Written test", "Technical interview", "Plant visit");
        var closed = Drive("Banyan Finserv", "Associate Developer", JobType.FullTime, "Pune", 7.2, null, 7, 0, ["CSE", "IT", "AI & DS"], -72, DriveStatus.Closed,
            "Join the payments team building settlement services in .NET and PostgreSQL.", "Online assessment", "Technical interview", "HR interview");
        var done = Drive("Tidewater Cloud", "Cloud Support Engineer", JobType.FullTime, "Remote", 8.4, null, 7.5, 0, ["CSE", "IT", "ECE", "AI & DS"], -24 * 30, DriveStatus.Completed,
            "Help customers keep production workloads healthy.", "Online assessment", "Technical interview");
        Drive("Saffron Labs", "Frontend Engineer", JobType.FullTime, "Kochi", 8, null, 7, 0, ["CSE", "IT"], 24 * 14, DriveStatus.Draft, "Design and build interfaces for our clinic software.", "Take-home task", "Technical interview", "HR interview");
        await db.SaveChangesAsync();

        void Register(PlacementDrive d, int student, params (int Stage, StageOutcome Outcome)[] results)
        {
            var r = new DriveRegistration { DriveId = d.Id, StudentId = students[student].Id, Status = RegistrationStatus.Registered, RegisteredAt = d.RegistrationDeadline.AddDays(-6) < now ? d.RegistrationDeadline.AddDays(-6) : now.AddHours(-20) };
            var at = d.RegistrationDeadline.AddHours(12);
            foreach (var (stage, outcome) in results)
            {
                PlacementDriveService.RecordStage(r, d.Stages[stage], outcome, null, officer.Id);
                r.History[^1].At = at = at.AddHours(6);
            }
            db.Registrations.Add(r);
            db.DriveResponses.Add(new DriveResponse { DriveId = d.Id, StudentId = students[student].Id, ViewedAt = r.RegisteredAt });
        }
        Register(open1, 1); Register(open1, 2); Register(open1, 13);
        Register(open2, 3); Register(open2, 6);
        Register(open3, 14);
        Register(closed, 0, (0, StageOutcome.Cleared), (1, StageOutcome.Shortlisted));
        Register(closed, 1, (0, StageOutcome.Cleared), (1, StageOutcome.Shortlisted));
        Register(closed, 2, (0, StageOutcome.Rejected));
        Register(closed, 10, (0, StageOutcome.Shortlisted));
        Register(closed, 13, (0, StageOutcome.Absent));
        Register(done, 9, (0, StageOutcome.Cleared), (1, StageOutcome.Selected));
        Register(done, 8, (0, StageOutcome.Cleared), (1, StageOutcome.Selected));
        Register(done, 3, (0, StageOutcome.Cleared), (1, StageOutcome.Rejected));
        // Ten in the morning in India, five days from now, with two panels.
        var firstInterview = DateTime.SpecifyKind(now.Date, DateTimeKind.Utc).AddDays(5).AddHours(4.5);
        closed.Stages[1].ScheduledAt = firstInterview;
        foreach (var place in new[] { "Placement block, Room 1", "Placement block, Room 2" })
            for (var i = 0; i < 4; i++)
                db.InterviewSlots.Add(new InterviewSlot { DriveId = closed.Id, StageId = closed.Stages[1].Id, StartsAt = firstInterview.AddMinutes(i * 40), DurationMinutes = 30, Place = place });
        await db.SaveChangesAsync();
        // One accepted offer and one still waiting for an answer.
        foreach (var (student, accepted) in new[] { (9, true), (8, false) })
        {
            var id = db.Registrations.Local.Single(r => r.DriveId == done.Id && r.StudentId == students[student].Id).Id;
            db.Offers.Add(new Offer
            {
                RegistrationId = id, Status = accepted ? OfferStatus.Accepted : OfferStatus.Offered, PackageLpa = done.PackageLpa, Location = done.Location, JoiningDate = DateOnly.FromDateTime(now).AddMonths(6),
                RespondBy = now.AddDays(6), IssuedAt = now.AddDays(-2), RespondedAt = accepted ? now.AddDays(-1) : null, Version = 1, Note = "Bring your original mark sheets on the first day."
            });
        }
        db.DriveResponses.Add(new DriveResponse { DriveId = open1.Id, StudentId = students[10].Id, ViewedAt = now.AddHours(-10) });
        db.DriveResponses.Add(new DriveResponse { DriveId = open2.Id, StudentId = students[14].Id, ViewedAt = now.AddHours(-9), DeclinedAt = now.AddHours(-9), DeclineReason = "Looking for a core engineering role" });

        var quiz = new Assessment
        {
            Title = "Programming fundamentals", Description = "A short check of C#, SQL and logic before the technical rounds.", DurationMinutes = 20, PassPercent = 50, NegativeMarkPercent = 25, MaxAttempts = 2,
            ShuffleQuestions = true, RevealAnswers = true, ClosesAt = now.AddDays(10), Status = AssessmentStatus.Published, CreatedById = officer.Id,
            Questions =
            [
                new Question { Order = 1, Type = QuestionType.SingleChoice, Text = "What is the average time to look up a key in a Dictionary<TKey, TValue>?", Options = ["O(1)", "O(log n)", "O(n)", "O(n log n)"], CorrectOptions = [0], Marks = 2, Explanation = "A dictionary hashes the key straight to a bucket." },
                new Question { Order = 2, Type = QuestionType.MultipleChoice, Text = "Which of these are value types in C#?", Options = ["int", "string", "struct", "class"], CorrectOptions = [0, 2], Marks = 2, Explanation = "Strings and classes are reference types." },
                new Question { Order = 3, Type = QuestionType.TrueFalse, Text = "A LEFT JOIN can return rows that have no match in the right table.", Options = ["True", "False"], CorrectOptions = [0], Marks = 1, Explanation = "The right side's columns are null for those rows." },
                new Question { Order = 4, Type = QuestionType.Numeric, Text = "A train covers 180 km in 2.5 hours. What is its average speed in km/h?", CorrectText = "72", Marks = 2, Explanation = "180 ÷ 2.5 = 72." },
                new Question { Order = 5, Type = QuestionType.ShortText, Text = "Which SQL clause filters groups after GROUP BY?", CorrectText = "HAVING|having clause", Marks = 1, Explanation = "WHERE filters rows before grouping; HAVING filters the groups." }
            ]
        };
        db.Assessments.Add(quiz);

        db.Courses.AddRange(
            new Course
            {
                Title = "SQL for placement tests", Description = "The joins and grouping questions that come up most in online assessments.", Topic = "dbms", Assessment = quiz,
                Status = CourseStatus.Published, PublishedAt = now.AddDays(-2), CreatedById = officer.Id,
                Lessons =
                [
                    new Lesson { Order = 1, Title = "How joins work", VideoUrl = "https://www.youtube.com/watch?v=2HVMiPPuPIM", DurationSeconds = 1084, Notes = "As you watch, note which rows each join keeps when there is no match on the other side." },
                    new Lesson { Order = 2, Title = "WHERE and HAVING", Notes = "WHERE filters rows before they are grouped. HAVING filters the groups afterwards.\n\nSELECT department, COUNT(*)\nFROM students\nWHERE cgpa >= 7\nGROUP BY department\nHAVING COUNT(*) > 10;\n\nTry it: which departments have more than 10 students with a CGPA of 7 or above, and why can COUNT(*) not go in the WHERE clause?" }
                ]
            },
            new Course
            {
                Title = "Introduce yourself with confidence", Description = "Prepare the answer that opens almost every interview.", Topic = "hr",
                Status = CourseStatus.Published, PublishedAt = now.AddDays(-1), CreatedById = officer.Id,
                Lessons =
                [
                    new Lesson { Order = 1, Title = "Answering \"Tell me about yourself\"", VideoUrl = "https://www.youtube.com/watch?v=rUhiG9sTNFc", DurationSeconds = 283 },
                    new Lesson { Order = 2, Title = "Write your own answer", Notes = "Write three short parts:\n\n1. Now: your degree and what you are focused on.\n2. Evidence: one project or internship, with a result.\n3. Next: why this role suits you.\n\nKeep it under two minutes, then practise it aloud in a mock interview." }
                ]
            });
        foreach (var s in students.Take(15))
            db.Notifications.Add(new Notification { UserId = s.Id, Title = "Welcome to CampusFlow", Body = "Drives you qualify for appear on your dashboard. Respond to each one before its deadline.", Type = NotificationType.General, Link = "/drives" });
        await db.SaveChangesAsync();
    }
}
