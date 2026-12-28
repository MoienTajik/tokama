# Decisions

What holds when Tokama is first published. A change of mind gets a new entry that says so.

## You run it yourself

Tokama is an open source app that you host. There is no hosted version to sign up for.

## One person per installation

No sign-up, no accounts for other people, one password. A user or profile id still in the code is left over and goes.
Rejected: keeping one fixed user row, which would stay in every query and test for good.

## SQLite

The database is a file in the app's data folder, so there is no database server to run. Not built yet: the app still
uses PostgreSQL.

## MIT

Anyone may use, change and pass on the code, in closed products too, as long as the copyright and license text stay with it.
The name, the logo and the mascot are not covered.
Rejected: AGPL-3.0, which makes whoever offers a changed version over a network share the changes.

## No admin area

One person needs no operator's panel. A problem with a feed or a digest shows on the Feeds or Today page.

## Code checks every pick

The model ranks. Code accepts a pick only when the item, the topic and the quoted evidence are real. A model can be
wrong, and feed text can try to steer it.

## The model has no tools

It gets text and returns text. It can't fetch, send or change anything, even when a feed carries instructions that ask
it to.

## Contributions are signed off

Code from others is welcome with a `Signed-off-by` line on each commit. There is no contributor agreement, so
contributors keep their rights and a later license change would need their agreement.
