/* ABI guards for DarwinSocketApi, verified against both supported macOS targets. */
#include <stddef.h>
#include <sys/proc_info.h>
#include <sys/socket.h>
#include <sys/resource.h>
_Static_assert(sizeof(struct rusage_info_v2) == 160, "rusage v2 size changed");
_Static_assert(offsetof(struct rusage_info_v2, ri_phys_footprint) == 72, "footprint offset changed");
_Static_assert(offsetof(struct proc_bsdinfo, pbi_nfiles) == 96, "open file count offset changed");
_Static_assert(offsetof(struct proc_bsdinfo, pbi_nice) == 116, "nice offset changed");
_Static_assert(sizeof(struct proc_fdinfo) == 8, "proc_fdinfo size changed");
_Static_assert(sizeof(struct socket_fdinfo) == 792, "socket_fdinfo size changed");
#define CHECK(member, value) _Static_assert(offsetof(struct socket_fdinfo, member) == value, #member " offset changed")
CHECK(psi.soi_so, 160);
CHECK(psi.soi_type, 176);
CHECK(psi.soi_protocol, 180);
CHECK(psi.soi_family, 184);
CHECK(psi.soi_kind, 256);
CHECK(psi.soi_proto.pri_in.insi_fport, 264);
CHECK(psi.soi_proto.pri_in.insi_lport, 268);
CHECK(psi.soi_proto.pri_in.insi_gencnt, 272);
CHECK(psi.soi_proto.pri_in.insi_vflag, 288);
CHECK(psi.soi_proto.pri_in.insi_faddr, 296);
CHECK(psi.soi_proto.pri_in.insi_laddr, 312);
CHECK(psi.soi_proto.pri_in.insi_v6.in6_ifindex, 340);
CHECK(psi.soi_proto.pri_tcp.tcpsi_state, 344);
_Static_assert(AF_INET == 2 && AF_INET6 == 30 && PROX_FDTYPE_SOCKET == 2, "socket constants changed");
