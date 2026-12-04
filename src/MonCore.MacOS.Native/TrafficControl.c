#include <sys/socket.h>
#include <sys/kern_control.h>
#include <sys/sys_domain.h>
#include <sys/ioctl.h>
#include <errno.h>
#include <string.h>
#include <unistd.h>

_Static_assert(sizeof(struct ctl_info) == 100, "control lookup layout");
_Static_assert(sizeof(struct sockaddr_ctl) == 32, "control address layout");

// Keep ioctl's variadic ABI in C, particularly on Apple Silicon. Everything after
// opening this ordinary-user datagram socket uses fixed-signature native calls.
__attribute__((visibility("default")))
int macmon_nstat_open(void)
{
    int fd = socket(PF_SYSTEM, SOCK_DGRAM, SYSPROTO_CONTROL);
    if (fd < 0) return -1;
    struct ctl_info info = {0};
    strlcpy(info.ctl_name, "com.apple.network.statistics", sizeof(info.ctl_name));
    if (ioctl(fd, CTLIOCGINFO, &info) < 0) goto fail;
    struct sockaddr_ctl address = {0};
    address.sc_len = sizeof(address);
    address.sc_family = AF_SYSTEM;
    address.ss_sysaddr = AF_SYS_CONTROL;
    address.sc_id = info.ctl_id;
    if (connect(fd, (struct sockaddr *)&address, sizeof(address)) < 0) goto fail;
    int enabled = 1;
    if (setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &enabled, sizeof(enabled)) < 0) goto fail;
    int receive_bytes = 1024 * 1024;
    (void)setsockopt(fd, SOL_SOCKET, SO_RCVBUF, &receive_bytes, sizeof(receive_bytes));
    return fd;
fail:
    {
        int failure = errno;
        close(fd);
        errno = failure;
        return -1;
    }
}
