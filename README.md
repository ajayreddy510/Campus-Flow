# CampusFlow

[![Tests](https://github.com/ajayreddy510/Campus-Flow/actions/workflows/tests.yml/badge.svg)](https://github.com/ajayreddy510/Campus-Flow/actions/workflows/tests.yml)
![.NET 10](https://img.shields.io/badge/.NET-10-512BD4?logo=dotnet&logoColor=white)
![Blazor WebAssembly](https://img.shields.io/badge/Blazor-WebAssembly-512BD4?logo=blazor&logoColor=white)
![PostgreSQL](https://img.shields.io/badge/PostgreSQL-4169E1?logo=postgresql&logoColor=white)

A college placement website, built entirely on .NET. Students see every drive they qualify for, and placement officers see every eligible student who has not responded yet.

![Student dashboard showing drives that need a response, upcoming interviews and application progress](docs/images/student-dashboard.jpg)

**Contents:** [Features](#features) · [Screenshots](#screenshots) · [Run it on your computer](#run-it-on-your-computer) · [How it is built](#how-it-is-built) · [Security](#security) · [Deployment guide](docs/DEPLOYMENT.md) · [How each part works](docs/GUIDE.md) · [Contributing](CONTRIBUTING.md)

## Why it exists

Colleges often announce placement drives in chat groups and track them in spreadsheets, so eligible students miss deadlines and nobody notices until it is too late. For every drive, CampusFlow works out who is eligible, records who has responded, and lists who has not while there is still time to act.

## Features

- **For students:** eligible drives, applications, offers, timed tests, recorded training, mock interviews and skill matching
- **For placement officers:** drives, results, interview slots, offers, marks approval, reminders and placement reports
- **For the admin:** staff accounts, placement rules, an activity log and two-step sign-in

<details>
<summary><strong>Everything students can do</strong></summary>

- Dashboard with drives awaiting a response, upcoming dates and applications
- Drive list and details, with each eligibility rule checked against their record
- Register, withdraw or mark "not interested", then follow each selection stage
- Timed assessments that save as you go and submit themselves when time runs out
- Choose, change or give up an interview time once shortlisted, with a reminder the day before
- PDF resume upload
- Send CGPA, 10th, 12th and backlogs with a marksheet, and see when they are approved
- See which skills in a job description their profile and resume do not mention yet
- Offers page to compare pay and joining dates, download the letter, and accept or decline
- Recorded training courses that save your place, with suggestions based on weak test and mock interview results
- Mock interviews by voice or typing, with rule-based feedback and model answers
- Notifications in the app, by email and as browser alerts

</details>

<details>
<summary><strong>Everything placement officers can do</strong></summary>

- Create, open, close, complete or cancel drives, with ordered selection stages
- **Responses** view: eligible, seen, registered, not interested and no response, with one-click reminders
- Update stages in bulk, or import results from Excel or CSV with a row-by-row check before saving
- **Interviews** view: publish times for several rooms or meeting links at once, see who has not chosen, assign or free times, and export the schedule
- Download one resume, or a zip for every current candidate of a drive
- **Offers** view: send terms to every selected candidate at once, upload letters in bulk, track replies, remind and export
- Assessment builder with five question types, negative marking, attempt limits and result reports
- Training courses built from YouTube links, video files or notes, with a progress report, export and reminders
- Student accounts one at a time or by import, with activation and reset links
- **Marks to check**: compare each student's marks with their marksheet, then approve them or send them back with a reason
- **Who has signed in**, by department, with a list of those who have not
- Broadcasts to all students, a department or year, a drive's candidates, or those yet to respond
- Placement overview by department and year
- **Reports**: placement figures by department, graduation year, company and package, as an Excel workbook or a printed page or PDF, with a year-by-year comparison
- Two-step sign-in with an authenticator app

</details>

The admin can also manage staff accounts, set the placement rules, and read the activity log.

## Screenshots

All names and figures are sample data.

| Drive details with eligibility checks | Placement overview |
|---|---|
| ![A drive page listing each eligibility rule and whether the student meets it](docs/images/drive.jpg) | ![The officer overview with response progress for each drive](docs/images/overview.jpg) |
| **Mock interviews** | **Dark theme** |
| ![Mock interview topics such as HR, data structures and databases](docs/images/interviews.jpg) | ![The student dashboard in the dark theme](docs/images/dark.jpg) |

## Run it on your computer

Install the [.NET 10 SDK](https://dotnet.microsoft.com/download). No database is needed: without `DATABASE_URL` the API uses a local SQLite file.

Start the API, which listens on http://localhost:5080:

```bash
dotnet run --project src/CampusFlow.Api
```

In a second terminal, start the website, then open http://localhost:5100:

```bash
dotnet run --project src/CampusFlow.Web
```

Sample data is added on the first run. Every local account uses the password `Campus@123`:

| Role | Email |
|---|---|
| Admin | admin@campusflow.example |
| Placement officer | officer@campusflow.example |
| Student | student1@campusflow.example to student15@campusflow.example |

Run the tests:

```bash
dotnet test
```

They use SQLite. Set `TEST_DATABASE_URL`, such as `postgresql://user:pass@localhost`, to run them on PostgreSQL instead.

## How it is built

```mermaid
flowchart LR
    B["Browser<br/>Blazor WebAssembly"] -->|HTTPS, JSON| A["ASP.NET Core API"]
    A --> D[("PostgreSQL")]
    W["Background workers"] --> D
    W --> E["Email and<br/>browser alerts"]
```

| Part | Technology |
|---|---|
| Website | Blazor WebAssembly, hosted on Vercel |
| API | ASP.NET Core Web API, hosted on Render |
| Database | PostgreSQL through Entity Framework Core, or SQLite for local use |
| Tests | xUnit, run on both databases for every push |

```
src/CampusFlow.Shared   Request and response types used by both sides
src/CampusFlow.Api      Controllers > Services > Repositories > Models
  Core/                 Tokens, email, push, file reading, errors
  Data/                 Database context, migrations, sample data
src/CampusFlow.Web      Blazor pages for students and officers
tests/CampusFlow.Tests  Tests that call the real API over HTTP
```

After changing a model, add a migration. The API applies it when it starts:

```bash
dotnet ef migrations add DescribeTheChange --project src/CampusFlow.Api --output-dir Data/Migrations
```

## Deploy

CampusFlow runs on free plans: the API on Render, the website on Vercel and the database on any PostgreSQL host. Follow the [deployment guide](docs/DEPLOYMENT.md), which also lists every setting and the limits of the free plans.

## Security

- Access tokens are signed with RS256 and last 30 minutes. The public key is at `/.well-known/jwks.json`.
- Refresh, activation and reset tokens are stored only as hashes. Links work once.
- Accounts lock for 10 minutes after five wrong passwords or two-step codes. Each code works once.
- Two-step sign-in is optional for the admin and officers. Recovery codes are stored only as hashes. The authenticator key is stored in the database, which has to read it to check codes.
- A reset link replaces the password but does not skip the second step. Deactivating an account ends its access at once.
- Officers cannot create, reset or deactivate staff accounts; only admins can.
- The server checks eligibility, deadlines and test timing. Correct answers are never sent during a test.

To report a security problem, see [SECURITY.md](SECURITY.md).
