"""Execute the actual shipped x86 scan against bounded synthetic worlds."""
import math
import struct
import sys
from pathlib import Path

from unicorn import Uc, UC_ARCH_X86, UC_MODE_32, UC_HOOK_CODE, UC_HOOK_MEM_WRITE
from unicorn.x86_const import *

CODE, END, DATA, GLOBAL, WORLD, STACK = 0x100000, 0x100800, 0xA00000, 0x900000, 0xE00000, 0xD00000
PLAYER, OTHER, BUCKETS = WORLD + 0x2000, WORLD + 0x3000, WORLD + 0x1400000
u32 = lambda n: struct.pack('<I', n & 0xFFFFFFFF)


class World:
    def __init__(self, code, objects=None, *, enabled=True, network=False, replay=False, frame=16, buckets=37):
        self.u = Uc(UC_ARCH_X86, UC_MODE_32)
        for base, size in ((CODE, 0x10000), (0x200000, 0x10000), (DATA, 0x10000),
                           (GLOBAL, 0x10000), (WORLD, 0x1800000), (STACK, 0x10000)):
            self.u.mem_map(base, size)
        self.u.mem_write(CODE, code)
        self.u.mem_write(0x200200, bytes.fromhex('d9 41 04 c3'))  # Real x87 return of body health fraction.
        self.u.mem_write(0x200400, bytes.fromhex('0f b6 41 30 83 e0 01 c2 04 00'))
        self.u.mem_write(0x200000, b'\xc2\x04\x00')
        self.u.mem_write(0x200100, b'\xc2\x04\x00')
        self.u.mem_write(0x200300, b'\xc2\x04\x00')
        for address, value in ((DATA, int(enabled)), (GLOBAL, WORLD), (GLOBAL+4, int(network)),
                               (GLOBAL+8, WORLD+0x1000), (GLOBAL+12, WORLD+0x8000),
                               (WORLD+0x44, int(replay)), (WORLD+0x50, frame),
                               (WORLD+0x1028, PLAYER), (WORLD+0xC0, BUCKETS), (WORLD+0xC4, buckets),
                               (WORLD+0xC8,len(objects or [1]))):
            self.put(address, value)
        self.ids, self.messages, self.cycles, self.instructions = [], [], 0, 0
        self.before_command = None
        self.u.hook_add(UC_HOOK_CODE, self.callback)
        self.objects = []
        for i, obj in enumerate(objects or [dict(id=42, health=.5)]):
            base = WORLD + 0x10000 + i * 0x800
            node, template, body = base + 0x500, base + 0x520, base + 0x700
            self.put(base+4, template)
            self.put(template+0xC0, 0 if obj.get('unit') else 0x202)
            self.put(base+0x418, OTHER if obj.get('enemy') else PLAYER)
            self.put(base+0x80, obj.get('status', 0))
            self.put(base+0x470, 0x100 if obj.get('deleted') else 0)
            self.put(base+0xDC, obj['id'])
            self.put(base+0x33C, 0 if obj.get('no_body') else body)
            self.put(base+0x384, 0 if obj.get('no_repair') else base+0x620)
            self.put(base+0x650, int(obj.get('repairing',False)))
            self.put(body, WORLD+0x9000)
            self.put(WORLD+0x9040, 0x200200)
            self.u.mem_write(body+4, struct.pack('<f', obj.get('health', .5)))
            slot = BUCKETS + 4 * (obj['id'] % buckets)
            self.put(node, obj['id']); self.put(node+4, base); self.put(node+8, self.get(slot)); self.put(slot, node)
            self.objects.append(base)

    def put(self, at, value): self.u.mem_write(at, u32(value))
    def get(self, at): return struct.unpack('<I', self.u.mem_read(at, 4))[0]

    def callback(self, u, address, size, _):
        self.instructions += 1
        if address == 0x200000:
            assert self.get(GLOBAL+4) == 0, 'A network match reached message creation'
            assert u.reg_read(UC_X86_REG_ECX) == WORLD+0x8000
            self.messages.append(self.get(u.reg_read(UC_X86_REG_ESP)+4))
            u.reg_write(UC_X86_REG_EAX, WORLD+0xA000)
        elif address == 0x200100:
            assert u.reg_read(UC_X86_REG_ECX) == WORLD+0xA000
            ident = self.get(u.reg_read(UC_X86_REG_ESP)+4)
            self.ids.append(ident)
            # Apply what the game does on its next logic tick, for duplicate suppression tests.
            for obj in self.objects:
                if self.get(obj+0xDC) == ident: self.put(self.get(obj+0x384)+0x30, 1)
        elif address == 0x200300:
            self.cycles += 100
            self.u.mem_write(self.get(u.reg_read(UC_X86_REG_ESP)+4), struct.pack('<Q', self.cycles))
            u.reg_write(UC_X86_REG_EAX, 1)
        if self.before_command and address == 0x200200:
            self.before_command(self)

    def run(self, pristine=False):
        self.u.mem_write(DATA+0x300,struct.pack('<ff',17.25,-3.5))
        init=bytes.fromhex('d9 05')+u32(DATA+0x304)+bytes.fromhex('d9 05')+u32(DATA+0x300)
        self.u.mem_write(CODE+0x1000,init)
        self.u.emu_start(CODE+0x1000,CODE+0x1000+len(init),count=2)
        regs = (UC_X86_REG_EAX, UC_X86_REG_EBX, UC_X86_REG_ECX, UC_X86_REG_EDX, UC_X86_REG_ESI, UC_X86_REG_EDI, UC_X86_REG_EBP)
        expected = {r: 0x12340000 + n for n,r in enumerate(regs)}
        for r,v in expected.items(): self.u.reg_write(r,v)
        self.u.reg_write(UC_X86_REG_ESP, STACK+0x8000)
        self.u.reg_write(UC_X86_REG_EFLAGS, 0x246)
        self.u.reg_write(UC_X86_REG_FPCW, 0x37F)
        self.u.reg_write(UC_X86_REG_MXCSR, 0x1F80)
        for i in range(8): self.u.reg_write(UC_X86_REG_XMM0+i, (i+1) * 0x1234567890ABCDEF)
        self.u.emu_start(CODE, END, count=3000000)
        assert self.u.reg_read(UC_X86_REG_EIP) == END
        if pristine:
            expected[UC_X86_REG_ESI] = expected[UC_X86_REG_ECX]
        for r,v in expected.items(): assert self.u.reg_read(r)==v, (r, hex(self.u.reg_read(r)), hex(v))
        assert self.u.reg_read(UC_X86_REG_ESP) == STACK+0x8000-(12 if pristine else 0)
        assert self.u.reg_read(UC_X86_REG_EFLAGS) == 0x246
        assert self.u.reg_read(UC_X86_REG_FPCW) == 0x37F
        assert self.u.reg_read(UC_X86_REG_MXCSR) == 0x1F80
        for i in range(8): assert self.u.reg_read(UC_X86_REG_XMM0+i)==(i+1)*0x1234567890ABCDEF
        save=bytes.fromhex('d9 1d')+u32(DATA+0x308)+bytes.fromhex('d9 1d')+u32(DATA+0x30C)
        self.u.mem_write(CODE+0x1100,save)
        self.u.emu_start(CODE+0x1100,CODE+0x1100+len(save),count=2)
        assert struct.unpack('<ff',self.u.mem_read(DATA+0x308,8))==(17.25,-3.5),'x87 stack values changed'
        return self


def main():
    root = Path(sys.argv[1])
    code = (root/'repair-stub.bin').read_bytes()
    w = World(code).run()
    assert w.ids == [42] and w.messages == [0x228]
    assert w.get(DATA+16)==1 and w.get(DATA+24)==1 and w.get(DATA+40)==100
    for frame in (16,17,23,24,32):
        w.put(WORLD+0x50,frame); w.run()
    assert w.ids == [42], 'Repeated scans restarted/toggled an existing repair'
    w.put(w.get(w.objects[0]+0x384)+0x30,0); w.put(WORLD+0x50,40); w.run()
    assert w.ids == [42,42], 'A subsequent injury did not re-arm'
    print('PASS: normal start-repair message + object ID; duplicate suppression and subsequent injury')
    for kw, status in ((dict(enabled=False),2),(dict(network=True),3),(dict(replay=True),4),(dict(frame=0),0)):
        w=World(code,**kw).run(); assert not w.ids and w.get(DATA+4)==status
    w=World(code); w.put(GLOBAL,0); w.run(); assert not w.ids
    w=World(code); w.put(GLOBAL+4,0xDEADBEEF); w.put(GLOBAL,0); w.run(); assert not w.ids
    w=World(code); w.before_command=lambda w:w.put(GLOBAL+4,1); w.run(); assert not w.ids
    print('PASS: actual network object, replay, loading, null world and network change block commands')
    for field,value in ((DATA,0), (WORLD+0x44,1), (GLOBAL,0), (GLOBAL+8,0),
                        (WORLD+0x1028,OTHER), (GLOBAL+12,0)):
        w=World(code)
        w.before_command=lambda s:s.put(field,value)
        w.run()
        assert not w.messages and not w.ids, hex(field)
    w=World(code)
    w.before_command=lambda s:s.put(s.objects[0]+0x418,OTHER)
    w.run()
    assert not w.messages
    w=World(code,enabled=False,replay=True).run()
    assert w.get(DATA+4)==4 and not w.ids
    w=World(code,[dict(id=i+1) for i in range(64)],buckets=1).run()
    assert len(w.ids)==32
    for flag,status in ((GLOBAL+4,3),(WORLD+0x44,4)):
        w.put(flag,1); w.run()
        assert w.get(DATA+4)==status and not w.get(DATA+72) and len(w.ids)==32
        w.put(flag,0)
    w.run()
    assert len(w.ids)==64 and len(set(w.ids))==64
    print('PASS: mid-scan mode, hotkey, queue and ownership transitions; resume after a same-frame rematch')
    specs=[dict(id=1,enemy=True),dict(id=2,unit=True),dict(id=3,health=1),dict(id=4,health=0),
           dict(id=5,health=-.5),dict(id=6,health=math.nan),dict(id=7,health=math.inf),dict(id=8,no_body=True),
           dict(id=9,deleted=True),dict(id=30,no_repair=True),dict(id=31,repairing=True)]+[dict(id=10+i,status=flag) for i,flag in enumerate((1,4,8,0x40000,0x200000,0x400000,0x800000))]
    assert not World(code,specs).run().ids
    World((root/'repair-pristine-stub.bin').read_bytes()).run(pristine=True)
    print('PASS: owner/structure/health/construction/death/sale/rebuild filters; raw and chained camera hooks')
    w=World(code,[dict(id=i+1) for i in range(100)]).run(); assert len(w.ids)==32 and w.get(DATA+28)==1
    for frame in range(17,22): w.put(WORLD+0x50,frame); w.run()
    assert len(w.ids)==100 and len(set(w.ids))==100
    w=World(code,[dict(id=i+1,unit=True) for i in range(8200)],buckets=37).run()
    assert w.get(DATA+20)==2048 and w.get(DATA+28)==1
    for frame in range(17,22): w.put(WORLD+0x50,frame); w.run()
    assert w.get(DATA+20)==8200 and w.get(DATA+72)==0
    # A large sparse hash table resumes without dropping the final bucket.
    w=World(code,[dict(id=49999)],buckets=50000).run()
    assert not w.ids
    for frame in range(17,43): w.put(WORLD+0x50,frame); w.run()
    assert w.ids==[49999] and w.get(DATA+72)==0
    w=World(code,[dict(id=1)]+[dict(id=i+2,unit=True) for i in range(9000)],buckets=1).run()
    for frame in range(17,23): w.put(WORLD+0x50,frame); w.run()
    assert w.ids==[1], 'A long collision chain hid its final building'
    # An object removed between batches cannot leave a dangling cursor pointer.
    w=World(code,[dict(id=i+1) for i in range(100)],buckets=1).run()
    slot=BUCKETS
    last=w.get(DATA+68)
    node=w.get(slot); prev=0
    while node:
        nxt=w.get(node+8)
        if w.get(node)==last:
            w.put(prev+8 if prev else slot,nxt); break
        prev,node=node,nxt
    for frame in range(17,22): w.put(WORLD+0x50,frame); w.run()
    assert len(w.ids)==100
    print('PASS: bounded batches cover 8200 objects/50000 buckets; 32-command fairness and deleted cursor ID recovery')
    print('PASS: full register/flags/stack/x87 control/XMM preservation')


if __name__ == '__main__': main()
