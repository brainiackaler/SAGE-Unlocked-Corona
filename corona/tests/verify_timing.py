"""Run the emitted RA3 stubs. The external game dispatcher and network are modelled."""
import struct
import sys
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_32
from unicorn.x86_const import (UC_X86_REG_EAX, UC_X86_REG_EIP, UC_X86_REG_ESI,
                               UC_X86_REG_ESP, UC_X86_REG_FPCW)

root = Path(sys.argv[1])
base = int((root / "timing-base.txt").read_text())
code = (root / "timing.bin").read_bytes()
engine, stack, stop = base + 0x4000, base + 0x8F00, base + 0x3000


def u32(value):
    return struct.pack("<I", value & 0xFFFFFFFF)


def f32(value):
    return struct.pack("<f", value)


class Fixture:
    def __init__(self, fps):
        self.vm = Uc(UC_ARCH_X86, UC_MODE_32)
        self.batches = []
        self.vm.mem_map(base, 0x9000)
        self.write = self.vm.mem_write
        self.write(base, code)
        self.write(base, u32(fps))
        # Replace only the missing engine epilogue, keeping the real call to stub B.
        self.write(base + 0x2106, b"\x5f\xc6\x05" + u32(base + 0x2388) +
                   b"\x01\xe9" + u32(0x3000 - 0x2113))
        self.write(base + 0x2200, b"\xa1" + u32(base + 0x2384) + b"\xc3")
        self.write(base + 0x2300, u32(base + 0x2600))
        self.write(engine + 0x58, u32(3))
        self.vm.reg_write(UC_X86_REG_FPCW, 0x37F)

    def number(self, addr, fmt="<I"):
        return struct.unpack(fmt, self.vm.mem_read(addr, 4))[0]

    def call(self, offset):
        self.vm.reg_write(UC_X86_REG_ESP, stack)
        self.write(stack, u32(stop))
        self.vm.emu_start(base + offset, stop, count=300)
        assert self.vm.reg_read(UC_X86_REG_EIP) == stop
        assert self.vm.reg_read(UC_X86_REG_ESP) == stack + 4

    def update(self, ms, hold=False):
        self.vm.reg_write(UC_X86_REG_ESI, engine)
        self.write(base + 0x2384, u32(ms))
        self.write(stack, u32(stop))
        self.write(base + 0x2388, b"\x00")
        self.vm.reg_write(UC_X86_REG_ESP, stack)
        self.vm.emu_start(base + 0x800, stop, count=300)
        assert self.vm.reg_read(UC_X86_REG_EIP) == stop
        assert self.vm.reg_read(UC_X86_REG_ESP) == stack + 4
        phase = self.number(engine + 0x58)
        advancing = not self.vm.mem_read(base + 0x2388, 1)[0]
        started = False
        if advancing:
            # A real dispatcher call runs 1..3 or 4..6. Phase 7 is a held tick.
            if phase < 6:
                assert phase == 3
                phase = 6
            elif hold:
                phase = 7
            else:
                phase = 3
                started = True
            self.write(engine + 0x58, u32(phase))
            self.call(0xA00)
            if phase != 7:
                self.batches.append(phase)
        assert self.vm.mem_read(base + 0x1180, 1)[0] == int(started)
        interp = self.number(engine + 0x60, "<f")
        assert 0 <= interp <= 1
        if phase == 3:
            assert interp <= .5
        if phase == 6:
            assert interp >= .5
        return started, phase


for fps in range(30, 241, 15):
    fixture = Fixture(fps)
    # Feed 1000 / fps as the game's x87 frame-length calculation would.
    fixture.vm.reg_write(UC_X86_REG_FPCW, 0xF7F)
    fixture.write(base + 0x2700, f32(1000 / fps))
    fixture.write(base + 0x2800, b"\xd9\x05" + u32(base + 0x2700) +
                  b"\xe9" + u32(0x280 - 0x280B))
    total = 0
    for _ in range(fps):
        fixture.call(0x2800)
        total += fixture.vm.reg_read(UC_X86_REG_ESI)
    assert abs(total - 1000) <= 1, (fps, total)
    ticks = 0
    for frame in range(10 * fps):
        started, _ = fixture.update(10000 + frame * 1000 // fps)
        ticks += started
    assert abs(ticks - 10000 / 66) <= 2, (fps, ticks)
    # Stall for 1 s then resume. Each update must start at most one tick.
    for frame in range(fps):
        started, _ = fixture.update(20000 + frame * 1000 // fps, hold=True)
        assert not started
    assert fixture.update(21000)[0]
    assert not fixture.update(21001)[0]
    resumed = sum(fixture.update(21000 + n * 1000 // fps)[0] for n in range(1, fps + 1))
    assert 14 <= resumed <= 16, (fps, resumed)

print("PASS: emitted limiter + scheduler at 30..240 FPS, 66 ms ticks, simulated network stalls and recovery")


def paired_schedulers(left, right):
    """Run two compiled schedulers against a deterministic stand-in for lockstep input."""
    fps = (left, right)
    peers = [Fixture(rate) for rate in fps]
    window, goal = 3, 300
    # A command sent at tick N permits the other player to start tick N+3.
    arrivals = [[0] * window for _ in peers]
    ticks, frames, next_ms, waits = [0, 0], [0, 0], [0, 0], [0, 0]
    starts = [[], []]
    while min(ticks) < goal:
        i = min((p for p in range(2) if ticks[p] < goal), key=next_ms.__getitem__)
        j, time = 1 - i, next_ms[i]
        assert time < 30000, (fps, "no progress", ticks)
        missing = ticks[i] >= len(arrivals[i]) or arrivals[i][ticks[i]] > time
        # Cross the 32-bit timeGetTime wrap on one peer only.
        epoch = (0xFFFFE000, 50000)[i]
        started, phase = peers[i].update(epoch + time, hold=missing)
        if phase == 7:
            waits[i] += 1
        if started:
            assert not missing and phase == 3
            starts[i].append(time)
            ticks[i] += 1
            latency = 14 + (ticks[i] * 23 + i * 11) % 55
            if ticks[i] in (55, 194):
                latency += 700
            arrivals[j].append(time + latency)
            assert abs(ticks[0] - ticks[1]) <= window
        frames[i] += 1
        # Independent clock rounding plus a one-sided render hitch.
        next_ms[i] = frames[i] * 1000 // fps[i] + (frames[i] * 13 + i) % 3
        if i and frames[i] >= fps[i] * 7:
            next_ms[i] += 170
    assert ticks == [goal, goal] and min(waits) > 0
    for times in starts:
        assert len(set(times)) == goal and 19000 < times[-1] < 24000
    assert peers[0].batches == peers[1].batches == [6, 3] * goal
    # No lost/extra starts after the stalls, even at different render rates.
    assert abs(starts[0][-1] - starts[1][-1]) <= window * 66 + 34


for pair in ((30, 120), (60, 165), (240, 90)):
    paired_schedulers(*pair)
print("PASS: paired scheduler model, 30/120, 60/165, 240/90 FPS, late input, render hitch and clock wrap")

fixture = Fixture(120)
fixture.write(base + 0x2700, f32(550))
fixture.write(base + 0x2710, b"\xd9\x05" + u32(base + 0x2700) + b"\xc3")
fixture.write(base + 0x2720, b"\xe8" + u32(0x4A0 - 0x2725) + b"\xd9\x1d" + u32(base + 0x2704) + b"\xc3")
for network, height in ((0, 825), (0xDEADBEEF, 550), (0, 825)):
    fixture.vm.reg_write(UC_X86_REG_EAX, base + 0x2710)
    fixture.vm.reg_write(UC_X86_REG_ESI, engine)
    fixture.write(base + 0x2340, u32(network))
    fixture.call(0x2720)
    assert fixture.number(base + 0x2704, "<f") == height
print("PASS: core zoom max 825 offline / 550 with network object / 825 after returning offline")
