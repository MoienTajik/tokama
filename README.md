# Tokama

**You can't install Tokama yet.** There is no release and no ready image. The code here is being turned into an app
you run yourself. To try it, [build it from this source](docs/install.md).

Tokama reads your feeds and ranks what is new against a plain-text list of what you care about. On your schedule it
puts the picks on one page. Every pick says why it was chosen and quotes the item, and code checks that the quote is
really there.

## What is built

- Feeds: add them one by one, or import and export OPML. A set of starter topics comes with the app.
- Your interests as plain text that you can edit.
- A digest on the days and times you choose, with feedback buttons on the picks.
- A weekly e-book made from your saved pages and the picks you marked as worth it, to download or send to a Kindle.
  In a thin week other picks fill it up.
- Email notices through your own mail server.

You bring your own AI API key. Tokama sends this to the AI provider:

- to choose the picks: your list of interests, the new feed items, your recent picks, and the titles of picks you
  marked as not interesting, with the reason
- to write the note on a saved page: its title and text
- to write and check the weekly book: the titles, sites and texts of what goes into it

The app also asks GitHub once a day for a newer version. It sends nothing about you, though GitHub sees your network
address, as any website does. You can switch this off under Settings, About.

The code for saving a page from your browser is there, both the app's side and the extension in `extension/`. The
extension connects to your own installation. It isn't in a browser store yet.

## Where it is going

One person, one container, one data folder, with SQLite. Today it still runs on PostgreSQL. The
[decision log](docs/DECISIONS.md) has what is settled.

## Build and test

You need the .NET 10 SDK, a running Docker daemon and PowerShell.

```sh
dotnet build
pwsh tests/Tokama.Tests/bin/Debug/net10.0/playwright.ps1 install chromium   # once
dotnet test
```

[CONTRIBUTING.md](CONTRIBUTING.md) has the details, and [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md) explains how the
code is laid out.

Built with the help of AI coding agents; every change is reviewed and tested.

## License

Copyright 2026 Moji Tajik. [MIT License](LICENSE.md). The Tokama name, logo and mascot are not covered by the license.
Other people's code, fonts and pictures are listed in [THIRD-PARTY.md](THIRD-PARTY.md).
