"""Exercise a resource drop at the particle pool size read, including recovery."""
from pathlib import Path
import struct
import sys

from unicorn import Uc, UcError, UC_ARCH_X86, UC_MODE_32, UC_ERR_READ_UNMAPPED
from unicorn.x86_const import *

CODE, ENTRY, DATA, SLOT, BUFFER, CLIENT, STACK = (
    0x100000, 0x100800, 0x900000, 0x900100, 0x900200, 0x900300, 0x910000
)
u32 = lambda n: struct.pack("<I", n)


def exercise(stub, slot, capacity, stride, guarded):
    cpu = Uc(UC_ARCH_X86, UC_MODE_32)
    for base in (CODE, DATA, STACK):
        cpu.mem_map(base, 4096)
    cpu.mem_write(CODE, stub)
    native = bytes.fromhex("8b 14 87 8b 42 10")
    call = b"\xe8" + u32((CODE - ENTRY - 5) & 0xffffffff) + b"\x90"
    cpu.mem_write(ENTRY, (call if guarded else native) + bytes.fromhex("99 f7 79 24"))
    # The unselected slot deliberately holds a non-buffer resource.
    cpu.mem_write(SLOT, u32(0xDEAD0000) * 2)
    cpu.mem_write(SLOT + slot * 4, u32(BUFFER if capacity else 0))
    cpu.mem_write(BUFFER + 16, u32(capacity))
    cpu.mem_write(CLIENT + 36, u32(stride))
    cpu.mem_write(DATA, u32(7))
    before = cpu.mem_read(SLOT, 0x300)
    registers = {UC_X86_REG_ECX: CLIENT, UC_X86_REG_EDI: SLOT, UC_X86_REG_EBX: 1234,
                 UC_X86_REG_ESI: 567, UC_X86_REG_EBP: 998, UC_X86_REG_ESP: STACK + 0x800,
                 UC_X86_REG_XMM0: 0x123456789ABCDEF0123456789ABCDEF0}
    for reg, value in registers.items():
        cpu.reg_write(reg, value)
    cpu.reg_write(UC_X86_REG_EFLAGS, 0x247)
    cpu.reg_write(UC_X86_REG_EAX, slot)
    cpu.emu_start(ENTRY, ENTRY + 6, count=100)
    assert cpu.reg_read(UC_X86_REG_EIP) == ENTRY + 6
    assert cpu.reg_read(UC_X86_REG_EFLAGS) == 0x247
    assert cpu.reg_read(UC_X86_REG_EDX) == (BUFFER if capacity else 0)
    assert cpu.reg_read(UC_X86_REG_EAX) == (capacity or 2048)
    for reg, value in registers.items():
        assert cpu.reg_read(reg) == value
    cpu.emu_start(ENTRY + 6, ENTRY + 10, count=8)
    assert cpu.mem_read(SLOT, 0x300) == before
    assert cpu.mem_read(DATA, 4) == u32(7 + int(not capacity))
    result = cpu.reg_read(UC_X86_REG_EAX), cpu.reg_read(UC_X86_REG_EDX)
    assert result == divmod(capacity or 2048, stride)
    return result


if __name__ == "__main__":
    stub = Path(sys.argv[1], "particle-capacity.bin").read_bytes()
    for slot in (0, 1):
        for stride in (1, 3, 4, 5, 8, 9, 40):
            try:
                exercise(stub, slot, 0, stride, False)
            except UcError as exc:
                assert exc.errno == UC_ERR_READ_UNMAPPED
            else:
                raise AssertionError("Missing buffer did not reproduce the native read failure")
            for count in (1, 1024, 2048, 4096):
                assert exercise(stub, slot, count, stride, True) == exercise(stub, slot, count, stride, False)
            assert exercise(stub, slot, 0, stride, True) == exercise(stub, slot, 2048, stride, False)
    print("PASS: particle capacity, reproduced missing resource, native quotient/remainder and live resource priority")
