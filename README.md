# CampusFlow

College placement management and opportunity assurance. Students see every drive they qualify for, and placement officers see every eligible student who has not responded yet.

Built entirely on .NET 10: ASP.NET Core Web API, Entity Framework Core with PostgreSQL, and a Blazor WebAssembly frontend.

## What it does

**Students**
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

**Placement officers**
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

**The admin** can also manage staff accounts, set the placement rules, and read the activity log.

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

## Deploy

The two sites need each other's address. Deploy the API first, then the website, then set `FRONTEND_URL`.

### 1. API and database on Render

1. In Render choose **New > Blueprint** and pick this repository. `render.yaml` creates the API and a PostgreSQL database.
2. When asked, enter `ADMIN_EMAIL` (your email). For `FRONTEND_URL`, enter the Vercel address you expect; you can correct it in step 3.
3. When it is live, copy the address, such as `https://campusflow-api.onrender.com`. Opening it shows the API documentation.
4. In the service's **Environment** tab, read the generated `ADMIN_PASSWORD` and `DEMO_PASSWORD`.

### 2. Website on Vercel

1. Choose **Add New > Project** and import this repository. Leave the root directory as it is; `vercel.json` holds the build settings.
2. Add the environment variable `API_BASE_URL` with your Render address.
3. Deploy. The build installs the .NET SDK, so it takes a few minutes.

### 3. Connect them

In Render, set `FRONTEND_URL` to the exact Vercel address, such as `https://campus-flow.vercel.app`. If signing in says it cannot reach the server, check this value first.

### Settings for the API

| Variable | Purpose |
|---|---|
| `DATABASE_URL` | PostgreSQL address. The Render Blueprint sets it. |
| `PERMANENT_DATABASE_URL` | Address of a PostgreSQL database that does not expire. Used instead of `DATABASE_URL`; see below. |
| `FRONTEND_URL` | Website address, used for access control and links in messages |
| `ALLOWED_ORIGINS` | Extra website addresses, separated by commas |
| `ADMIN_EMAIL`, `ADMIN_PASSWORD` | The only admin, created on the first start. Changing these later does nothing, and the database refuses a second admin. |
| `SEED_DEMO_DATA`, `DEMO_PASSWORD` | Adds sample data to an empty database. For a real college, use `false`, or remove it later as admin on the Students page. |
| `AUTH_RATE_LIMIT` | Sign-in requests allowed per minute from one internet address (default 600, as a campus often shares one) |
| `COLLEGE_NAME`, `CAMPUS_TIMEZONE` | Sender name, and the time zone in messages (default `Asia/Kolkata`) |
| `EMAIL_FROM` | Sender address. Email stays off until this and one option below are set. |
| `BREVO_API_KEY` | Sends through Brevo's web API. Best on Render's free plan, which blocks SMTP ports. |
| `SMTP_HOST`, `SMTP_PORT`, `SMTP_USER`, `SMTP_PASSWORD` | Sends through any SMTP server |
| `RESET_ADMIN_TWO_STEP` | Set to `true` for one restart if the admin loses both their phone and recovery codes. The password is still needed. Remove it afterwards. |
| `JWT_PRIVATE_KEY` | Optional RSA key in PEM form. Otherwise one is generated and kept in the database. |

Without email, everything still works: staff copy activation and reset links from the screen, and messages show in the app.

### Free plan limits

- Tested with 3,000 students and 40,000 registrations inside the free plan's memory. The free processor is the limit: 100 students signing in at the same moment all get in, but the last waits over a minute. With half a processor it is about 12 seconds.
- Email providers cap daily messages on free plans. Importing students or opening a drive sends one email per student, so check the cap first.
- Render's free service sleeps when idle. The first request after that can take about a minute, and the site says so while it waits.
- Reminders, automatic closing and message delivery pause while the service sleeps and catch up when it wakes.
- Render's free database expires 30 days after it is created and is deleted 14 days later. Move to another host before then, as below.

### Moving to a database that does not expire

1. Create a free PostgreSQL database, for example at [Neon](https://neon.com), and copy its connection string. Leave the database empty.
2. At a quiet time, add it to the API's settings in Render as `PERMANENT_DATABASE_URL` and save. Leave `DATABASE_URL` as it is.
3. The next start copies every record, checks the counts and switches over. The admin's activity log then shows "Moved to the permanent database".

The old database is only read. If the copy fails, nothing is kept and the deploy fails, so the previous version keeps running. Removing `PERMANENT_DATABASE_URL` goes back to the old database, without any changes made since the move. Changes made in the minute or two while the new version starts are not copied.

Background checks rest when nobody uses the site, so a database with limited free hours can sleep.

## Training videos

Paste a YouTube link into a lesson, or an https link to an MP4 or WebM file. The editor checks that the video plays and reads its length.

- **YouTube:** unlisted videos work and stay out of search, but anyone with the link can watch them. Private videos do not play. The owner must allow embedding.
- **Your own files:** the server holding them must support range requests, or students cannot skip or resume. Do not store videos on Render: its free disk is wiped on every deploy.
- **Completion:** a lesson completes once 90% has been watched. Skipping ahead does not count, and the API limits progress to twice real time.
- **Suggestions:** a course is suggested to students who score below the pass mark in its related assessment, whose last mock interview on its topic scored under 6 out of 10, or who are candidates of its drive.

Sample courses are added only with the rest of the sample data, to an empty database. An existing site starts with an empty Training page.

## Interview times and resumes

- Each candidate holds one time per stage. The first to book gets it, and nobody can hold two interviews that overlap.
- Students can change or give up a time until 2 hours before it starts. After that only an officer can.
- A coming interview is freed when the candidate is no longer shortlisted for that stage.
- Resumes are PDFs up to 2 MB, stored in the database because Render's free disk is wiped on every deploy. 500 full-size resumes take about 1 GB, so check your database plan's limit.

## Offers

- A selected student counts as placed until they decline the offer or an officer withdraws it. After that they can register for other drives and leave the placement figures.
- A student can accept one offer. Only an officer can undo that, by withdrawing it.
- Pay is fixed once accepted. The joining date, location, note and letter can still change, and the student is told.
- An offer left unanswered at its deadline stays open to the officer, who can give more time or withdraw it.
- While a student holds an offer, their stage result cannot be changed and the drive cannot be cancelled.
- To upload many letters at once, put each roll number in its file name, such as `23CF001 offer.pdf`.

## Accounts

- Everyone uses the same sign-in page, and lands in their own area.
- **Admin**: one, from `ADMIN_EMAIL` and `ADMIN_PASSWORD`. There is no way to add another. Without email set up, a forgotten admin password cannot be reset from the site, so keep it safe.
- **Officers**: added by the admin, who sends each one a link.
- **Students**: added or imported by an officer. The first password is the part of their email before the @, usually the roll number. It only opens the page where they choose their own, and then stops working. Ask students to sign in soon, because until then a classmate could do it for them.

## Marks

- Marks a student sends change nothing until an officer approves them. Officers can still enter or import marks directly.
- A marksheet is a PDF or photo of up to 2 MB. Only that student and the staff can open it. It is deleted on approval, which keeps personal files and database size down.
- If a student changes their marks while an officer is checking them, the officer is asked to look again.

## Placement rules

By default a student who holds an offer cannot register for other drives, except where a drive allows it. The admin can also allow drives that pay at least a set package, drives that pay a set percentage more than the student's best offer, or require both. A drive with no yearly package never counts as higher paying.

## Activity log

It records changes to marks, student details, results, offers, drives, accounts and settings, with who made them and when. It starts empty when this version is first deployed. Phone numbers and personal emails are not copied into it. The site has no way to edit it, but someone with access to the database could.

## Skill match

The skills come from a fixed list in `Core/SkillCatalog.cs`, matched against the job description, the student's Skills field and the text of their resume. It cannot read a scanned resume. It is a guide for the student and never affects eligibility.

## Placement reports

- **Year by year** compares graduation years. Officers can type in figures for classes from before this site was used; these are marked as typed in.
- Figures cover active accounts, and follow the placement rule under Offers. They always match the overview.
- Average, median and highest package count every offer held, so a student with two offers counts twice.
- The Excel workbook also lists every student and every offer. It holds names, emails and pay, so share it with care.

## How it is organised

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

## Security

- Access tokens are signed with RS256 and last 30 minutes. The public key is at `/.well-known/jwks.json`.
- Refresh, activation and reset tokens are stored only as hashes. Links work once.
- Accounts lock for 10 minutes after five wrong passwords or two-step codes. Each code works once.
- Two-step sign-in is optional for the admin and officers. Recovery codes are stored only as hashes. The authenticator key is stored in the database, which has to read it to check codes.
- A reset link replaces the password but does not skip the second step. Deactivating an account ends its access at once.
- Officers cannot create, reset or deactivate staff accounts; only admins can.
- The server checks eligibility, deadlines and test timing. Correct answers are never sent during a test.
