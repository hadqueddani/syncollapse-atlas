#!/usr/bin/env bash
# Run once per release from the build root containing the verified archives and the finished install tree.
set -euo pipefail
export LC_ALL=C TZ=UTC
tool=$(cd "$(dirname "$0")" && pwd)
out=$(realpath -m "$1")
mkdir -p "$out"
(cd sources && sha256sum -c "$tool/upstream.sha256")
stage=$(mktemp -d "$PWD/kit.XXXXXXXX")
bundle="$stage/MediaKit-source"
mkdir -p "$bundle/inputs"
cp "$tool"/{build.sh,codecs.sh,ffmpeg.sh,assemble.sh,upstream.sha256,urls.txt,README.md} "$bundle"
cp sources/ffmpeg-8.1.4.tar.xz.asc "$bundle/inputs"
while read -r hash archive;do
  if [[ $archive == openh264-* ]];then
    # The optional conformance video corpus is not a build input and is not redistributed.
    tar xzf "sources/$archive" -C "$stage" --exclude='openh264-2.6.0/res'
    tar --format=gnu --sort=name --mtime=@0 --numeric-owner --owner=0 --group=0 -C "$stage" -cf - openh264-2.6.0 |
      gzip -n -9 > "$bundle/inputs/$archive"
  else
    cp "sources/$archive" "$bundle/inputs/"
  fi
done < "$tool/upstream.sha256"
(cd "$bundle/inputs";sha256sum * > ../SOURCES.sha256)
chmod 755 "$bundle"/*.sh
tar --format=gnu --sort=name --mtime=@0 --numeric-owner --owner=0 --group=0 -C "$stage" -cf "$out/MediaKit-source.tar" MediaKit-source
cp install/atlas/bin/*.exe install/atlas/bin/*.dll "$out"
(cd "$out" && sha256sum -- *.dll *.exe *.tar > "$tool/runtime.sha256")
