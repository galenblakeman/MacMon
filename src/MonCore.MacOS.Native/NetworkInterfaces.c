#include <sys/types.h>
#include <sys/socket.h>
#include <sys/sysctl.h>
#include <sys/ioctl.h>
#include <net/if.h>
#include <net/if_dl.h>
#include <net/if_media.h>
#include <net/if_types.h>
#include <net/route.h>
#include <stdint.h>
#include <stddef.h>
#include <stdlib.h>
#include <string.h>
#include <errno.h>
#include <unistd.h>

struct macmon_interface {
    char name[16];
    uint64_t received, sent, speed;
    uint32_t type, up;
};
_Static_assert(IF_NAMESIZE == 16, "interface name ABI");
_Static_assert(sizeof(struct macmon_interface) == 48, "interface observation ABI");

static int link_up(int fd, const char *name, int flags, uint32_t *type)
{
    if (fd < 0 || (!(flags & IFF_UP) && *type != IFT_ETHER)) return 0;
    struct ifmediareq media = {0};
    strlcpy(media.ifm_name, name, sizeof(media.ifm_name));
    int status = ioctl(fd, SIOCGIFMEDIA, &media);
    if (status == 0 && *type == IFT_ETHER && IFM_TYPE(media.ifm_current) == IFM_IEEE80211) *type = 71;
    if (!(flags & IFF_UP)) return 0;
    if (status < 0) return errno == EINVAL || errno == EOPNOTSUPP;
    return (media.ifm_status & IFM_AVALID) && (media.ifm_status & IFM_ACTIVE);
}

// One fresh 64-bit routing snapshot for all interfaces, without DNS/address
// properties. -2 requests a larger output array; failures never publish a prefix.
__attribute__((visibility("default")))
int macmon_network_interfaces(struct macmon_interface *output, int capacity)
{
    if (!output || capacity <= 0 || capacity > 4096) return -1;
    int query[] = {CTL_NET, PF_ROUTE, 0, 0, NET_RT_IFLIST2, 0};
    for (int attempt = 0; attempt < 3; attempt++) {
        size_t length = 0;
        if (sysctl(query, 6, NULL, &length, NULL, 0) < 0 || length > 4 * 1024 * 1024) return -1;
        if (length == 0) return 0;
        char *data = malloc(length);
        if (!data) return -1;
        if (sysctl(query, 6, data, &length, NULL, 0) < 0) {
            int retry = errno == ENOMEM;
            free(data);
            if (retry) continue;
            return -1;
        }
        int fd = socket(AF_INET, SOCK_DGRAM, 0);
        int count = 0, status = 0;
        size_t offset = 0;
        while (offset < length) {
            size_t remaining = length - offset;
            // Address messages have a shorter header than interface messages.
            if (remaining < 4) { status = -1; break; }
            uint16_t message_size;
            memcpy(&message_size, data + offset, sizeof(message_size));
            size_t size = message_size;
            if (size < 4 || size > remaining) { status = -1; break; }
            if ((uint8_t)data[offset + 3] == RTM_IFINFO2) {
                if (size < sizeof(struct if_msghdr2)) { status = -1; break; }
                if (count == capacity) { status = -2; break; }
                struct if_msghdr2 *info = (void *)(data + offset);
                struct macmon_interface next = {0};
                next.type = info->ifm_data.ifi_type;
                size_t name_offset = sizeof(*info);
                if (size >= name_offset + offsetof(struct sockaddr_dl, sdl_data)) {
                    struct sockaddr_dl *link = (void *)((char *)info + name_offset);
                    if (link->sdl_family == AF_LINK && link->sdl_nlen > 0 &&
                        link->sdl_nlen < sizeof(next.name) && link->sdl_len <= size - name_offset &&
                        offsetof(struct sockaddr_dl, sdl_data) + link->sdl_nlen <= link->sdl_len) {
                        memcpy(next.name, link->sdl_data, link->sdl_nlen);
                        next.type = link->sdl_type;
                    }
                }
                if (!next.name[0] && !if_indextoname(info->ifm_index, next.name)) { status = -1; break; }
                next.received = info->ifm_data.ifi_ibytes;
                next.sent = info->ifm_data.ifi_obytes;
                next.speed = info->ifm_data.ifi_baudrate;
                next.up = link_up(fd, next.name, info->ifm_flags, &next.type);
                output[count++] = next;
            }
            offset += size;
        }
        if (fd >= 0) close(fd);
        free(data);
        return status ? status : count;
    }
    return -1;
}
