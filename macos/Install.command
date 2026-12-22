#!/bin/sh
# Run from Finder or with sh. Never starts the Happ client.
set -eu
cd -P -- "$(dirname "$0")"

message() {
    case ${LC_ALL:-${LC_MESSAGES:-${LANG:-en}}} in
        ru*) printf '%s\n' "$2" ;;
        *)   printf '%s\n' "$1" ;;
    esac
}
ask() {
    [ -t 0 ] || return 1
    message "$@"
    IFS= read -r answer || return 1
    case "$answer" in y|Y|yes|Yes|д|Д|да|Да) return 0 ;; *) return 1 ;; esac
}

if [ "$(uname -s)" != Darwin ]; then
    message "Run this installer on macOS 13 or later." "Запустите установщик в macOS 13 или новее."
    exit 1
fi
version=$(/usr/bin/sw_vers -productVersion)
if [ "${version%%.*}" -lt 13 ]; then
    message "macOS 13 or later is required." "Нужна macOS 13 или новее."
    exit 1
fi
if ! /usr/bin/xcode-select -p >/dev/null 2>&1 ||
   ! /usr/bin/xcrun --sdk macosx --find clang >/dev/null 2>&1; then
    message "Install Apple Command Line Tools with xcode-select --install, then run Install.command again." \
        "Установите инструменты Apple командой xcode-select --install и снова запустите Install.command."
    if ask "Open Apple's installer now? [y/N]" "Открыть установщик Apple сейчас? [д/Н]"; then
        /usr/bin/xcode-select --install
    fi
    exit 1
fi
if ! python3 --version >/dev/null 2>&1; then
    message "Install Python 3 to generate the app icon." "Для создания значка установите Python 3."
    exit 1
fi
if /usr/bin/pgrep -u "$(id -u)" -x HappTray >/dev/null 2>&1; then
    message "Quit Happ Tray Toggle first. Leave Happ running." \
        "Сначала закройте переключатель Happ Tray Toggle. Сам Happ можно оставить запущенным."
    exit 1
fi

message "Building Happ Tray Toggle for Intel and Apple silicon…" \
    "Собираю Happ Tray Toggle для Intel и Apple silicon…"
/bin/sh ./build.sh --install
message "Installed in ~/Applications. Look for the switch in the menu bar." \
    "Установлено в ~/Applications. После запуска переключатель появится в строке меню."
if ask "Start Happ Tray Toggle now? [y/N]" "Запустить переключатель сейчас? [д/Н]"; then
    /usr/bin/open "$HOME/Applications/Happ Tray Toggle.app"
fi
