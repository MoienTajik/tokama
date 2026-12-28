# Third-party code, fonts and pictures

## In the repository

| What | Where | License |
|---|---|---|
| [Mozilla Readability](https://github.com/mozilla/readability) 0.6.0 | `extension/vendor/` | Apache-2.0, notice beside it |
| Transcript reader ported from [Implighter](https://github.com/MojtabaTajik/Implighter) | `extension/youtube.js` | MIT, notice in the file |
| [Lucide](https://lucide.dev) icons | `src/Tokama/Shared/Web/Components/Icon/` | ISC, notice beside them |
| Inter and JetBrains Mono fonts | `src/Tokama/wwwroot/shared/`, `extension/fonts/` | SIL Open Font License 1.1, notices beside them |
| Book cover photos | `src/Tokama/Features/Books/Covers/` | CC0 1.0, source of each in `LICENSES.md` |

## Packages the app is built with

| Package | License |
|---|---|
| ASP.NET Core and Entity Framework Core (Microsoft) | MIT |
| System.ServiceModel.Syndication | MIT |
| AngleSharp | MIT |
| MailKit and MimeKit | MIT |
| Anthropic .NET SDK | Apache-2.0 |
| NodaTime | Apache-2.0 |
| EFCore.NamingConventions | Apache-2.0 |
| Npgsql | PostgreSQL License |
| SQLitePCLRaw | Apache-2.0 |
| SQLite, inside SQLitePCLRaw's `e_sqlite3` library | Public domain |

Versions are in `Directory.Packages.props`. Packages used only by the tests are listed there too.
