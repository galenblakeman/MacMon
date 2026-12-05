// Fixed, read-only NVMe SMART acquisition in a disposable user-permission process.
#include <CoreFoundation/CoreFoundation.h>
#include <IOKit/IOKitLib.h>
#include <IOKit/storage/nvme/NVMeSMARTLibExternal.h>
#include <libkern/OSByteOrder.h>
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

_Static_assert(sizeof(NVMeSMARTData) == 512, "Unexpected NVMe SMART ABI");

static int identifier(const char *text, uint64_t *value) {
    if (!*text || strlen(text) > 20) return 0;
    for (const char *p = text; *p; p++) if (*p < '0' || *p > '9') return 0;
    errno = 0; char *end;
    *value = strtoull(text, &end, 10);
    return !errno && !*end && *value > 0;
}
static int boolean(io_registry_entry_t entry, CFStringRef key) {
    CFTypeRef value = IORegistryEntryCreateCFProperty(entry, key, NULL, 0);
    int result = value && CFGetTypeID(value) == CFBooleanGetTypeID() && CFBooleanGetValue(value);
    if (value) CFRelease(value);
    return result;
}
static const char *failure(IOReturn result) {
    return result == kIOReturnNotPrivileged || result == kIOReturnNotPermitted ? "AccessDenied" : "Unavailable";
}
static void response(uint64_t driver, uint64_t media, const char *status, double celsius) {
    printf("{\"DriverId\":%llu,\"MediaId\":%llu,\"Status\":\"%s\",\"Celsius\":",
        (unsigned long long)driver, (unsigned long long)media, status);
    if (!strcmp(status, "Monitoring")) printf("%.2f", celsius); else printf("null");
    printf("}\n");
}
static int is_whole_media(io_registry_entry_t entry) {
    if (!IOObjectConformsTo(entry, "IOMedia") || !boolean(entry, CFSTR("Whole"))) return 0;
    CFTypeRef name = IORegistryEntryCreateCFProperty(entry, CFSTR("BSD Name"), NULL, 0);
    char bsd[32] = {0};
    int valid = name && CFGetTypeID(name) == CFStringGetTypeID() &&
        CFStringGetCString(name, bsd, sizeof(bsd), kCFStringEncodingUTF8) && !strncmp(bsd, "disk", 4) && bsd[4];
    if (name) CFRelease(name);
    for (size_t i = 4; valid && bsd[i]; i++) if (bsd[i] < '0' || bsd[i] > '9') valid = 0;
    return valid;
}
int main(int argc, char **argv) {
    uint64_t driver_id, media_id;
    if (argc != 3 || !identifier(argv[1], &driver_id) || !identifier(argv[2], &media_id)) return 2;
    const char *status = "Unsupported"; double celsius = 0;
    io_registry_entry_t driver = IOServiceGetMatchingService(kIOMainPortDefault, IORegistryEntryIDMatching(driver_id));
    io_registry_entry_t device = 0;
    IOCFPlugInInterface **plugin = NULL;
    IONVMeSMARTInterface **smart = NULL;
    if (!driver || !IOObjectConformsTo(driver, "IOBlockStorageDriver")) goto done;
    io_iterator_t children = 0;
    if (IORegistryEntryGetChildIterator(driver, kIOServicePlane, &children)) goto done;
    int whole_count = 0, matched = 0;
    io_registry_entry_t child;
    while ((child = IOIteratorNext(children))) {
        uint64_t id = 0;
        if (is_whole_media(child)) {
            whole_count++;
            if (!IORegistryEntryGetRegistryEntryID(child, &id) && id == media_id) matched++;
        }
        IOObjectRelease(child);
    }
    int iterator_valid = IOIteratorIsValid(children);
    IOObjectRelease(children);
    // No APFS synthesized volume, ambiguous driver or recycled BSD name can be queried.
    if (!iterator_valid || whole_count != 1 || matched != 1) goto done;
    device = driver; IOObjectRetain(device);
    for (int depth = 0; depth < 32; depth++) {
        if (boolean(device, CFSTR(kIOPropertyNVMeSMARTCapableKey))) break;
        io_iterator_t parents = 0;
        if (IORegistryEntryGetParentIterator(device, kIOServicePlane, &parents)) goto done;
        io_registry_entry_t parent = IOIteratorNext(parents), extra = IOIteratorNext(parents);
        int valid = IOIteratorIsValid(parents);
        IOObjectRelease(parents);
        if (extra) IOObjectRelease(extra);
        if (!valid || !parent || extra) { if (parent) IOObjectRelease(parent); goto done; }
        IOObjectRelease(device); device = parent;
    }
    if (!boolean(device, CFSTR(kIOPropertyNVMeSMARTCapableKey)) || !IOObjectConformsTo(device, "IOBlockStorageDevice")) goto done;
    SInt32 score = 0;
    IOReturn result = IOCreatePlugInInterfaceForService(device, kIONVMeSMARTUserClientTypeID, kIOCFPlugInInterfaceID, &plugin, &score);
    if (result || !plugin) { status = failure(result); goto done; }
    HRESULT query = (*plugin)->QueryInterface(plugin, CFUUIDGetUUIDBytes(kIONVMeSMARTInterfaceID), (LPVOID *)&smart);
    if (query != S_OK || !smart) { status = "Unavailable"; goto done; }
    NVMeSMARTData data = {0};
    result = (*smart)->SMARTReadData(smart, &data);
    if (result) { status = failure(result); goto done; }
    unsigned kelvin = OSSwapLittleToHostInt16(data.TEMPERATURE);
    celsius = kelvin - 273.15;
    status = kelvin && kelvin != 65535 && celsius >= 1 && celsius <= 150 ? "Monitoring" : "Unavailable";
done:
    if (smart) (*smart)->Release(smart);
    if (plugin) IODestroyPlugInInterface(plugin);
    if (device) IOObjectRelease(device);
    if (driver) IOObjectRelease(driver);
    response(driver_id, media_id, status, celsius);
    return 0;
}
