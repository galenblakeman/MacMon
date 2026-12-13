#include <stddef.h>
#include <sys/stat.h>
_Static_assert(sizeof(struct stat) == 144, "Darwin stat ABI size");
_Static_assert(offsetof(struct stat, st_mode) == 4, "Darwin stat mode offset");
_Static_assert(offsetof(struct stat, st_uid) == 16, "Darwin stat uid offset");
