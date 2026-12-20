#!/usr/bin/env bash
set -eu -o pipefail
export LC_ALL=C TZ=UTC
root=$PWD
prefix="$root/prefix"
export PKG_CONFIG_LIBDIR="$prefix/lib/pkgconfig" PKG_CONFIG_PATH=''
export CFLAGS="-O2 -ffile-prefix-map=$root=. -I$prefix/include"
export LDFLAGS="-static -static-libgcc -static-libstdc++ -L$prefix/lib -Wl,--no-insert-timestamp"
export CPPFLAGS="-DKVZ_STATIC_LIB -I$prefix/include"
cd ffmpeg-8.1.4
./configure --prefix=/atlas --target-os=mingw32 --arch=x86_64 --cpu=x86-64 \
  --cross-prefix=x86_64-w64-mingw32- --enable-cross-compile --enable-shared --disable-static \
  --pkg-config=pkg-config --pkg-config-flags=--static --disable-autodetect --disable-network --disable-debug \
  --disable-doc --disable-ffplay --disable-everything --disable-symver --enable-w32threads \
  --enable-ffmpeg --enable-ffprobe --enable-avdevice --enable-avfilter --enable-swscale --enable-swresample \
  --enable-protocol=file,pipe --enable-indev=lavfi --enable-zlib --enable-libwebp \
  --enable-libopus --enable-libvorbis --enable-libmp3lame --enable-libopenh264 \
  --enable-libkvazaar --enable-libvpx --enable-libaom --enable-ffnvcodec --enable-nvenc \
  --enable-demuxer=image2,image2pipe,image_bmp_pipe,image_hdr_pipe,image_exr_pipe,image_jpeg_pipe,image_png_pipe,image_tiff_pipe,image_webp_pipe,image_gif_pipe,apng,gif,mov,matroska,avi,wav,aiff,flac,mp3,aac,ogg,rawvideo,pcm_s16le \
  --enable-muxer=null,rawvideo,image2,image2pipe,gif,avif,apng,mp4,mov,webm,matroska,avi,wav,aiff,flac,mp3,ogg,opus,ipod,adts,pcm_s16le,framemd5,hash,md5 \
  --enable-decoder=wrapped_avframe,rawvideo,png,apng,webp,mjpeg,tiff,bmp,targa,gif,exr,hdr,vp8,vp9,av1,libaom_av1,libvpx_vp8,libvpx_vp9,h264,hevc,ffv1,huffyuv,utvideo,qtrle,prores,dnxhd,mpeg4,mpeg2video,mpeg1video,wmv3,mp3,mp3float,mp2,mp2float,aac,aac_fixed,alac,flac,opus,libopus,vorbis,libvorbis,ac3,eac3,pcm*,adpcm_ima_wav,adpcm_ms \
  --enable-encoder=wrapped_avframe,rawvideo,png,apng,bmp,mjpeg,tiff,targa,gif,libwebp,libwebp_anim,libaom_av1,libvpx_vp8,libvpx_vp9,libopenh264,libkvazaar,ffv1,qtrle,h264_nvenc,hevc_nvenc,av1_nvenc,aac,libmp3lame,libopus,libvorbis,flac,pcm* \
  --enable-parser=aac,aac_latm,ac3,av1,bmp,flac,gif,h264,hdr,hevc,mjpeg,mpegaudio,mpeg4video,mpegvideo,opus,png,vorbis,vp8,vp9,webp \
  --enable-bsf=aac_adtstoasc,extract_extradata,h264_mp4toannexb,hevc_mp4toannexb,vp9_superframe,vp9_superframe_split,filter_units,pcm_rechunk \
  --enable-filter=abuffer,abuffersink,buffer,buffersink,format,aformat,scale,aresample,anull,anullsrc,null,nullsrc,color,sine,testsrc,testsrc2,aevalsrc,volume,volumedetect,loudnorm,silencedetect,alimiter,pan,atrim,trim,fps,setpts,asetpts,transpose,hflip,vflip,pad,split,asplit,alphaextract,alphamerge,overlay,palettegen,paletteuse,concat,apad,setsar,setdar,colorspace,psnr,ssim,select,showinfo,ashowinfo
make -j"$(printenv JOBS || echo 7)"
make install DESTDIR="$root/install"
cd "$root/install/atlas/bin"
for pe in *.exe *.dll;do
    x86_64-w64-mingw32-strip --strip-unneeded "$pe"
    x86_64-w64-mingw32-objdump -p "$pe" | awk '/DLL Name:/{print $3}' | sort -u
done
