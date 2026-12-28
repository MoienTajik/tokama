#!/bin/sh
# Installs Tokama with Docker: makes the folder "tokama" here, gets compose.yaml, starts it.
# It installs nothing else, never uses sudo, and changes nothing that is already there.
# The same steps by hand: https://github.com/MojtabaTajik/tokama/blob/main/docs/install.md
#
# For whoever changes it: no option, no setting from outside, no sudo, nothing that the guide doesn't do.
set -eu

repo=https://github.com/MojtabaTajik/tokama
image=ghcr.io/mojtabatajik/tokama
guide=$repo/blob/main/docs/install.md

say() { printf '%s\n' "$*"; }
stop() { printf '\n%s\n' "$*" >&2; exit 1; }

# Something answers, or takes the connection and says nothing: only "refused" (7) means free.
port_is_free() {
  code=0
  curl -s -o /dev/null --noproxy '*' --max-time 3 "http://127.0.0.1:$1/" || code=$?
  [ "$code" -eq 7 ]
}

ask_port() {
  tries=0
  while ! port_is_free "$port"; do
    tries=$((tries + 1))
    # The script itself may be on standard input, so the answer comes from the terminal.
    # In ( ), because Ubuntu's sh ends the whole script when ":" can't open its input.
    if [ "$tries" -gt 5 ] || ! (: < /dev/tty) 2> /dev/null; then
      stop "Port $port is in use by another program, so nothing was installed. Stop that program and run this again, or choose a port by hand: $guide"
    fi
    printf 'Port %s is in use by another program. Which port should Tokama use instead (for example 8081)? ' "$port" > /dev/tty
    IFS= read -r answer < /dev/tty || stop "No answer, so nothing was installed. Run this again when you're ready."
    case $answer in
      '' | *[!0-9]* | 0* | ??????*) say "Please type a number from 1024 to 65535." ;;
      *) if [ "$answer" -ge 1024 ] && [ "$answer" -le 65535 ]; then port=$answer; else say "Please type a number from 1024 to 65535."; fi ;;
    esac
  done
}

main() {
  # With one of these set, "cd" or "docker compose" would work on something else than the folder and file made here.
  unset CDPATH COMPOSE_ENV_FILES COMPOSE_FILE COMPOSE_PROJECT_NAME

  command -v curl > /dev/null || stop "This script needs curl, and it isn't installed. Install curl and run this again."
  command -v docker > /dev/null || stop "Tokama runs in Docker, and Docker isn't installed. Get it at https://docs.docker.com/get-docker/ and run this again."
  docker compose version > /dev/null 2>&1 || stop "Docker is here, but Docker Compose isn't. Add it (https://docs.docker.com/compose/install/) and run this again."
  docker info > /dev/null 2>&1 || stop "Docker isn't running, or this user isn't allowed to use it. Start Docker, check that \"docker info\" works without sudo, and run this again."

  if [ -e tokama/compose.yaml ]; then
    say "Tokama is already set up in $(pwd)/tokama. Nothing was changed."
    say "To start or update it, run in that folder:  docker compose pull && docker compose up -d"
    exit 0
  fi
  if [ -n "$(docker ps -aq --filter label=com.docker.compose.project=tokama)" ]; then
    stop "This machine already has a Tokama, started from another folder, so nothing was changed. To see which folder:  docker compose ls -a"
  fi
  # "docker compose down" leaves no container, and the data stays.
  if docker volume inspect tokama_data > /dev/null 2>&1; then
    stop "This machine already has Tokama's data (the Docker volume tokama_data), so nothing was changed.
To start Tokama again with that data, run these three:
  mkdir -p tokama && cd tokama
  curl -fsSLO $repo/releases/latest/download/compose.yaml
  docker compose up -d
If you had changed compose.yaml, change it again before the last command.
Your password is the one you had. For a fresh start instead, see \"Remove Tokama\": $guide"
  fi

  port=8080
  ask_port

  # Only a new folder: a compose.override.yaml, an .env or a link that is there would take effect.
  rmdir tokama 2> /dev/null || :
  mkdir tokama 2> /dev/null ||
    stop "The folder tokama can't be made here, or it is there already with something in it, so nothing was changed. Run this in another folder."
  cd ./tokama
  trap 'rm -f compose.yaml.new compose.yaml.port' EXIT
  trap 'exit 1' HUP INT TERM
  curl -fsSL --proto '=https' --proto-redir '=https' --max-time 60 -o compose.yaml.new "$repo/releases/latest/download/compose.yaml" ||
    stop "Tokama's compose.yaml couldn't be downloaded, so nothing was started. Check your internet connection and run this again."
  grep -q "^    image: $image:" compose.yaml.new ||
    stop "The file that came down isn't Tokama's compose.yaml, so nothing was started. Something on the way changed it, a proxy or a sign-in page for example. Try from another network, or follow the steps by hand: $guide"
  if [ "$port" != 8080 ]; then
    sed "s/\"8080:8080\"/\"$port:8080\"/" compose.yaml.new > compose.yaml.port
    grep -q "\"$port:8080\"" compose.yaml.port ||
      stop "The port couldn't be written into compose.yaml, so nothing was started. Follow the steps by hand: $guide"
    mv compose.yaml.port compose.yaml.new
  fi
  mv compose.yaml.new compose.yaml

  say "Starting Tokama. The first time, Docker downloads it, which can take a minute or two."
  docker compose up -d < /dev/null ||
    stop "Docker couldn't start Tokama. Its reason is above. When that is fixed, start it with:  cd \"$(pwd)\" && docker compose up -d"

  waited=0
  until curl -fs -o /dev/null --noproxy '*' --max-time 5 "http://127.0.0.1:$port/health"; do
    waited=$((waited + 1))
    if [ "$waited" -ge 90 ]; then
      docker compose logs --tail 20 < /dev/null >&2 || true
      stop "Tokama started but doesn't answer yet. It may only need more time: try http://localhost:$port in a minute. If it still doesn't open, the lines above say why, and the guide says what to do for each: $guide
The whole log:  cd \"$(pwd)\" && docker compose logs"
    fi
    sleep 1
  done

  say ""
  say "Tokama is running:  http://localhost:$port"
  say "From another device on your network, use this machine's name or address in place of localhost."
  say ""
  say "Open it now and choose your password. Until you do, whoever opens that page first chooses it."
  say ""
  say "Its folder is $(pwd). Updates and everything else: $guide"
}

# At the very end: a download that breaks off half way runs nothing.
main
