# Deploying CampusFlow

The two sites need each other's address. Deploy the API first, then the website, then set `FRONTEND_URL`.

## 1. API and database on Render

1. In Render choose **New > Blueprint** and pick this repository. `render.yaml` creates the API and a PostgreSQL database.
2. When asked, enter `ADMIN_EMAIL` (your email). For `FRONTEND_URL`, enter the Vercel address you expect; you can correct it in step 3.
3. When it is live, copy the address, such as `https://campusflow-api.onrender.com`. Opening it shows the API documentation.
4. In the service's **Environment** tab, read the generated `ADMIN_PASSWORD` and `DEMO_PASSWORD`.

## 2. Website on Vercel

1. Choose **Add New > Project** and import this repository. Leave the root directory as it is; `vercel.json` holds the build settings.
2. Add the environment variable `API_BASE_URL` with your Render address.
3. Deploy. The build installs the .NET SDK, so it takes a few minutes.

## 3. Connect them

In Render, set `FRONTEND_URL` to the exact Vercel address, such as `https://campus-flow.vercel.app`. If signing in says it cannot reach the server, check this value first.

## Settings for the API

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

## Free plan limits

- Tested with 3,000 students and 40,000 registrations inside the free plan's memory. The free processor is the limit: 100 students signing in at the same moment all get in, but the last waits over a minute. With half a processor it is about 12 seconds.
- Email providers cap daily messages on free plans. Importing students or opening a drive sends one email per student, so check the cap first.
- Render's free service sleeps when idle. The first request after that can take about a minute, and the site says so while it waits.
- Reminders, automatic closing and message delivery pause while the service sleeps and catch up when it wakes.
- Render's free database expires 30 days after it is created and is deleted 14 days later. Move to another host before then, as below.

## Moving to a database that does not expire

1. Create a free PostgreSQL database, for example at [Neon](https://neon.com), and copy its connection string. Leave the database empty.
2. At a quiet time, add it to the API's settings in Render as `PERMANENT_DATABASE_URL` and save. Leave `DATABASE_URL` as it is.
3. The next start copies every record, checks the counts and switches over. The admin's activity log then shows "Moved to the permanent database".

The old database is only read. If the copy fails, nothing is kept and the deploy fails, so the previous version keeps running. Removing `PERMANENT_DATABASE_URL` goes back to the old database, without any changes made since the move. Changes made in the minute or two while the new version starts are not copied.

Background checks rest when nobody uses the site, so a database with limited free hours can sleep.
