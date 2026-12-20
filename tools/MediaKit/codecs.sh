#!/usr/bin/env bash
# Cross-build independent command-line tools on a Linux x86-64 host with MinGW-w64.
set -eu -o pipefail
export LC_ALL=C TZ=UTC
root=$PWD
prefix="$root/prefix"
jobs=$(nproc)
if ((jobs>8));then jobs=8;fi
jobs=$(printenv JOBS || echo "$jobs")
cross=x86_64-w64-mingw32
export PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig" PKG_CONFIG_PATH=''
export CPPFLAGS="-I$prefix/include" LDFLAGS="-L$prefix/lib -static"
export CFLAGS="-O2 -g0 -ffile-prefix-map=$root=." CXXFLAGS="-O2 -g0 -ffile-prefix-map=$root=."
mkdir -p work logs "$prefix"/{bin,lib/pkgconfig,include}
components=(nv-codec-headers zlib libogg libvorbis opus lame libwebp kvazaar openh264 libvpx libaom)
if (($#));then components=("$@");fi
for lib in "${components[@]}";do
 echo "Building $lib"
 (
 cd "$root/work"
 cd "$lib"-[n0-9]*
 auto(){
  ./configure --prefix="$prefix" --host="$cross" --disable-shared --enable-static "$@"
  make -j"$jobs"
  make install
 }
 cm(){
  cmake -S . -B cross-build -G Ninja -DCMAKE_C_COMPILER="$cross-gcc" -DCMAKE_CXX_COMPILER="$cross-g++" \
    -DCMAKE_SYSTEM_NAME=Windows -DCMAKE_SYSTEM_PROCESSOR=x86_64 -DCMAKE_BUILD_TYPE=Release \
    -DCMAKE_INSTALL_PREFIX="$prefix" -DBUILD_SHARED_LIBS=OFF -DCMAKE_INSTALL_LIBDIR=lib "$@"
  cmake --build cross-build --parallel "$jobs"
  cmake --install cross-build
 }
 case "$lib" in
  nv-codec-headers) make install PREFIX="$prefix";;
  zlib)
    CHOST=$cross ./configure --static --prefix="$prefix"
    make -j"$jobs" libz.a
    make install;;
  libogg) auto;;
  libvorbis) auto --disable-oggtest --with-ogg="$prefix";;
  opus) auto --disable-doc --disable-extra-programs --disable-dred --disable-osce;;
  lame) auto --disable-frontend --disable-decoder --disable-gtktest --disable-assembly;;
  libwebp) auto --disable-gl --disable-png --disable-jpeg --disable-tiff --disable-gif --disable-wic;;
  kvazaar) cm -DBUILD_TESTS=OFF -DUSE_CRYPTO=OFF -DBUILD_KVAZAAR_BINARY=OFF;;
  openh264)
    make install-static -j"$jobs" OS=mingw_nt ARCH=x86_64 CC="$cross-gcc" CXX="$cross-g++" \
      AR="$cross-ar" STRIP="$cross-strip" PREFIX="$prefix" V=Yes;;
  libvpx)
    env CROSS="$cross-" ./configure --target=x86_64-win64-gcc --prefix="$prefix" --disable-examples \
      --disable-tools --disable-unit-tests --disable-docs --disable-shared --enable-static --enable-vp9-highbitdepth
    make -j"$jobs"
    make install;;
  libaom)
    cm -DCMAKE_TOOLCHAIN_FILE="$PWD/build/cmake/toolchains/x86_64-mingw-gcc.cmake" \
      -DENABLE_TESTS=OFF -DENABLE_EXAMPLES=OFF -DENABLE_TOOLS=OFF -DENABLE_DOCS=OFF -DENABLE_NASM=ON \
      -DCONFIG_WEBM_IO=0 -DCONFIG_LIBYUV=0 -DCONFIG_AV1_DECODER=1;;
  *) echo "Invalid component" >&2;exit 1;;
 esac
 ) >"logs/$lib.log" 2>&1
 echo "Ready: $lib"
done
