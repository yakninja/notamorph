#import <CoreAudio/AudioHardwareTapping.h>
#import <CoreAudio/CATapDescription.h>
#import <CoreAudio/CoreAudio.h>
#import <Foundation/Foundation.h>
#import <mach/mach_time.h>
#import <stdatomic.h>
#import <sys/time.h>
#import <unistd.h>

// Capture only the process IDs supplied by the dedicated test browser runner.
static float *pcm;
static unsigned capacity;
static _Atomic unsigned written;
static uint64_t firstHost;
static unsigned channelsSeen;
static OSStatus receive(AudioObjectID device, const AudioTimeStamp *now,
                        const AudioBufferList *input, const AudioTimeStamp *when,
                        AudioBufferList *output, const AudioTimeStamp *outputTime, void *client) {
    if (!input || !input->mNumberBuffers)
        return noErr;
    const AudioBuffer *b = input->mBuffers;
    unsigned ch = b[0].mNumberChannels;
    if (!b[0].mData || !ch)
        return noErr;
    unsigned index = atomic_load(&written);
    if (index >= capacity)
        return noErr;
    unsigned count = MIN(capacity - index, b[0].mDataByteSize / (4 * ch));
    if (!count)
        return noErr;
    if (!index) {
        if (!when || !(when->mFlags & kAudioTimeStampHostTimeValid))
            return noErr;
        firstHost = when->mHostTime;
        channelsSeen = ch;
    }
    const float *left = b[0].mData;
    const float *right = left + 1;
    if (ch == 1) {
        if (input->mNumberBuffers < 2 || !b[1].mData ||
            b[1].mNumberChannels != 1 || b[1].mDataByteSize < count * sizeof(float))
            return noErr;
        right = b[1].mData;
    }
    for (unsigned i = 0; i < count; i++) {
        pcm[(index + i) * 2] = left[i * ch];
        pcm[(index + i) * 2 + 1] = right[i * ch];
    }
    atomic_store(&written, index + count);
    return noErr;
}
static void check(OSStatus s, const char *action) {
    if (s) {
        fprintf(stderr, "%s: OSStatus %d\n", action, (int)s);
        exit(2);
    }
}
static AudioObjectPropertyAddress addr(AudioObjectPropertySelector key) {
    return (AudioObjectPropertyAddress){key, kAudioObjectPropertyScopeGlobal,
                                        kAudioObjectPropertyElementMain};
}
int main(int argc, char **argv) {
    @autoreleasepool {
        if (argc < 4)
            return 2;
        NSMutableArray *processes = [NSMutableArray array];
        for (int i = 3; i < argc; i++) {
            pid_t pid = atoi(argv[i]);
            AudioObjectID obj = 0;
            UInt32 size = sizeof(obj);
            AudioObjectPropertyAddress a = addr(kAudioHardwarePropertyTranslatePIDToProcessObject);
            if (pid > 0 &&
                AudioObjectGetPropertyData(kAudioObjectSystemObject, &a, sizeof(pid), &pid, &size,
                                           &obj) == 0 &&
                obj)
                [processes addObject:@(obj)];
        }
        if (!processes.count) {
            fprintf(stderr, "No named process has a Core Audio stream\n");
            return 2;
        }
        CATapDescription *desc = [[CATapDescription alloc] initStereoMixdownOfProcesses:processes];
        desc.name = @"Notamorph dedicated browser test";
        desc.privateTap = YES;
        desc.muteBehavior = CATapUnmuted;
        AudioObjectID tap = 0, device = 0;
        check(AudioHardwareCreateProcessTap(desc, &tap), "create scoped tap");
        AudioStreamBasicDescription format = {0};
        UInt32 bytes = sizeof(format);
        AudioObjectPropertyAddress a = addr(kAudioTapPropertyFormat);
        check(AudioObjectGetPropertyData(tap, &a, 0, NULL, &bytes, &format), "tap format");
        if (!(format.mFormatFlags & kAudioFormatFlagIsFloat) || format.mBitsPerChannel != 32)
            return 3;
        NSDictionary *config = @{
            @kAudioAggregateDeviceNameKey : @"Notamorph temporary probe",
            @kAudioAggregateDeviceUIDKey : [[NSUUID UUID] UUIDString],
            @kAudioAggregateDeviceIsPrivateKey : @YES,
            @kAudioAggregateDeviceTapAutoStartKey : @YES,
            @kAudioAggregateDeviceTapListKey : @[
                @{@kAudioSubTapUIDKey : desc.UUID.UUIDString}
            ]
        };
        check(AudioHardwareCreateAggregateDevice((__bridge CFDictionaryRef)config, &device),
              "create private aggregate");
        AudioDeviceIOProcID proc = NULL;
        check(AudioDeviceCreateIOProcID(device, receive, NULL, &proc), "create tap input");
        int rate = (int)format.mSampleRate, seconds = atoi(argv[2]);
        if (seconds < 1 || seconds > 60 || rate <= 0)
            return 3;
        capacity = rate * seconds;
        pcm = calloc(2 * capacity, sizeof(float));
        if (!pcm)
            return 4;
        mach_timebase_info_data_t tb;
        mach_timebase_info(&tb);
        struct timeval wall;
        gettimeofday(&wall, NULL);
        uint64_t host = mach_absolute_time();
        check(AudioDeviceStart(device, proc), "start tap");
        fprintf(stderr, "RECORDING rate=%d processes=%lu\n", rate, (unsigned long)processes.count);
        fflush(stderr);
        for (int i = 0; i < (seconds + 4) * 100 && atomic_load(&written) < capacity; i++)
            usleep(10000);
        AudioDeviceStop(device, proc);
        AudioDeviceDestroyIOProcID(device, proc);
        AudioHardwareDestroyAggregateDevice(device);
        AudioHardwareDestroyProcessTap(tap);
        double firstEpoch = (double)wall.tv_sec * 1000 + wall.tv_usec / 1000. +
                            ((double)firstHost - (double)host) * tb.numer / tb.denom / 1e6;
        unsigned samples = atomic_load(&written);
        FILE *f = fopen(argv[1], "wb");
        if (!f)
            return 5;
        size_t saved = fwrite(pcm, sizeof(float) * 2, samples, f);
        int closeStatus = fclose(f);
        free(pcm);
        if (saved != samples || closeStatus)
            return 5;
        printf(
            "{\"sampleRate\":%d,\"frames\":%u,\"firstEpochMs\":%.3f,\"firstBufferChannels\":%u}\n",
            rate, samples, firstEpoch, channelsSeen);
        return samples == capacity ? 0 : 6;
    }
}
