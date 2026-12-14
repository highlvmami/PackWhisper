# Contributing

Thank you for wanting to contribute to PackWhisper. The Turkish version of this page is [CONTRIBUTING.md](CONTRIBUTING.md); both say the same thing.

## Before you start

- To report a bug or suggest a feature, open an issue. The templates list what to include.
- Before starting a large change, talk about it briefly in an issue so your effort is not wasted.
- Do not open a security problem as a public issue; follow the steps in [SECURITY.en.md](SECURITY.en.md).

## Development environment

You need the .NET 8 SDK, Node.js 20 or newer, and Npcap if you want to try live capture. Setup and test commands are in the [README](README.en.md).

```powershell
cd frontend; npm ci; npm test; npm run build; cd ..
dotnet test
```

Both test suites must pass before you open a pull request. CI runs the same commands on Windows.

## Rules

- Code, comments and commit messages are in English. Interface texts live in `content/i18n/tr.json` and `en.json`, and both are kept up to date.
- Packet contents are never stored anywhere. A change that writes packet payloads to the database, a log or a file is not accepted.
- The local server listens only on `127.0.0.1`. A change that loosens this is not accepted.
- No offensive features (scanning, forged packets, takeover) are added. The project is for learning and inspection.
- Gamification (badges, points, quests) and classroom or teacher features are outside the scope of the project.
- `PackWhisper.Deployment` and `PackWhisper.Installer` also build on .NET Framework 4.8, so do not use APIs that exist only in .NET 8 there.
- Add a test for every new feature. Test files do not use real traffic; they use samples generated with documentation addresses under `tests/fixtures`.
- In documents, avoid ornate language, emoji and needless bullet points; plain sentences are enough.

## Pull request

1. Fork the repository and create a branch from `main`.
2. Make small commits with a single purpose. The first line of the message should describe the change.
3. Run the tests, and add a screenshot if the interface changed.
4. Fill in the boxes in the template.

Your contribution is released under the project's [MIT licence](LICENSE).
