// Read-only AppleSMC acquisition, isolated from the monitor's sampling process.
// No hardware configuration writes or client-provided keys are accepted.
#include <IOKit/IOKitLib.h>
#include <sys/sysctl.h>
#include <stdio.h>
#include <stdint.h>
#include <string.h>
#include <math.h>
#include <unistd.h>

typedef struct { uint8_t major, minor, build, reserved; uint16_t release; } SmcVersion;
typedef struct { uint16_t version, length; uint32_t cpu, gpu, memory; } SmcPower;
typedef struct { uint32_t size, type; uint8_t attributes; } SmcKeyInfo;
typedef struct {
    uint32_t key; SmcVersion version; SmcPower power; SmcKeyInfo info;
    uint8_t result, status, command; uint32_t index; uint8_t bytes[32];
} SmcData;
_Static_assert(sizeof(SmcData) == 80, "Unexpected AppleSMC ABI");
static io_connect_t connection;
static uint32_t fourcc(const char *s) {
    return (uint32_t)(uint8_t)s[0] << 24 | (uint32_t)(uint8_t)s[1] << 16 |
           (uint32_t)(uint8_t)s[2] << 8 | (uint8_t)s[3];
}
static int call(SmcData *input, SmcData *output) {
    size_t size = sizeof(*output);
    memset(output, 0, size);
    return IOConnectCallStructMethod(connection, 2, input, sizeof(*input), output, &size) == KERN_SUCCESS &&
        size == sizeof(*output) && output->result == 0;
}
static int read_key(const char *key, double *value) {
    SmcData input = {0}, output;
    input.key = fourcc(key); input.command = 9;
    if (!call(&input, &output) || output.info.size == 0 || output.info.size > 32) return 0;
    input.info = output.info; input.command = 5;
    uint32_t type = input.info.type, size = input.info.size;
    if (!call(&input, &output)) return 0;
    if (type == fourcc("sp78") && size == 2)
        *value = (int16_t)((uint16_t)output.bytes[0] << 8 | output.bytes[1]) / 256.0;
    else if (type == fourcc("fpe2") && size == 2)
        *value = ((uint16_t)output.bytes[0] << 8 | output.bytes[1]) / 4.0;
    else if (type == fourcc("flt ") && size == 4) {
        float f; memcpy(&f, output.bytes, sizeof(f)); *value = f;
    } else if (type == fourcc("ui8 ") && size == 1) *value = output.bytes[0];
    else if (type == fourcc("ui16") && size == 2) *value = (uint16_t)output.bytes[0] << 8 | output.bytes[1];
    else return 0;
    return isfinite(*value);
}
static void fan_name(int index, char *name, size_t capacity) {
    snprintf(name, capacity, "Fan %d", index + 1);
    char key[5]; snprintf(key, sizeof(key), "F%XID", index);
    SmcData input = {0}, output;
    input.key = fourcc(key); input.command = 9;
    if (!call(&input, &output) || output.info.size == 0 || output.info.size > 32) return;
    input.info = output.info; input.command = 5;
    uint32_t size = input.info.size;
    size_t offset = input.info.type == fourcc("{fds") ? 4 : 0;
    if (size <= offset || !call(&input, &output)) return;
    size_t length = strnlen((const char *)output.bytes + offset, size - offset);
    if (length == 0 || length >= capacity) return;
    for (size_t i = 0; i < length; i++)
        if (output.bytes[offset + i] < 32 || output.bytes[offset + i] > 126) return;
    memcpy(name, output.bytes + offset, length); name[length] = 0;
}
static void json_string(const char *text) {
    putchar('"');
    for (const char *p = text; *p; p++) {
        if (*p == '"' || *p == 92) putchar(92);
        putchar(*p);
    }
    putchar('"');
}
static int temperature(const char *key, double *value) {
    return read_key(key, value) && *value >= 1 && *value <= 150;
}
typedef struct { const char *keys[32]; int count; char id[256]; const char *name; } TemperatureGroup;
static TemperatureGroup cpu, gpu;
static void discover(TemperatureGroup *group, const char *const *keys, const char *name) {
    group->name = name;
    for (int i = 0; keys[i] && group->count < 32; i++) {
        double value;
        if (!temperature(keys[i], &value)) continue;
        group->keys[group->count++] = keys[i];
        if (group->id[0]) strlcat(group->id, "+", sizeof(group->id));
        strlcat(group->id, keys[i], sizeof(group->id));
    }
}
static void print_temperature(const char *field, const TemperatureGroup *group) {
    double sum = 0;
    int valid = group->count > 0;
    for (int i = 0; i < group->count; i++) {
        double value;
        if (!temperature(group->keys[i], &value)) { valid = 0; break; }
        sum += value;
    }
    printf("\"%s\":", field);
    if (!valid) { printf("null"); return; }
    printf("{\"Id\":\"%s\",\"Name\":\"%s\",\"Celsius\":%.6f}", group->id, group->name, sum / group->count);
}
static void discover_temperatures(void) {
    // Fixed semantic groups, discovered once per helper generation. Failed members
    // invalidate the group instead of silently changing the definition of its average.
    const char *package[] = {"TCAD", NULL};
    discover(&cpu, package, "CPU package");
    char brand[128] = {0}; size_t size = sizeof(brand);
    if (sysctlbyname("machdep.cpu.brand_string", brand, &size, NULL, 0) != 0) return;
    const char *m1[] = {"Tp09", "Tp0T", "Tp01", "Tp05", "Tp0D", "Tp0H", "Tp0L", "Tp0P", "Tp0X", "Tp0b", NULL};
    const char *m2[] = {"Tp1h", "Tp1t", "Tp1p", "Tp1l", "Tp01", "Tp05", "Tp09", "Tp0D", "Tp0X", "Tp0b", "Tp0f", "Tp0j", NULL};
    const char *m3[] = {"Te05", "Te0L", "Te0P", "Te0S", "Tf04", "Tf09", "Tf0A", "Tf0B", "Tf0D", "Tf0E", "Tf44", "Tf49", "Tf4A", "Tf4B", "Tf4D", "Tf4E", NULL};
    const char *m4[] = {"Te05", "Te0S", "Te09", "Te0H", "Tp01", "Tp05", "Tp09", "Tp0D", "Tp0V", "Tp0Y", "Tp0b", "Tp0e", NULL};
    const char *g1[] = {"Tg05", "Tg0D", "Tg0L", "Tg0T", NULL};
    const char *g2[] = {"Tg0f", "Tg0j", NULL};
    const char *g3[] = {"Tf14", "Tf18", "Tf19", "Tf1A", "Tf24", "Tf28", "Tf29", "Tf2A", NULL};
    const char *g4[] = {"Tg0G", "Tg0H", "Tg1U", "Tg1k", "Tg0K", "Tg0L", "Tg0d", "Tg0e", "Tg0j", "Tg0k", NULL};
    const char *const *cores = NULL, *const *graphics = NULL;
    if (strstr(brand, "Apple M1")) { cores = m1; graphics = g1; }
    else if (strstr(brand, "Apple M2")) { cores = m2; graphics = g2; }
    else if (strstr(brand, "Apple M3")) { cores = m3; graphics = g3; }
    else if (strstr(brand, "Apple M4")) { cores = m4; graphics = g4; }
    if (!cpu.count && cores) discover(&cpu, cores, "CPU core sensors average");
    if (!cpu.count && strstr(brand, "Intel")) {
        const char *diode[] = {"TC0D", NULL};
        discover(&cpu, diode, "CPU diode");
    }
    // Only the integrated Apple GPU is mapped. An arbitrary Intel/discrete GPU
    // sensor must not be attached to whichever adapter reports utilization.
    if (graphics) discover(&gpu, graphics, "GPU sensors average");
}
static void snapshot(void) {
    double fan_count;
    int inventory = read_key("FNum", &fan_count) && fan_count >= 0 && fan_count <= 16 && floor(fan_count) == fan_count;
    printf("{"); print_temperature("Cpu", &cpu); printf(","); print_temperature("Gpu", &gpu);
    printf(",\"FanCount\":");
    if (inventory) printf("%d", (int)fan_count); else printf("null");
    printf(",\"Fans\":[");
    int written = 0;
    for (int i = 0; inventory && i < (int)fan_count; i++) {
        char key[5]; snprintf(key, sizeof(key), "F%XAc", i);
        double rpm;
        if (!read_key(key, &rpm) || rpm < 0 || rpm > 100000) continue;
        char name[33]; fan_name(i, name, sizeof(name));
        printf("%s{\"Id\":\"%s\",\"Name\":", written++ ? "," : "", key);
        json_string(name); printf(",\"Rpm\":%.3f}", rpm);
    }
    printf("],\"Status\":\"%s\"}\n", cpu.count || gpu.count || (inventory && fan_count > 0) ? "Monitoring" : "Unsupported");
    fflush(stdout);
}
int main(int argc, char **argv) {
    if (argc > 2 || (argc == 2 && strcmp(argv[1], "--once"))) return 2;
    io_service_t service = IOServiceGetMatchingService(kIOMainPortDefault, IOServiceMatching("AppleSMC"));
    kern_return_t result = service ? IOServiceOpen(service, mach_task_self(), 0, &connection) : kIOReturnNotFound;
    if (service) IOObjectRelease(service);
    if (result != KERN_SUCCESS) {
        const char *status = result == kIOReturnNotPermitted || result == kIOReturnNotPrivileged ? "AccessDenied" : "Unsupported";
        char command[16];
        do {
            if (argc != 2 && (!fgets(command, sizeof(command), stdin) || strcmp(command, "read\n"))) break;
            printf("{\"Status\":\"%s\",\"Cpu\":null,\"Gpu\":null,\"FanCount\":null,\"Fans\":[]}\n", status);
            fflush(stdout);
        } while (argc != 2);
        return 0;
    }
    discover_temperatures();
    if (argc == 2) snapshot();
    else {
        // Parent owns cadence. EOF releases the connection; a hung read can be
        // terminated with the isolated process without affecting other collectors.
        char command[16];
        while (fgets(command, sizeof(command), stdin)) {
            if (strcmp(command, "read\n")) break;
            snapshot();
        }
    }
    IOServiceClose(connection);
    return 0;
}
