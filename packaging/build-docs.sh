#!/bin/sh
# SPDX-License-Identifier: GPL-2.0-only
# Convierte los manuales a HTML autónomo. Uso: packaging/build-docs.sh CARPETA
set -eu
cd "$(dirname "$0")/.."
out=$1; mkdir -p "$out"
for l in es en; do
    title=$(sed -n '1s/^# //p' docs/manual.$l.md)
    pandoc docs/manual.$l.md -f gfm -t html5 --standalone --metadata "pagetitle=$title" --metadata lang=$l --include-in-header packaging/docs-style.html -o "$out/manual.$l.html"
done
