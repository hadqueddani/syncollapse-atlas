#!/usr/bin/env bash
set -euo pipefail
export LC_ALL=C TZ=UTC
root=$PWD
cross=x86_64-w64-mingw32
export PKG_CONFIG_LIBDIR="$root/dist/lib/pkgconfig" PKG_CONFIG_PATH=''
curl_libs=$(pkg-config --libs libcurl)
cd git-2.56.1.windows.2
make -j6 git.exe git-remote-http.exe git-http-fetch.exe \
  uname_S=MINGW uname_R=3.0 X=.exe HOST_CPU=x86_64 \
  GIT_VERSION=2.56.1.windows.2.atlas.1 prefix=/git gitexecdir=bin \
  CC=$cross-gcc AR=$cross-ar RC="$cross-windres -O coff" \
  CFLAGS="-O2 -g0 -ffile-prefix-map=$root=. -I$root/../prefix/include" \
  LDFLAGS="-static -static-libgcc -Wl,--no-insert-timestamp -L$root/../prefix/lib" \
  CURL_CFLAGS="-I$root/dist/include -DCURL_STATICLIB" CURL_LDFLAGS="$curl_libs" \
  LAZYLOAD_LIBCURL= NO_RUST=1 NO_GETTEXT=1 NO_ICONV=1 HAVE_LIBCHARSET_H= \
  NO_TCLTK=1 NO_EXPAT=1 NO_PERL=1 NO_PYTHON=1 NO_OPENSSL=1 NO_INSTALL_HARDLINKS=1 \
  USE_LIBPCRE= USE_LIBPCRE2= NO_R_TO_GCC_LINKER=1
mkdir -p ../built
for f in git.exe git-http-fetch.exe; do
  "$cross-strip" --strip-unneeded "$f" -o "../built/$f"
done
"$cross-strip" --strip-unneeded git-remote-http.exe -o ../built/git-remote-https.exe
