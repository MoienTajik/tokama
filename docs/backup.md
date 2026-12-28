# Backups and putting a copy back (restore)

Run all the `docker compose` commands below in the folder that holds your `compose.yaml`.

## What Tokama does by itself

Tokama copies its database every night and before every update. The copies sit beside the database, on the same disk.
If that disk dies, they die with it, so take them somewhere else now and then.

The newest seven nightly copies stay, and the newest three from before an update. What a restore replaced stays for
7 days. No nightly copy is made while no password is set.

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
