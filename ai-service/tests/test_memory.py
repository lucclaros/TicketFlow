from ticketflow_ai.memory import available_in_meminfo, free_physical_memory

MEMINFO = """MemTotal:       16000000 kB
MemFree:         1000000 kB
MemAvailable:    5242880 kB
Buffers:          100000 kB
"""


def test_meminfo_gives_the_available_memory_in_bytes() -> None:
    assert available_in_meminfo(MEMINFO) == 5242880 * 1024


def test_meminfo_without_a_readable_value_gives_none() -> None:
    assert available_in_meminfo("MemTotal: 16000000 kB\n") is None
    assert available_in_meminfo("MemAvailable: many kB\n") is None
    assert available_in_meminfo("MemAvailable: 100 MB\n") is None


def test_this_machine_reports_its_free_memory() -> None:
    # CI runs on Linux and the development machine on Windows: both report a number.
    free = free_physical_memory()

    assert free is not None
    assert free > 0
