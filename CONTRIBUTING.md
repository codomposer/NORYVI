# Contributing to NORYVI

Thank you for helping. NORYVI has one goal that outranks every other: **use as little RAM as possible while still browsing the modern web**. Please keep that goal in mind for every change.

## Ways to help

- **Report bugs.** Open an issue using the bug template. Include your Windows version, the WebView2 version (menu ⋯ → About NORYVI) and, for memory problems, the text of the Memory details window (Ctrl+Shift+M).
- **Measure.** Run the benchmark (see below) on your hardware and share the results in an issue. Numbers from many different machines are valuable.
- **Fix issues.** Issues labelled `good first issue` are a good place to start.
- **Suggest features.** Open a feature request first, so we can agree on the design before you write code.

## Development setup

Requirements:

- Windows 10 or 11
- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- The Microsoft Edge WebView2 Runtime (included with Windows 11)
- Any editor. VS Code with the C# Dev Kit and Visual Studio both work.

```powershell
git clone <your fork URL>
cd NORYVI
dotnet build -c Release
.\bin\Release\net11.0-windows\win-x64\NORYVI.exe
```

To keep test runs separate from your everyday browsing profile, point NORYVI at a throwaway data folder:

```powershell
$env:NORYVI_HOME = "$env:TEMP\noryvi-dev"
.\bin\Release\net11.0-windows\win-x64\NORYVI.exe https://example.com
```

## The memory rule

Every pull request that could affect memory must include measurements taken **before and after** the change. Use the benchmark script:

```powershell
.\tools\bench\bench.ps1 -Configs "NORYVI default" -Pages wikipedia,hn,github
```

Add the output table to your pull request. A change that adds memory needs a strong reason, such as a security fix or a feature that users clearly need. Features that cost memory should be optional and turned off by default where possible.

Some guidelines:

- **Do not keep WebViews alive that the user cannot see.** Tabs must remain able to sleep and unload.
- **Avoid new dependencies.** Every DLL that is loaded costs memory in the shell process. Discuss any new NuGet package in an issue first.
- **Draw your own controls rather than adding child windows.** A window handle costs memory and stays alive. The tab strip, for example, draws every tab itself.
- **Avoid allocations in hot paths.** Code that runs for every request, such as the ad blocker, should allocate nothing.

## Code style

- C# with nullable reference types enabled. Formatting follows `.editorconfig`. Run `dotnet format` before committing.
- Keep files focused. See the code map in the [README](README.md#code-map).
- Write comments that explain *why*, especially for memory-related decisions.

## Pull requests

1. Fork the repository and create a branch from `main`, for example `fix/tab-close-crash` or `feat/bookmarks`.
2. Keep each pull request to a single change.
3. Make sure `dotnet build -c Release` succeeds with no warnings. CI checks this.
4. Fill in the pull request template, including memory measurements where relevant.
5. A maintainer reviews it. Expect questions about memory.

By contributing, you agree that your contributions are licensed under the [MIT License](LICENSE).

## Code of conduct

This project follows our [Code of Conduct](CODE_OF_CONDUCT.md). Please be kind.
