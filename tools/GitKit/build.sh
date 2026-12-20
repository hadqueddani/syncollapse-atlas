#!/usr/bin/env bash
# Rebuild this independent CLI on Linux x86-64 with the MinGW-w64 POSIX cross toolchain.
set -euo pipefail
export LC_ALL=C TZ=UTC
test ! -e gitkit && test ! -e prefix || { echo 'Use a fresh directory.' >&2; exit 1; }
sha256sum -c SOURCES.sha256
root=$PWD
tar xf zlib-1.3.2.tar.gz
(
  cd zlib-1.3.2
  export CFLAGS="-O2 -g0 -ffile-prefix-map=$root=."
  CHOST=x86_64-w64-mingw32 ./configure --static --prefix="$root/prefix"
  make -j6 libz.a
  make install
)
mkdir gitkit
cd gitkit
tar xf ../curl-8.24.0.tar.xz
tar xf ../git-2.56.1.windows.2.tar.gz
(cd git-2.56.1.windows.2 && patch -p1 < ../../file-transport.patch)
bash ../curl.sh
bash ../git.sh
echo "Output: gitkit/built. Use the upstream templates/description and templates/info/exclude."
