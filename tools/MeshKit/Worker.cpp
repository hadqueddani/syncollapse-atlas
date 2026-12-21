#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#include "MeshWire.h"
#include "ufbx.h"

static void sandbox() {
    SetErrorMode(SEM_FAILCRITICALERRORS | SEM_NOGPFAULTERRORBOX | SEM_NOOPENFILEERRORBOX);
    // The worker cannot spawn another process. Limit committed memory even on malformed input.
    HANDLE job=CreateJobObjectW(nullptr,nullptr);
    JOBOBJECT_EXTENDED_LIMIT_INFORMATION info{};
    info.BasicLimitInformation.LimitFlags=JOB_OBJECT_LIMIT_PROCESS_MEMORY|JOB_OBJECT_LIMIT_ACTIVE_PROCESS;
    info.BasicLimitInformation.ActiveProcessLimit=1;
    info.ProcessMemoryLimit=2048ull*atlas::MiB;
    atlas::check(job && SetInformationJobObject(job,JobObjectExtendedLimitInformation,&info,sizeof info)
        && AssignProcessToJobObject(job,GetCurrentProcess()),atlas::Limit);
}

int main(int argc,char** argv) {
    if(argc==2 && strcmp(argv[1],"--identify")==0){
        printf("SYNCOLLAPSE Atlas MeshKit 1  |  meshoptimizer %d  |  ufbx %u.%u.%u\n",
            MESHOPTIMIZER_VERSION,ufbx_version_major(ufbx_source_version),
            ufbx_version_minor(ufbx_source_version),ufbx_version_patch(ufbx_source_version));
        return 0;
    }
    using namespace atlas;
    try {
        check(argc==1);
        sandbox();
        _setmode(_fileno(stdin),_O_BINARY);
        _setmode(_fileno(stdout),_O_BINARY);
        for(;;){
            u32 marker=0;
            if(!fread(&marker,4,1,stdin))return 0;
            check(marker==atlas::begin);
            switch(get<u32>()){
                case 1:process();break;
                case 2:loadScene();break;
                case 3:codec(true);break;
                case 4:codec(false);break;
                default:throw BadInput;
            }
            put(atlas::end);
            check(fflush(stdout)==0,Exit);
        }
    }
    catch(Failure reason){return reason;}
    catch(const std::bad_alloc&){return Limit;}
    catch(...){return InvalidModel;}
}
