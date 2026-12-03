#!/bin/sh
set -eu
umask 077
dir="${FITNESS_CREDENTIALS_DIR:-/run/fitness}"
for name in postgres admin; do
    if [ ! -e "$dir/$name" ]; then
        tmp=$(mktemp "$dir/.new.XXXXXX")
        trap 'rm -f "$tmp"' EXIT
        password=$(od -An -N24 -tx1 /dev/urandom | tr -d ' \n')
        [ "${#password}" -eq 48 ]
        printf '%s\n' "$password" > "$tmp"
        chmod 0444 "$tmp"
        ln "$tmp" "$dir/$name" || [ -s "$dir/$name" ]
        rm -f "$tmp"
        trap - EXIT
    fi
    [ -s "$dir/$name" ] || { echo "Invalid local credential file: $name" >&2; exit 1; }
done
