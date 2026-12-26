"""Execute the actual x86 wait shim using synthetic Win32 timer calls."""
from pathlib import Path
import struct
import sys

from unicorn import Uc, UC_ARCH_X86, UC_MODE_32, UC_HOOK_CODE
from unicorn.x86_const import *

CODE, ARM, WAIT, REMAINING, STACK = 0x100000, 0x200000, 0x200100, 0x900000, 0xD00000


def run(code, ms, armed=True, flags=0x247, wake=0):
    cpu = Uc(UC_ARCH_X86, UC_MODE_32)
    for base in (CODE, ARM, REMAINING, STACK):
        cpu.mem_map(base, 0x4000)
    cpu.mem_write(CODE, code)
    entry = CODE + 0x800
    cpu.mem_write(entry, b"\xe8" + struct.pack("<i", CODE - entry - 5))
    # stdcall, clobber volatile integer, SSE and x87 values, and change flags
    clobber = bytes.fromhex("31 C9 31 D2 0F 57 C0 D9 EE B8")
    cpu.mem_write(ARM, clobber + struct.pack("<I", int(armed)) + b"\xc2\x18\x00")
    cpu.mem_write(WAIT, clobber + struct.pack("<I", wake) + b"\xc2\x0c\x00")
    regs = {
        UC_X86_REG_EAX: 987, UC_X86_REG_EBX: 665, UC_X86_REG_ECX: 7654,
        UC_X86_REG_EDX: ms, UC_X86_REG_EBP: 98761, UC_X86_REG_ESI: 76688,
        UC_X86_REG_EDI: 4763, UC_X86_REG_ESP: STACK + 0x1824,
        UC_X86_REG_EFLAGS: flags, UC_X86_REG_FPCW: 0x37f,
        UC_X86_REG_XMM0: 0x123456789abcdef123456789abcd, UC_X86_REG_FPSW: 0,
        UC_X86_REG_FPTAG: 0xffff,
    }
    for reg, value in regs.items():
        cpu.reg_write(reg, value)
    calls = []

    def inspect(uc, addr, size, context):
        if addr not in (ARM, WAIT):
            return
        calls.append(addr)
        args = uc.reg_read(UC_X86_REG_ESP) + 4
        if addr == ARM:
            handle, due, period, apc, arg, resume = struct.unpack("<6I", uc.mem_read(args, 24))
            assert (handle, period, apc, arg, resume) == (0x1234, 0, 0, 0, 0)
            assert struct.unpack("<q", uc.mem_read(due, 8))[0] == (2 - ms) * 10000
        else:
            assert struct.unpack("<3I", uc.mem_read(args, 12)) == (0x1234, ms - 1, 1)

    cpu.hook_add(UC_HOOK_CODE, inspect)
    cpu.emu_start(entry, entry + 5, count=200)
    assert cpu.reg_read(UC_X86_REG_EIP) == entry + 5
    expected = ([ARM, WAIT] if armed else [ARM]) if 3 <= ms <= 34 else []
    assert calls == expected, (calls, expected)
    for reg, value in regs.items():
        assert cpu.reg_read(reg) == value, (ms, reg, cpu.reg_read(reg), value)
    assert bytes(cpu.mem_read(REMAINING, 4)) == struct.pack("<I", ms)


if __name__ == "__main__":
    shim = Path(sys.argv[1], "frame-wait.bin").read_bytes()
    for slack in [0, 1, 2, 3, 4, 8, 9, 16, 33, 34, 35, 250, 0xFFFFFFFF]:
        for carry in [0, 1]:
            for armed, wake in [(False, 0), (True, 0), (True, 192), (True, 258), (True, 0xffffffff)]:
                run(shim, slack, armed, 0x246 | carry, wake)
    print("PASS: wait/no wait, relative time, bounded alertable wait, failure, flags and CPU state")
