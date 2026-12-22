"""Free physical memory, checked before a model is loaded (D-014)."""

import ctypes
import sys
from pathlib import Path

_MEMINFO = Path("/proc/meminfo")


class _MemoryStatus(ctypes.Structure):
    _fields_ = [  # The layout of MEMORYSTATUSEX.
        ("dwLength", ctypes.c_ulong),
        ("dwMemoryLoad", ctypes.c_ulong),
        ("ullTotalPhys", ctypes.c_ulonglong),
        ("ullAvailPhys", ctypes.c_ulonglong),
        ("ullTotalPageFile", ctypes.c_ulonglong),
        ("ullAvailPageFile", ctypes.c_ulonglong),
        ("ullTotalVirtual", ctypes.c_ulonglong),
        ("ullAvailVirtual", ctypes.c_ulonglong),
        ("ullAvailExtendedVirtual", ctypes.c_ulonglong),
    ]


def free_physical_memory() -> int | None:
    """Bytes of physical memory available now, or None when the system does not say."""
    if sys.platform == "win32":
        status = _MemoryStatus()
        status.dwLength = ctypes.sizeof(_MemoryStatus)
        if ctypes.windll.kernel32.GlobalMemoryStatusEx(ctypes.byref(status)):
            return int(status.ullAvailPhys)
        return None
    return available_in_meminfo(_MEMINFO.read_text()) if _MEMINFO.exists() else None


def available_in_meminfo(text: str) -> int | None:
    """MemAvailable from Linux's /proc/meminfo, in bytes."""
    for line in text.splitlines():
        name, _, value = line.partition(":")
        parts = value.split()
        if name == "MemAvailable" and len(parts) == 2 and parts[1] == "kB" and parts[0].isdigit():
            return int(parts[0]) * 1024
    return None
