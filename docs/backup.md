# Backups and putting a copy back (restore)

Run all the `docker compose` commands below in the folder that holds your `compose.yaml`.

## What Tokama does by itself

Tokama copies its database every night and before every update. The copies sit beside the database, on the same disk.
If that disk dies, they die with it, so take them somewhere else now and then.

The newest seven nightly copies stay, and the newest three from before an update. What a restore replaced stays for
7 days. No nightly copy is made while no password is set.

## When the nightly copy fails

When no nightly copy has worked for more than 3 days, Today says so. Your Tokama still runs, but if the database gets
damaged, the newest copy you can go back to is an old one, or there is none. While there is no copy at all, the line
waits until your oldest feed or save is 3 days old. It goes away by itself when a copy works again.

The line names the reason when Tokama knows it. For every other reason, look at the log:

```sh
docker compose logs --since 1h tokama
```

You should see a line that contains `The nightly copy failed:`, followed by what went wrong. Tokama tries again every
few minutes.

### The disk is full

A copy needs as much free space as the database is large, and 64 MB more. Free some space on the disk that holds
Tokama's data. Each version you built is still there as an image. This shows the name of the image you run:

```sh
docker compose config --images
```

This lists every image with its number:

```sh
docker image ls
```

This removes a version of Tokama that you no longer run, here 0.9.0. In place of `<image>`, write the name before the
colon. Going back to that version then needs you to build it again.

```sh
docker image rm <image>:0.9.0
```

You should see lines that start with `Untagged:` or `Deleted:`.

### Tokama can't write to its backups folder

The folder belongs to another user, often after files were copied into it as `root`. This gives it back to Tokama's
user, 1654:

```sh
docker run --rm --network none -v tokama_data:/data busybox sh -c 'chown -R 1654:1654 /data/backups && chmod -R u+rwX,go-rwx /data/backups'
```

You should see no output. With a folder of your own in place of the volume, say `data`, run
`sudo chown -R 1654:1654 data/backups` and `sudo chmod -R u+rwX,go-rwx data/backups`.

### Tokama can't open its backups folder

Tokama can't even look into the folder, so it can't tell whether there is a copy. Give the folder back to Tokama's user
with the command above. If you made `backups` a link or a mount of your own, check that it is there and that user 1654
may open it.

The log may say nothing about it yet, when the day's copy was made before the folder changed. Don't count on a restart
to show more: with such a folder Tokama doesn't start, and the log says `Tokama can't use the files of its database.`
Give the folder back first.

### See that it works again

Tokama makes the copy at its next try. This starts it again, so that it tries at once:

```sh
docker compose restart
```

Then look at the log as above. You should see a line that contains `Nightly copy written:` and the copy's name, and the
line on Today is gone. The date in the name is that of the last 03:00 UTC, so early in the night it is yesterday's. A
copy that is there already for that date is not made again.

## Take the copies somewhere else

This takes the copies to the folder you are in. It works while Tokama runs.

```sh
docker cp "$(docker compose ps -aq tokama)":/data/backups/. ./tokama-backups
```

You should now see the copies in `tokama-backups`. A copy holds everything in your Tokama, and the hash of your
password. Keep it private.

The copies don't hold the keys that open your AI key and your mail password. Those are in `keys/`, in the data folder.

## Everything, with the keys, for a new machine

Stop Tokama first. A copy of files that are in use can be broken without looking broken. This writes the whole data
folder into one file, then starts Tokama again.

```sh
docker compose stop
(umask 077; docker run --rm --network none -v tokama_data:/data:ro busybox tar -C /data -cf - . > tokama-data.tar)
docker compose start
```

In PowerShell on Windows, use this as the second line, because `>` damages the file there:

```powershell
docker run --rm --network none -v tokama_data:/data:ro -v "${PWD}:/out" busybox tar -C /data -cf /out/tokama-data.tar .
```

You should now have `tokama-data.tar`. Whoever has this file can read your AI key and your mail password.

With a folder of your own in place of the volume, write its full path where these commands say `tokama_data`, or
`./data` for a folder beside `compose.yaml`. A bare name such as `data` means a volume, and you would copy an empty
one.

## Put a nightly copy back

Stop Tokama, then look at your copies.

```sh
docker compose stop
docker compose run --rm tokama restore
```

You should see a list, the newest first. Run the command again with a name from the list at the end, then start Tokama.

```sh
docker compose run --rm tokama restore tokama-2026-12-28.db
docker compose up -d
```

You should see `Put back:` and the name. What was there before is kept for 7 days, under a name that starts with
`replaced-`. Unless it was damaged, you can undo this: put that one back in the same way.

Then sign in again: every browser and extension is signed out, and the password is the one you had on the day of the
copy.

## Move to a new machine

Put the keys back before the first start. After one start without them Tokama can no longer read your AI key and your
mail password, and you enter both again.

On the new machine, put your `compose.yaml` and `tokama-data.tar` in one folder. This makes the volume without starting
Tokama, fills it, and starts.

```sh
docker compose create
docker run --rm -i --network none -v tokama_data:/data busybox tar -C /data -xpf - < tokama-data.tar
docker compose up -d
```

In PowerShell on Windows, use this as the second line:

```powershell
docker run --rm --network none -v tokama_data:/data -v "${PWD}:/in" busybox tar -C /data -xpf /in/tokama-data.tar
```

You should be able to sign in with the password you had.

## Only the database, without the keys

Your disk died and all you have is a copy from tokama-backups? On the new machine, in the folder with compose.yaml, put
it back before the first start.

```sh
docker compose run --rm -T tokama restore - < tokama-backups/tokama-2026-12-28.db
docker compose up -d
```

PowerShell has no `<`. Use this in place of the first line:

```powershell
cmd /c "docker compose run --rm -T tokama restore - < tokama-backups/tokama-2026-12-28.db"
```

You should see `Put back: your file.` Sign in with the password of the day of the copy, then enter your AI key and your
mail password again. Put back only copies that your own Tokama made.

## After an update that went wrong

Before an update changes the database, Tokama copies it. The copy's name starts with `before-` and the new version.

Stop Tokama and look for that name.

```sh
docker compose stop
docker compose run --rm tokama restore
```

Run the command again with the name at the end. No such name in the list? Then that update didn't change the database:
put no copy back.

```sh
docker compose run --rm tokama restore before-1.5.0-from-1.4.2-20261220-091500.db
```

In `compose.yaml`, end the image line with the version you had before the update, for example `:1.4.2`. Then start it.

```sh
docker compose up -d
```

## What can happen after you put a copy back

A copy brings back the password of its day. If you changed your password since then because somebody else knew it,
change it again as soon as you have signed in. Every browser and extension is signed out, so sign in again and connect
your extension again.

Don't know that password any more? Set a new one: `docker compose exec tokama tokama reset-password`

One digest and one email may come a second time, because the copy doesn't know they went out.
