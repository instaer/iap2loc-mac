// Standalone classic Bluetooth transport diagnostic for an explicitly selected paired device.
// It sends no iAP2 payload, certificate or authentication material.
#import <Foundation/Foundation.h>
#import <IOBluetooth/IOBluetooth.h>
#include <stdint.h>
#include <stdio.h>
#include <stdbool.h>
#include <string.h>
#include <unistd.h>
#include <time.h>

static const uint8_t kIap2Uuid[16] = {
    0x00, 0x00, 0x00, 0x00, 0xDE, 0xCA, 0xFA, 0xDE,
    0xDE, 0xCA, 0xDE, 0xAF, 0xDE, 0xCA, 0xCA, 0xFE
};

static double now_sec(void) {
    struct timespec ts;
    clock_gettime(CLOCK_MONOTONIC, &ts);
    return (double)ts.tv_sec + (double)ts.tv_nsec / 1e9;
}
static const char *flag_text(BOOL value) { return value ? "true" : "false"; }

@interface ProbeDelegate : NSObject <IOBluetoothRFCOMMChannelDelegate>
@property(atomic) BOOL aclDone;
@property(atomic) IOReturn aclStatus;
@property(atomic) BOOL sdpDone;
@property(atomic) IOReturn sdpStatus;
@property(atomic) BOOL rfcommDone;
@property(atomic) IOReturn rfcommStatus;
@property(atomic) BOOL rfcommClosed;
@end

@implementation ProbeDelegate
- (void)connectionComplete:(IOBluetoothDevice *)device status:(IOReturn)status {
    (void)device;
    self.aclStatus = status;
    self.aclDone = YES;
    printf("event=acl_complete status=0x%08x\n", (unsigned)status);
}
- (void)sdpQueryComplete:(IOBluetoothDevice *)device status:(IOReturn)status {
    (void)device;
    self.sdpStatus = status;
    self.sdpDone = YES;
    printf("event=sdp_complete status=0x%08x\n", (unsigned)status);
}
- (void)rfcommChannelOpenComplete:(IOBluetoothRFCOMMChannel *)channel status:(IOReturn)status {
    self.rfcommStatus = status;
    self.rfcommDone = YES;
    printf("event=rfcomm_complete status=0x%08x isOpen=%s\n",
           (unsigned)status, flag_text([channel isOpen]));
}
- (void)rfcommChannelClosed:(IOBluetoothRFCOMMChannel *)channel {
    (void)channel;
    self.rfcommClosed = YES;
    printf("event=rfcomm_closed\n");
}
- (void)rfcommChannelData:(IOBluetoothRFCOMMChannel *)channel data:(void *)data length:(size_t)length {
    (void)channel;
    (void)data;
    // Never print or persist remote data.
    printf("event=rfcomm_data bytes=%zu\n", length);
}
@end

// This executable deliberately uses the process main thread and its own ordinary
// Foundation run loop, rather than the application's dispatch/socketpair bridge.
static BOOL pump_until(double deadline, BOOL (^condition)(void)) {
    while (!condition() && now_sec() < deadline) {
        @autoreleasepool {
            [[NSRunLoop currentRunLoop] runMode:NSDefaultRunLoopMode
                                     beforeDate:[NSDate dateWithTimeIntervalSinceNow:0.05]];
        }
        usleep(5000);
    }
    return condition();
}

static int read_channel(IOBluetoothDevice *device, IOBluetoothSDPUUID *uuid, const char *phase) {
    IOBluetoothSDPServiceRecord *record = [device getServiceRecordForUUID:uuid];
    BluetoothRFCOMMChannelID channel = 0;
    BluetoothSDPServiceRecordHandle handle = 0;
    IOReturn channelStatus = record ? [record getRFCOMMChannelID:&channel] : kIOReturnNotFound;
    IOReturn handleStatus = record ? [record getServiceRecordHandle:&handle] : kIOReturnNotFound;
    NSDate *updated = [device getLastServicesUpdate];
    double age = updated ? MAX(0.0, -[updated timeIntervalSinceNow]) : -1.0;
    printf("phase=%s iap2_record=%s channel_status=0x%08x channel=%u handle_status=0x%08x handle=0x%08x cache_age_s=%.2f\n",
           phase, flag_text(record != nil), (unsigned)channelStatus, (unsigned)channel,
           (unsigned)handleStatus, (unsigned)handle, age);
    return channelStatus == kIOReturnSuccess && channel >= 1 && channel <= 30 ? (int)channel : 0;
}

static void usage(void) {
    puts("iap2loc-bt-probe MODE PAIRED-BLUETOOTH-ADDRESS");
    puts("Modes: cached-async, cached-sync, fresh-async, fresh-sync, fresh-sdp-only");
    puts("Only one selected paired device is probed. No identity or iAP2 payload is used.");
    puts("Run each mode independently with an external 85-second process timeout.");
}

int main(int argc, const char *argv[]) {
    setvbuf(stdout, NULL, _IONBF, 0);
    if (argc == 2 && strcmp(argv[1], "--help") == 0) { usage(); return 0; }
    if (argc != 3) { usage(); return 2; }

    BOOL fresh = strcmp(argv[1], "fresh-async") == 0 || strcmp(argv[1], "fresh-sync") == 0 ||
                 strcmp(argv[1], "fresh-sdp-only") == 0;
    BOOL sync = strcmp(argv[1], "cached-sync") == 0 || strcmp(argv[1], "fresh-sync") == 0;
    BOOL sdpOnly = strcmp(argv[1], "fresh-sdp-only") == 0;
    if (!fresh && !sync && strcmp(argv[1], "cached-async") != 0) { usage(); return 2; }

    @autoreleasepool {
        NSString *address = [NSString stringWithUTF8String:argv[2]];
        NSString *hex = [[address stringByReplacingOccurrencesOfString:@":" withString:@""]
                         stringByReplacingOccurrencesOfString:@"-" withString:@""];
        NSCharacterSet *invalid = [[NSCharacterSet characterSetWithCharactersInString:@"0123456789abcdefABCDEF"] invertedSet];
        if ([hex length] != 12 || [hex rangeOfCharacterFromSet:invalid].location != NSNotFound) {
            puts("error=invalid_address"); return 2;
        }
        // On macOS 26.6.2 the cold-start object can report unpaired until
        // IOBluetooth has loaded the system paired-device enumeration.
        NSArray *pairedDevices = [IOBluetoothDevice pairedDevices];
        printf("phase=initialize_paired_devices count=%lu\n", (unsigned long)[pairedDevices count]);
        IOBluetoothDevice *device = [IOBluetoothDevice deviceWithAddressString:address];
        if (!device) { puts("error=device_object_unavailable"); return 3; }
        if (![device isPaired]) { puts("error=device_not_paired_after_enumeration"); return 3; }
        IOBluetoothSDPUUID *uuid = [IOBluetoothSDPUUID uuidWithBytes:kIap2Uuid length:16];
        if (!uuid) { puts("error=invalid_uuid"); return 3; }
        ProbeDelegate *delegate = [[ProbeDelegate alloc] init];
        printf("mode=%s paired=true initial_acl=%s\n", argv[1], flag_text([device isConnected]));
        int channelID = read_channel(device, uuid, "cache_before");

        if (fresh) {
            // Give macOS a chance to establish its paired link before querying.
            if (![device isConnected]) {
                double started = now_sec();
                IOReturn ret = [device openConnection:delegate];
                printf("phase=acl_start status=0x%08x\n", (unsigned)ret);
                if (ret == kIOReturnSuccess) {
                    pump_until(started + 12.0, ^BOOL {
                        return delegate.aclDone || [device isConnected];
                    });
                }
                printf("phase=acl_end callback=%s callback_status=0x%08x isConnected=%s elapsed_s=%.2f\n",
                       flag_text(delegate.aclDone), (unsigned)delegate.aclStatus,
                       flag_text([device isConnected]), now_sec() - started);
            }
            double queryStarted = now_sec();
            IOReturn start = [device performSDPQuery:delegate uuids:@[uuid]];
            printf("phase=sdp_start status=0x%08x\n", (unsigned)start);
            if (start == kIOReturnSuccess)
                pump_until(queryStarted + 15.0, ^BOOL { return delegate.sdpDone; });
            printf("phase=sdp_end callback=%s callback_status=0x%08x isConnected=%s elapsed_s=%.2f\n",
                   flag_text(delegate.sdpDone), (unsigned)delegate.sdpStatus,
                   flag_text([device isConnected]), now_sec() - queryStarted);
            channelID = read_channel(device, uuid, "cache_after_query");
            // Do not silently fall back to stale SDP in a fresh-query trial.
            if (start != kIOReturnSuccess || !delegate.sdpDone ||
                delegate.sdpStatus != kIOReturnSuccess || channelID == 0) {
                puts("result=fresh_sdp_unconfirmed");
                return 4;
            }
            if (sdpOnly) { puts("result=sdp_confirmed"); return 0; }
        }
        if (channelID == 0) { puts("result=no_iap2_rfcomm_record"); return 4; }

        IOBluetoothRFCOMMChannel *channel = nil;
        double openedAt = now_sec();
        printf("phase=rfcomm_start api=%s channel=%d\n", sync ? "sync" : "async" , channelID);
        // The synchronous method is allowed to wait in the system API; the caller
        // should bound the separate process in case the OS never returns.
        IOReturn openStatus = sync
            ? [device openRFCOMMChannelSync:&channel withChannelID:(BluetoothRFCOMMChannelID)channelID delegate:delegate]
            : [device openRFCOMMChannelAsync:&channel withChannelID:(BluetoothRFCOMMChannelID)channelID delegate:delegate];
        printf("phase=rfcomm_return status=0x%08x channel_object=%s elapsed_s=%.2f\n",
               (unsigned)openStatus, flag_text(channel != nil), now_sec() - openedAt);
        if (!sync && openStatus == kIOReturnSuccess) {
            IOBluetoothRFCOMMChannel *observed = channel;
            pump_until(openedAt + 40.0, ^BOOL {
                return delegate.rfcommDone || delegate.rfcommClosed || [observed isOpen];
            });
        }
        BOOL opened = openStatus == kIOReturnSuccess && [channel isOpen] &&
                     (!delegate.rfcommDone || delegate.rfcommStatus == kIOReturnSuccess);
        printf("phase=rfcomm_end callback=%s callback_status=0x%08x isOpen=%s ACL=%s elapsed_s=%.2f\n",
               flag_text(delegate.rfcommDone), (unsigned)delegate.rfcommStatus, flag_text([channel isOpen]),
               flag_text([device isConnected]), now_sec() - openedAt);
        if (opened) {
            // Read-only transport observation; no iAP2 data or credentials are sent.
            pump_until(now_sec() + 0.25, ^BOOL { return delegate.rfcommClosed; });
        }
        if (channel) {
            [channel setDelegate:nil];
            if ([channel isOpen]) [channel closeChannel];
        }
        puts(opened ? "result=rfcomm_opened" : "result=rfcomm_not_opened");
        return opened ? 0 : 5;
    }
}
