# Security Policy

## Supported versions

Only the latest release of NORYVI receives security fixes.

## Reporting a vulnerability

**Please do not open a public issue for a security problem.**

Report it privately through GitHub: open the repository's **Security** tab and choose **Report a vulnerability**. Include:

- what the problem is and what an attacker could do with it,
- steps to reproduce it, or a proof of concept,
- the NORYVI version and the WebView2 version (menu ⋯ → About NORYVI).

You will receive an initial reply within 7 days.

## Scope

NORYVI is a shell around the Microsoft Edge WebView2 engine.

- **Bugs in NORYVI's own code** belong here. Examples: the ad blocker, tab handling, settings storage, and the engine switches NORYVI passes to WebView2.
- **Bugs in the rendering engine itself**, such as Chromium or V8 vulnerabilities, should be reported to Microsoft through the [Microsoft Security Response Center](https://msrc.microsoft.com/). The WebView2 Runtime updates itself through Windows, so NORYVI users receive those fixes automatically.

## Security-relevant defaults

Some memory-saving options trade away security. NORYVI keeps these **off** by default and documents the trade-off wherever they are offered:

- **Site isolation stays on.** Turning it off saves memory on some pages but weakens the protection that keeps one site from reading another site's data.
- **SmartScreen and the engine's other built-in protections are left enabled.**
