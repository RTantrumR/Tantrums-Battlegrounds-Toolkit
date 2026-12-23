#!/usr/bin/env bash
# Tantrum's Battlegrounds Toolkit on Linux.
#
#   ./install.sh              install (or update) and add the toolkit to the applications menu: the Setup next to
#                             this script or, in a clone of the repository, the toolkit built there
#   ./install.sh --uninstall  remove the toolkit and its menu entry
#   ./install.sh --start      what the menu entry runs
#
# The toolkit is a Windows program that reads the game through Wine, so it has to run in the same Wine
# session as Battle.net and Hearthstone: same prefix, same Wine or Proton build, same sync settings
# (Wine refuses a program whose fsync setting differs from the session's). All of that is read from the
# running Battle.net, whichever launcher started it.

set -u

NAME="Tantrum's Battlegrounds Toolkit"
EXE=TantrumsToolkitStandalone.exe
HERE=$(dirname "$(readlink -f "${BASH_SOURCE[0]}")")
DATA=${XDG_DATA_HOME:-$HOME/.local/share}
HOME_DIR=$DATA/tantrums-bg-toolkit
MENU=$DATA/applications/tantrums-bg-toolkit.desktop
LOG=$HOME_DIR/run.log
WAIT=600   # seconds --start waits for Battle.net
# A self-built copy's folder in drive_c. Not the Setup's: the toolkit replaces a copy there with the next release.
BUILT=TantrumsBattlegroundsToolkit-built

declare -A GAME_ENV   # the environment of the running Battle.net or Hearthstone
GAME_PID=
PREFIX=               # the folder that holds drive_c

say()  { printf '\033[1;36m==>\033[0m %s\n' "$*"; }
die()  { printf '\033[1;31m!!\033[0m %s\n' "$*" >&2; notify "$*"; exit 1; }
# From the menu there is no terminal to read.
notify() {
  [ "${MODE:-}" = start ] || return 0
  if command -v notify-send >/dev/null; then notify-send -a "$NAME" -i "$HOME_DIR/toolkit.png" "$NAME" "$*" 2>/dev/null
  elif command -v kdialog >/dev/null; then kdialog --title "$NAME" --passivepopup "$*" 8 2>/dev/null
  fi
  return 0
}

# ---- the running game ----

# argv[0] of a Wine process is its Windows path; its thread name is not reliable (programs rename it).
windows_name() {
  local argv0=
  { IFS= read -r -d '' argv0 < "/proc/$1/cmdline"; } 2>/dev/null
  argv0=${argv0##*\\}
  printf '%s' "${argv0##*/}"
}

read_env() {
  local entry
  GAME_ENV=()
  while IFS= read -r -d '' entry; do
    [[ $entry == *=* && $entry != =* ]] && GAME_ENV["${entry%%=*}"]=${entry#*=}
  done 2>/dev/null < "/proc/$1/environ"
  [ ${#GAME_ENV[@]} -gt 0 ]
}

prefix_of_env() {
  local dir=${GAME_ENV[STEAM_COMPAT_DATA_PATH]:-}
  if [ -n "$dir" ]; then
    [ -d "$dir/pfx/drive_c" ] && dir=$dir/pfx
  else
    dir=${GAME_ENV[WINEPREFIX]:-${GAME_ENV[HOME]:-$HOME}/.wine}
  fi
  readlink -f "$dir"
}

# Finds Battle.net or Hearthstone; with $1, only in that prefix.
find_game() {
  local want=${1:-} proc pid name
  for proc in /proc/[0-9]*; do
    pid=${proc#/proc/}
    [ -O "$proc" ] || continue
    name=$(windows_name "$pid")
    case ${name,,} in battle.net.exe|hearthstone.exe) ;; *) continue;; esac
    read_env "$pid" || continue
    PREFIX=$(prefix_of_env)
    [ -n "$want" ] && [ "$PREFIX" != "$want" ] && continue
    GAME_PID=$pid
    return 0
  done
  return 1
}

toolkit_running() {
  local proc name
  for proc in /proc/[0-9]*; do
    [ -O "$proc" ] || continue
    name=$(windows_name "${proc#/proc/}")
    [ "${name,,}" = "${EXE,,}" ] || continue
    ( read_env "${proc#/proc/}" && [ "$(prefix_of_env)" = "$1" ] ) && return 0
  done
  return 1
}

in_flatpak() { [ -n "${GAME_ENV[FLATPAK_ID]:-}" ] || [ -e "/proc/$GAME_PID/root/.flatpak-info" ]; }

# ---- running a Windows program in the game's session ----

find_umu() {
  local proc arg path
  # The one the launcher is using now.
  for proc in /proc/[0-9]*; do
    [ -O "$proc" ] || continue
    while IFS= read -r -d '' arg; do
      case $arg in */umu-run|*/umu_run.py) [ -f "$arg" ] && { printf '%s' "$arg"; return 0; };; esac
    done 2>/dev/null < "$proc/cmdline"
  done
  command -v umu-run && return 0
  for path in "$DATA/lutris/runtime/umu" /usr/local/share/umu /usr/share/umu /opt/umu; do
    for arg in umu-run umu_run.py; do
      [ -f "$path/$arg" ] && { printf '%s' "$path/$arg"; return 0; }
    done
  done
  return 1
}

find_proton() {
  local dir dirs
  IFS=: read -r -a dirs <<< "${GAME_ENV[STEAM_COMPAT_TOOL_PATHS]:-}"
  for dir in "${dirs[@]}"; do
    [ -f "$dir/proton" ] && { printf '%s' "$dir/proton"; return 0; }
  done
  return 1
}

# The wine that belongs to the session: next to its wineserver, or next to the game's own loader.
find_wine() {
  local proc exe dir
  for proc in /proc/[0-9]*; do
    [ -O "$proc" ] || continue
    exe=$(readlink "$proc/exe" 2>/dev/null) || continue
    case ${exe##*/} in wineserver|wineserver32|wineserver64) ;; *) continue;; esac
    ( read_env "${proc#/proc/}" && [ "$(prefix_of_env)" = "$PREFIX" ] ) || continue
    dir=${exe%/*}
    # some distributions keep wineserver in lib/wine, two folders from bin
    for dir in "$dir" "$dir/../../bin"; do
      [ -x "$dir/wine" ] && { readlink -f "$dir"/wine; return 0; }
    done
  done
  exe=$(readlink "/proc/$GAME_PID/exe" 2>/dev/null)
  dir=${exe%/*}
  for dir in "$dir" "$dir/../../../bin"; do
    [ -x "$dir/wine" ] && { readlink -f "$dir"/wine; return 0; }
  done
  command -v wine
}

# run_in_game <program.exe> [arguments]: detached, output to the log.
run_in_game() {
  local program=$1 key tool
  shift
  local -a vars=() cmd=()

  for key in "${!GAME_ENV[@]}"; do
    case $key in
      PROTON_VERB|PROTON_LOG|PROTON_LOG_DIR) ;;
      PROTON_*) vars+=("$key=${GAME_ENV[$key]}");;
    esac
  done

  if [ -n "${GAME_ENV[UMU_ID]:-}" ]; then                         # Proton through umu (Lutris, Heroic, umu-run)
    tool=$(find_umu) || die "umu-run was not found, and Battle.net runs through it."
    for key in PROTONPATH STORE UMU_FOLDERS_PATH UMU_NO_RUNTIME UMU_CONTAINER_NSENTER; do
      [ -n "${GAME_ENV[$key]:-}" ] && vars+=("$key=${GAME_ENV[$key]}")
    done
    # runinprefix joins the session; the default verb would wait for Battle.net to close.
    vars+=("WINEPREFIX=${GAME_ENV[STEAM_COMPAT_DATA_PATH]}" "GAMEID=${GAME_ENV[UMU_ID]}" PROTON_VERB=runinprefix UMU_RUNTIME_UPDATE=0)
    if [ -x "$tool" ]; then cmd=("$tool"); else cmd=(python3 "$tool"); fi

  elif [ -n "${GAME_ENV[STEAM_COMPAT_DATA_PATH]:-}" ]; then       # Proton through Steam
    tool=$(find_proton) || die "The Proton that runs Battle.net was not found."
    for key in STEAM_COMPAT_DATA_PATH STEAM_COMPAT_CLIENT_INSTALL_PATH STEAM_COMPAT_APP_ID SteamAppId SteamGameId; do
      [ -n "${GAME_ENV[$key]:-}" ] && vars+=("$key=${GAME_ENV[$key]}")
    done
    cmd=("$tool" runinprefix)

  else                                                            # Wine itself
    tool=$(find_wine) || die "The Wine that runs Battle.net was not found."
    for key in "${!GAME_ENV[@]}"; do
      case $key in
        WINELOADERNOEXEC|WINEPRELOADRESERVE|WINESERVERSOCKET|WINEDLLOVERRIDES|WINEPREFIX) ;;   # the first three are Wine's own, per process
        # the display too: the game may run in a nested one. Proton's container has a display address of its own.
        WINE*|LD_LIBRARY_PATH|DISPLAY|WAYLAND_DISPLAY|XAUTHORITY) vars+=("$key=${GAME_ENV[$key]}");;
      esac
    done
    # Without winemenubuilder: it would add a second menu entry, which starts a session of its own.
    vars+=("WINEPREFIX=$PREFIX" "WINEDLLOVERRIDES=${GAME_ENV[WINEDLLOVERRIDES]:+${GAME_ENV[WINEDLLOVERRIDES]};}winemenubuilder.exe=d")
    cmd=("$tool")
  fi

  mkdir -p "$HOME_DIR"
  {
    printf '%s  %s\n' "$(date '+%F %T')" "$program $*"
    printf '  prefix %s\n  with   %s\n' "$PREFIX" "${cmd[*]}"
  } > "$LOG"
  ( cd "$(dirname "$program")" && exec setsid env "${vars[@]}" "${cmd[@]}" "$program" "$@" ) >> "$LOG" 2>&1 < /dev/null &
}

# Looked up every time: the toolkit can be moved to another folder from its settings.
installed_exe() {
  local found
  found=$(cat "$HOME_DIR/built" 2>/dev/null)/$EXE   # the last install was a self-built copy
  [[ $found == "$1"/* && -f $found ]] && { printf '%s' "$found"; return 0; }
  for found in "$1"/drive_c/users/*/AppData/Local/Programs/TantrumsBattlegroundsToolkit/"$EXE"; do
    [ -f "$found" ] && { printf '%s' "$found"; return 0; }
  done
  found=$(find "$1/drive_c" \( -path "$1/drive_c/windows" -o -path "$1/drive_c/$BUILT" \) -prune -o -type f -name "$EXE" -print -quit 2>/dev/null)
  [ -n "$found" ] && printf '%s' "$found"
}

# ---- the three modes ----

# The files the Setup would install, without the Setup.
install_build() {
  local from=$1 dir=$PREFIX/drive_c/$BUILT
  [ -d "$PREFIX/drive_c" ] || die "There is no drive_c in $PREFIX"
  mkdir -p "$dir/userdata" && rm -rf "$dir"/*.dll "$dir/data" &&
    cp "$from/$EXE" "$from/$EXE.config" "$from/toolkit.ico" "$from"/*.dll "$dir/" && cp -r "$from/data" "$dir/" ||
    die "Copying the toolkit to $dir failed."
  printf '%s\n' "$dir" > "$HOME_DIR/built"
  say "Copied your build to $dir"
}

install_toolkit() {
  local setup build=$HERE/../../Standalone/bin/Release
  setup=$(find "$HERE" -maxdepth 1 -type f -name 'TantrumsBattlegroundsToolkit-Setup-*.exe' | sort -V | tail -n 1)
  [ -n "$setup" ] || [ -f "$build/$EXE" ] ||
    die "Keep TantrumsBattlegroundsToolkit-Setup-....exe in the same folder as install.sh, or build the toolkit first (BUILDING.md)."

  if ! find_game; then
    say "Start Battle.net the way you always do. The install goes on when it is open (Ctrl+C to stop)."
    until find_game; do sleep 2; done
    sleep 5
  fi
  if in_flatpak; then
    say "Battle.net runs in a Flatpak (${GAME_ENV[FLATPAK_ID]:-unknown}), which programs outside of it can't join."
    say "Run the Setup from that app instead, in the same prefix or bottle as Battle.net, and add"
    say "$EXE there as a program: $PREFIX"
    exit 1
  fi
  say "Battle.net found in $PREFIX"
  # The Setup closes a running toolkit itself.
  [ -z "$setup" ] && toolkit_running "$PREFIX" && die "Exit the toolkit first, from its tray icon, then run this again."

  mkdir -p "$HOME_DIR" "$(dirname "$MENU")"
  printf '%s\n' "$PREFIX" > "$HOME_DIR/prefix"
  if [ "$HERE" != "$(readlink -f "$HOME_DIR")" ]; then
    install -m 755 "$HERE/install.sh" "$HOME_DIR/install.sh"
    [ -f "$HERE/toolkit.png" ] && install -m 644 "$HERE/toolkit.png" "$HOME_DIR/toolkit.png"
  fi
  cat > "$MENU" <<EOF
[Desktop Entry]
Type=Application
Name=$NAME
Comment=Overlay for Hearthstone Battlegrounds
Exec="$HOME_DIR/install.sh" --start
Icon=$HOME_DIR/toolkit.png
Terminal=false
Categories=Game;
EOF
  say "Added to the applications menu: $NAME"

  if [ -z "$setup" ]; then
    install_build "$build"
    run_in_game "$PREFIX/drive_c/$BUILT/$EXE"
    say "The toolkit is starting. If nothing opens, see $LOG"
    say "From then on: Battle.net, then the toolkit from the menu, then Hearthstone from Battle.net."
    return
  fi
  rm -f "$HOME_DIR/built"
  # Starting with Windows does nothing here: the menu entry starts it.
  run_in_game "$setup" /AUTOSTART=no
  say "The Setup window is opening. Go through its pages; the toolkit starts at the end."
  say "From then on: Battle.net, then the toolkit from the menu, then Hearthstone from Battle.net."
  say "If no window opens, see $LOG"
}

start_toolkit() {
  local prefix exe waited=0
  prefix=$(cat "$HOME_DIR/prefix" 2>/dev/null) || die "The toolkit is not installed yet: run install.sh."
  exe=$(installed_exe "$prefix") || die "The toolkit was not found in $prefix. Run install.sh again."

  if ! find_game "$prefix"; then
    notify "Start Battle.net. The toolkit opens after it."
    until find_game "$prefix"; do
      sleep 2
      waited=$((waited + 2))
      [ $waited -lt $WAIT ] || die "Battle.net did not start, so the toolkit was not opened."
    done
    sleep 5
  fi
  in_flatpak && die "Battle.net runs in a Flatpak: start the toolkit from that app."
  run_in_game "$exe"
}

uninstall_toolkit() {
  local prefix remover=
  prefix=$(cat "$HOME_DIR/prefix" 2>/dev/null) || die "The toolkit is not installed."
  if remover=$(installed_exe "$prefix") && [ "$remover" = "$prefix/drive_c/$BUILT/$EXE" ]; then
    toolkit_running "$prefix" && die "Exit the toolkit first, from its tray icon."
    remover=$(dirname "$remover")
    rm -rf "$remover"/*.dll "$remover/data" "$remover/$EXE" "$remover/$EXE.config" "$remover/toolkit.ico"
    say "Removed your build. Its settings and match data are still in $remover/userdata"
  elif [ -n "$remover" ]; then
    remover=$(dirname "$remover")/uninstall/unins000.exe
    find_game "$prefix" || die "Start Battle.net first: the toolkit's own uninstaller runs next to it."
    in_flatpak && die "Battle.net runs in a Flatpak: uninstall the toolkit from that app."
    [ -f "$remover" ] || die "Its uninstaller is missing: $remover"
    run_in_game "$remover"
    say "The uninstaller is opening."
  fi
  rm -f "$MENU" "$HOME_DIR/install.sh" "$HOME_DIR/toolkit.png" "$HOME_DIR/prefix" "$HOME_DIR/built"
  say "Removed from the applications menu."
}

[ "$(id -u)" != 0 ] || die "Run this as your own user, without sudo."
case ${1:-} in
  '')          MODE=install;   install_toolkit;;
  --start)     MODE=start;     start_toolkit;;
  --uninstall) MODE=uninstall; uninstall_toolkit;;
  *)           sed -n '4,7s/^# *//p' "${BASH_SOURCE[0]}"; exit 2;;
esac
