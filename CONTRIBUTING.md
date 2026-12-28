# Contributing

Thanks for helping. For a big change, open an issue first, so you don't build something that won't be merged.

## Sign off every commit

Each commit needs a `Signed-off-by` line with the same email address as its author. It says that you wrote the change,
or may pass it on, under the project's license: the [Developer Certificate of Origin](https://developercertificate.org/).

```sh
git commit -s
```

To fix the last commit, use `git commit --amend -s`. A check on every pull request looks for the line. Please don't add
`Co-Authored-By` lines. There is no contributor agreement; you keep the rights to your code.

## Build and test

You need:

- the .NET 10 SDK (the version is in `global.json`)
- Docker, running: the tests start a real PostgreSQL in a container
- PowerShell, once, to install the test browser

```sh
dotnet build
pwsh tests/Tokama.Tests/bin/Debug/net10.0/playwright.ps1 install chromium
dotnet test
```

Before you open a pull request:

```sh
dotnet format --verify-no-changes
git add -A && bash .github/scripts/check-build-files.sh
```

Warnings are errors. A bug fix comes with a test that fails without it.

## Add a starter topic

Starter topics are what a new user can pick from. They live in one file,
`src/Tokama/Features/Tags/starter-tags.json`. Add an entry like this to its `tags` list:

```json
{
  "key": "gardening",
  "label": "Gardening",
  "description": "Growing food and flowers at home.",
  "topics": "- [high] Vegetables: what to sow and when\n- [low] Garden tools: only when they save work",
  "feeds": ["https://garden.example/feed.xml"]
}
```

- Only public feeds: no login, no token in the address, nothing that only has paid articles.
- No paid placement and no affiliate links.
- `https` addresses with a host name, not an IP address.
- At most 40 entries in the file and 15 feeds in an entry. The key is 2 to 32 small letters, digits or hyphens. The
  label is one line of at most 40 characters, the description one line of at most 160, and the `topics` text at most
  1,000.
- The `topics` text is used in the instructions for the AI, so write it as a description of interests and nothing else.

`dotnet test` checks the rules. It does not fetch the feeds, so open each one yourself before you send it. The
maintainer may decline any entry.
