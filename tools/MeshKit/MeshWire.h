#pragma once
#include <algorithm>
#include <cmath>
#include <cstdint>
#include <cstdio>
#include <cstring>
#include <limits>
#include <vector>
#include "meshoptimizer.h"

namespace atlas {
using u32 = uint32_t;
using bytes = std::vector<unsigned char>;
constexpr u32 MiB = 1024u * 1024u;
constexpr u32 maxVerts = 4000000, maxTriangles = 4000000;
constexpr u32 begin = 0x334d5441, end = 0x214d5441;
struct Vertex {
    float p[3], normal[3], tangent[4], uv[4][2], color[4];
};
static_assert(sizeof(Vertex)==88 && sizeof(unsigned int)==4);

enum Channel : u32 { Normal=1, Tangent=2, UV=4, Color=64 };
enum Failure : int { BadInput=11, Limit=12, BadIndex=13, InvalidModel=14, NoFaces=15, BadCodec=16, Exit=17 };
inline void check(bool value,Failure code=BadInput){if(!value)throw code;}
inline void receive(void* ptr,size_t size){check(!size || fread(ptr,1,size,stdin)==size);}
inline void send(const void* ptr,size_t size){check(!size || fwrite(ptr,1,size,stdout)==size,Exit);}
template<class T> T get(){T value;receive(&value,sizeof value);return value;}
template<class T> void put(T value){send(&value,sizeof value);}
template<class T> void send(const std::vector<T>& data){send(data.data(),data.size()*sizeof(T));}
template<class T> std::vector<T> readn(size_t count){
    std::vector<T> v(count);receive(v.data(),v.size()*sizeof(T));return v;
}
inline bytes blob(size_t limit){
    auto size=get<u32>();check(size<=limit,Limit);return readn<unsigned char>(size);
}
inline void finite(const Vertex& v){
    float values[22];memcpy(values,&v,sizeof v);
    for(float f:values)check(std::isfinite(f) && std::abs(f)<=1e12f,InvalidModel);
}
void loadScene();
void process();
void codec(bool encode);
}
