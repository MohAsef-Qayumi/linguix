# Contributing to Linguix

Bug reports, ideas and pull requests are welcome.

## Build

You need Windows 10 or 11. There is no SDK to install.

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Run the tests after building. They need no internet:

```powershell
powershell -ExecutionPolicy Bypass -File .\tests\run-tests.ps1
```

## Dari, Persian and Pashto corrections

You don't need to write code to help. If a translation is wrong or missing, open an issue with the English word, the translation shown, and the one you'd expect. Pashto has the least coverage, so it helps most there.

## Pull requests

- Open an issue first for anything large.
- Keep each pull request to one change, and say how you tested it.
- The compiler that ships with Windows supports C# 5, so newer syntax (`$"..."`, `?.`, `nameof`) won't build.
- Keep the app free of extra installs and packages.

By contributing, you agree that your work is released under the project's license.
