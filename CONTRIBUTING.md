# Contribute to One App

Nobody pushes directly to `main`, including the owner. Every change goes through a pull
request and must pass CI.

## Steps

1. For a large change, open an issue first so we can agree on the direction.
2. Fork the repository and create a branch.
3. Make one focused change. Add or update a test when behavior changes.
4. Run the checks below.
5. Open a pull request to `main` and fill in the template.
6. CI builds the app and runs the tests. For outside contributors, the owner starts CI
   after a first look at the change.
7. The owner reviews and merges the pull request.

## Checks

```powershell
dotnet build tests/OneApp.RecoveryTests -warnaserror
dotnet build tests/OneApp.LaunchTests -warnaserror
dotnet format src/OneApp/OneApp.csproj --verify-no-changes
dotnet run --no-build --project tests/OneApp.RecoveryTests
dotnet run --no-build --project tests/OneApp.LaunchTests
powershell -ExecutionPolicy Bypass -File tests/Install-OneApp.Tests.ps1
```

If you change navigation, media, popups or recovery, also run the checks that start a real
web engine in a separate temporary profile:

```powershell
dotnet run --project tests/OneApp.RecoveryTests -- --browser
dotnet run --project tests/OneApp.RecoveryTests -- --browser --settings-crash
```

`-- --settings-preview` saves pictures of the app's screens in `artifacts`. Use them when
you change the interface.

## Rules

- **Never commit personal data.** This includes the `OneAppProfile` folder, cookies, tokens,
  logs, and pictures that show an account, messages or recommendations.
- Do not bypass sign-in, bot checks or other protections of a service.
- Do not send account data, cookies or sessions off the user's PC.
- Do not reload a service on a switch.
- Discuss a new dependency in an issue first.
- If you add a source file, also list it in `packaging/release-inputs.json`.

Your contribution is licensed under the [MIT License](LICENSE).
