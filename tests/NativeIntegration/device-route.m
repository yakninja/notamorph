// Test utility. List output routes, or change the default output by exact device UID.
#import <Foundation/Foundation.h>
#import <CoreAudio/CoreAudio.h>

static AudioObjectPropertyAddress address(AudioObjectPropertySelector selector, AudioObjectPropertyScope scope) {
    return (AudioObjectPropertyAddress){selector,scope,kAudioObjectPropertyElementMain};
}
static void check(OSStatus status) {
    if (status != noErr) { fprintf(stderr,"Core Audio status %d\n",(int)status); exit(1); }
}
static NSString *stringProperty(AudioObjectID device, AudioObjectPropertySelector key) {
    AudioObjectPropertyAddress property=address(key,kAudioObjectPropertyScopeGlobal);
    CFStringRef string=NULL;
    UInt32 size=sizeof(string);
    check(AudioObjectGetPropertyData(device,&property,0,NULL,&size,&string));
    return CFBridgingRelease(string);
}
int main(int argc,const char **argv) {
    @autoreleasepool {
        if (argc!=1 && argc!=2) return 2;
        AudioObjectPropertyAddress all=address(kAudioHardwarePropertyDevices,kAudioObjectPropertyScopeGlobal);
        AudioObjectPropertyAddress output=address(kAudioHardwarePropertyDefaultOutputDevice,kAudioObjectPropertyScopeGlobal);
        UInt32 size=0, one=sizeof(AudioObjectID);
        AudioObjectID current;
        check(AudioObjectGetPropertyData(kAudioObjectSystemObject,&output,0,NULL,&one,&current));
        check(AudioObjectGetPropertyDataSize(kAudioObjectSystemObject,&all,0,NULL,&size));
        NSMutableData *ids=[NSMutableData dataWithLength:size];
        check(AudioObjectGetPropertyData(kAudioObjectSystemObject,&all,0,NULL,&size,ids.mutableBytes));
        NSMutableArray *devices=[NSMutableArray array];
        for (int i=0;i<size/sizeof(AudioObjectID);i++) {
            AudioObjectID id=((AudioObjectID *)ids.bytes)[i];
            AudioObjectPropertyAddress streams=address(kAudioDevicePropertyStreams,kAudioDevicePropertyScopeOutput);
            UInt32 bytes=0;
            if (AudioObjectGetPropertyDataSize(id,&streams,0,NULL,&bytes)!=noErr || !bytes) continue;
            NSString *uid=stringProperty(id,kAudioDevicePropertyDeviceUID);
            if (argc==2 && [uid isEqualToString:[NSString stringWithUTF8String:argv[1]]]) {
                check(AudioObjectSetPropertyData(kAudioObjectSystemObject,&output,0,NULL,one,&id));
                return 0;
            }
            [devices addObject:@{@"name":stringProperty(id,kAudioObjectPropertyName),@"uid":uid,@"current":@(id==current)}];
        }
        if (argc==2) {fprintf(stderr,"Selected output is unavailable.\n");return 1;}
        NSData *json=[NSJSONSerialization dataWithJSONObject:devices options:0 error:nil];
        fwrite(json.bytes,1,json.length,stdout); putchar('\n');
    }
    return 0;
}
