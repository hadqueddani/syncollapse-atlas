#!/usr/bin/env bash
# Run from the extracted MediaKit source directory on Linux x86-64.
set -euo pipefail
export LC_ALL=C TZ=UTC
test ! -e work && test ! -e prefix && test ! -e ffmpeg-8.1.4 || { echo 'Use a fresh directory.' >&2; exit 1; }
(cd inputs && sha256sum -c ../SOURCES.sha256)
mkdir work logs
for file in inputs/*.tar.*; do
  case "$file" in
    *.asc) continue ;;
    *ffmpeg-*.tar.xz) tar xf "$file" ;;
    *) tar xf "$file" -C work ;;
  esac
done
bash codecs.sh
bash ffmpeg.sh
echo "Output: install/atlas/bin"
