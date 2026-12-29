#!/bin/bash
# Runs install.sh against a made-up docker and curl, with the shell given: dash, bash, busybox sh. Nothing leaves this
# machine. The real run against the image is in check-image.sh.
# shellcheck disable=SC2016,SC2034 # the checks are text on purpose: is() runs them
set -euo pipefail
root=$(cd "$(dirname "$0")/../.." && pwd)
failed=0
[ $# -gt 0 ] || set -- sh
shell=("$@")
command -v "${shell[0]}" > /dev/null || { echo "No ${shell[0]} on this machine" >&2; exit 1; }
scratch=$(mktemp -d)

new() {
  box=$(mktemp -d "$scratch/XXXXXX"); mkdir "$box/bin" "$box/home"; : > "$box/calls"
  export BOX=$box COMPOSE=$root/compose.yaml TAKEN='' BROKEN='' OLD='' VOLUME='' SICK='' CURLFAIL=''
  cat > "$box/bin/docker" <<'E'
#!/bin/bash
echo "docker $* file=${COMPOSE_FILE:-none} project=${COMPOSE_PROJECT_NAME:-none} env=${COMPOSE_ENV_FILES:-none} cdpath=${CDPATH:-none}" >> "$BOX/calls"
case "$1 ${2:-}" in
  "compose version") [ "$BROKEN" != compose ] ;;
  "info ") [ "$BROKEN" != daemon ] ;;
  "ps -aq") echo "$OLD" ;;
  "volume inspect") [ -n "$VOLUME" ] ;;
  "compose up") [ "$BROKEN" != up ] ;;
esac
E
  cat > "$box/bin/curl" <<'E'
#!/bin/bash
echo "curl $*" >> "$BOX/calls"
url=${!#}; out=; while [ $# -gt 0 ]; do [ "$1" = -o ] && out=$2; shift; done
case $url in
  https://*) [ -z "$CURLFAIL" ] || { echo "half a" > "$out"; exit 22; }; cp "$COMPOSE" "$out" ;;
  */health) [ -z "$SICK" ] || exit 7 ;;
  *) p=${url#http://127.0.0.1:}; p=${p%/}; case " $TAKEN " in *" $p "*) exit "${TAKENCODE:-0}" ;; *) exit 7 ;; esac ;;
esac
E
  printf '#!/bin/sh\n' > "$box/bin/sleep"
  printf '#!/bin/sh\necho "sudo $*" >> "$BOX/calls"\n' > "$box/bin/sudo"
  chmod +x "$box"/bin/*
}

# Piped in, as people run it, and without a terminal.
go() {
  code=0
  (cd "$box/home" && PATH="$box/bin:$PATH" python3 -I -c 'import os,sys; os.setsid(); os.execvp(sys.argv[1], sys.argv[1:])' \
    "${shell[@]}" < "${SCRIPT:-$root/install.sh}") > "$box/out" 2>&1 || code=$?
}
is() { if eval "$2"; then echo "ok   $1"; else echo "FAIL $1"; sed 's/^/     /' "$box/out"; failed=1; fi; }
untouched='[ $code = 1 ] && [ -z "$(ls -A "$box/home")" ]'

new; go
is "fresh: starts, asks for the password, names the folder" '[ $code = 0 ] && grep -q "choose your password" "$box/out" && grep -q "Its folder is .*/home/tokama\." "$box/out" && cmp -s "$COMPOSE" "$box/home/tokama/compose.yaml" && [ "$(ls -A "$box/home/tokama")" = compose.yaml ]'
is "no sudo" '! grep -q "^sudo" "$box/calls"'
echo "# mine" >> "$box/home/tokama/compose.yaml"; before=$(cat "$box/home/tokama/compose.yaml"); : > "$box/calls"; go
is "a second run changes nothing and starts nothing" '[ $code = 0 ] && [ "$before" = "$(cat "$box/home/tokama/compose.yaml")" ] && ! grep -q "compose up" "$box/calls"'
new; mkdir -p "$box/other/tokama"; echo "# theirs" > "$box/other/tokama/compose.yaml"
export CDPATH="$box/other" COMPOSE_ENV_FILES=/elsewhere.env COMPOSE_FILE=/elsewhere.yaml COMPOSE_PROJECT_NAME=other; go
unset CDPATH COMPOSE_ENV_FILES COMPOSE_FILE COMPOSE_PROJECT_NAME
is "settings from outside are dropped" '[ $code = 0 ] && grep -q "compose up -d file=none project=none env=none cdpath=none" "$box/calls" && ! grep -q -e elsewhere -e project=other "$box/calls"'
is "CDPATH does not lead into another folder" '[ "$(cat "$box/other/tokama/compose.yaml")" = "# theirs" ] && cmp -s "$COMPOSE" "$box/home/tokama/compose.yaml"'

refused='[ $code = 1 ] && grep -q "Run this in another folder" "$box/out" && ! grep -q "compose up" "$box/calls" && [ ! -e "$box/home/tokama/compose.yaml" ]'
for name in compose.override.yaml .env notes.txt; do
  new; mkdir "$box/home/tokama"; echo mine > "$box/home/tokama/$name"; go
  is "a folder with $name in it: refused" "$refused"' && [ "$(cat "$box/home/tokama/'"$name"'")" = mine ]'
done
new; mkdir "$box/elsewhere"; ln -s "$box/elsewhere" "$box/home/tokama"; go
is "a link in place of the folder: refused" "$refused"' && [ -z "$(ls -A "$box/elsewhere")" ]'
new; mkdir "$box/home/tokama"; go; is "an empty folder is taken" '[ $code = 0 ] && cmp -s "$COMPOSE" "$box/home/tokama/compose.yaml"'
for b in compose daemon; do new; BROKEN=$b; go; is "docker broken ($b): stops, makes nothing" "$untouched"; done
new; OLD=abc; go; is "a Tokama from another folder: stops, makes nothing" "$untouched"
new; VOLUME=1; go; is "data without a container: stops, shows how to start it" "$untouched"' && grep -qx "  mkdir -p tokama && cd tokama" "$box/out" && grep -qx "  docker compose up -d" "$box/out" && grep -qx "If you had changed compose.yaml, change it again before the last command." "$box/out" && grep -q "see \"Remove Tokama\"" "$box/out"'
new; TAKEN=8080; go; is "port taken, no terminal: stops, makes nothing" "$untouched"
new; TAKEN=8080; export TAKENCODE=28; go; unset TAKENCODE; is "a port that takes the connection and is silent counts as taken" "$untouched"
new; CURLFAIL=1; go; is "download fails: no compose.yaml, not started" '[ $code = 1 ] && [ -z "$(ls -A "$box/home/tokama")" ] && ! grep -q "compose up" "$box/calls"'
CURLFAIL=''; go; is "a second try after a failed download works" '[ $code = 0 ] && cmp -s "$COMPOSE" "$box/home/tokama/compose.yaml"'
new; echo "services: {}" > "$box/other"; COMPOSE=$box/other; go; is "another file: refused, not started" '[ $code = 1 ] && [ -z "$(ls -A "$box/home/tokama")" ] && ! grep -q "compose up" "$box/calls"'
new; BROKEN=up; go; is "start fails: says how to try again" '[ $code = 1 ] && grep -q "start it with:  cd \".*/home/tokama\" && docker compose up -d" "$box/out"'
new; SICK=1; go; is "never healthy: shows the log, exit 1" '[ $code = 1 ] && grep -q "compose logs --tail" "$box/calls" && grep -q "The whole log:  cd \".*/home/tokama\" &&" "$box/out"'

# Cut off after every line, and inside the last one: nothing may run.
cut_off() { SCRIPT=$box/cut go; [ ! -s "$box/calls" ] && [ -z "$(ls -A "$box/home")" ]; }
bad=""
n=$(wc -l < "$root/install.sh")
for i in $(seq 1 $((n - 1))); do new; head -n "$i" "$root/install.sh" > "$box/cut"; cut_off || bad="$bad line $i"; done
for part in m ma mai; do new; { head -n $((n - 1)) "$root/install.sh"; printf %s "$part"; } > "$box/cut"; cut_off || bad="$bad $part"; done
is "cut off anywhere: nothing runs$bad" '[ -z "$bad" ]'

# With a terminal: wrong answers, a taken port, a free one.
new; TAKEN="8080 8081"; code=0
python3 -I - "$root/install.sh" "$box" "${shell[@]}" > "$box/out" 2>&1 <<'E' || code=$?
import os, pty, sys, time, select
script, box, *shell = sys.argv[1:]
pid, fd = pty.fork()
if pid == 0:
    os.chdir(box + '/home'); os.environ['PATH'] = box + '/bin:' + os.environ['PATH']
    f = os.open(script, os.O_RDONLY); os.dup2(f, 0); os.execvp(shell[0], shell)
out = b''; answers = [b'abc\n', b'80\n', b'8081\n', b'9000\n']; asked = 0; end = time.time() + 20
while time.time() < end:
    if select.select([fd], [], [], .5)[0]:
        try: d = os.read(fd, 4096)
        except OSError: break
        if not d: break
        out += d
        if out.count(b'8081)? ') > asked and answers: asked += 1; os.write(fd, answers.pop(0))
print(out.decode()); sys.exit(os.waitstatus_to_exitcode(os.waitpid(pid, 0)[1]))
E
is "asks until a port is free, changes only that line" '[ $code = 0 ] && [ "$(diff "$COMPOSE" "$box/home/tokama/compose.yaml" | grep -c "^>")" = 1 ] && grep -q "\"9000:8080\"" "$box/home/tokama/compose.yaml" && grep -q "localhost:9000" "$box/out"'
exit "$failed"
