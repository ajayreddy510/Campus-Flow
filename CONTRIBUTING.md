# Contributing

1. Set the project up as described in [Run it on your computer](README.md#run-it-on-your-computer).
2. Create a branch from `main` and keep each change to one topic.
3. Add or update a test. The tests call the real API over HTTP; `tests/CampusFlow.Tests/TestApp.cs` has the helpers.
4. Run `dotnet test`, then open a pull request. The same tests run there on SQLite and PostgreSQL.

## House rules

- **.NET only.** The API and the website are both C#. JavaScript is limited to small browser helpers in `wwwroot/js`.
- **Never commit real student data.** This repository is public. Use made-up names and `.example` emails in tests, samples and screenshots.
- **Never commit secrets.** Settings come from environment variables; see the [deployment guide](docs/DEPLOYMENT.md#settings-for-the-api).
- **One place for each rule.** Eligibility is decided only in `EligibilityEvaluator`, and who counts as placed only in `DriveRegistration.HoldsOffer`.
- **Plain words on screen.** Say what happened and what to do next.

Pushing to `main` updates the live site, so merge only when the tests pass.
