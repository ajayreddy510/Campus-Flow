# How CampusFlow works

The rules behind each part of the site, for admins and placement officers.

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
- **Students**: added or imported by an officer. The Students page tells officers what the first password is. It only opens the page where students choose their own, and then stops working. Ask students to sign in soon, because until then someone else could do it for them.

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
