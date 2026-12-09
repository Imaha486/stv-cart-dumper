#!/usr/bin/env python3
# -*- coding: utf-8 -*-
"""
ST-V cartridge dump receiver  (for stv_dumper_sa7_*_27c4002.bin + RP2040-Zero UART bridge)

usage:
  python stv_receive.py COM9                 # receive to ./dump/
  python stv_receive.py COM9 -o puyosun      # output folder
  python stv_receive.py --split puyosun      # only split/verify an existing dump (no serial)

Block format (big-endian, sent by the dump BIOS at 2,000,000 bps 8N1):
  'STVD' addr(4) len(4) data(len) sum(4)     sum = 32-bit sum of all 16-bit words in data
  'STVT' id(4) addr(4) len(4) data(len) sum(4) 315-5838 read-through record (SA7+), saved under <out>/chip/<id>.bin
  'STVE'                                      end of one full pass (BIOS repeats forever)
315-5838 carts (Decathlete, Name Club, some Print Club): the chip hides the last 16 bytes of each 8MB bank
behind its registers. SA7 reads the cart again through the chip; this script builds the word mapping
ROM->chip from the rest of the bank, inverts the 16 hidden bytes and patches them into cs0.bin/cs1.bin
(see chip_report.txt).
Received image addresses: CS0 = 0x22000000-0x23FFFFFF (32MB) -> cs0.bin
                          CS1 = 0x24000000-0x24FFFFFF (16MB) -> cs1.bin
Address = ST-V A-bus address | 0x20000000 (cache-through). cs0.bin offset 0 = A-bus 0x02000000.
"""
import sys, os, time, struct, zlib, argparse

CS0_BASE, CS0_SIZE = 0x22000000, 0x02000000
CS1_BASE, CS1_SIZE = 0x24000000, 0x01000000
BLOCK = 0x10000

# MAME layouts: (filename, cs, offset, size, mode, crc32)
#   mode 'w' = 16-bit ROM (file = byte-swapped vs. received stream? no: MAME ROM_LOAD16_WORD_SWAP
#              files are little-endian word images; our stream is big-endian SH-2 order -> swap)
#   mode 'b' = 8-bit ROM on odd bytes (ROM_LOAD16_BYTE, skip 1)
LAYOUTS = {
    'puyosun': [
        # names as in MAME src/mame/sega/stv.cpp
        ('epr19531.13', 0, 0x0000000, 0x080000, 'b', 0xac81024f),
        ('mpr19533.2',  0, 0x0400000, 0x400000, 'w', 0x17ec54ba),
        ('mpr19534.3',  0, 0x0800000, 0x400000, 'w', 0x820e4781),
        ('mpr19535.4',  0, 0x0C00000, 0x400000, 'w', 0x94fadfa4),
        ('mpr19536.5',  0, 0x1000000, 0x400000, 'w', 0x5765bc9c),
        ('mpr19537.6',  0, 0x1400000, 0x400000, 'w', 0x8b736686),
        ('mpr19532.1',  0, 0x1800000, 0x400000, 'w', 0x985f0c9d),
        ('mpr19538.8',  0, 0x1C00000, 0x400000, 'w', 0x915a723e),
        ('mpr19539.9',  1, 0x0000000, 0x400000, 'w', 0x72a297e5),
    ],
}

def crc(b): return zlib.crc32(b) & 0xffffffff

def layout_from_mame(path, setname):
    """parse ROM_START(setname) ... ROM_END from MAME stv.cpp -> layout list"""
    import re
    src = open(path, encoding='utf-8', errors='replace').read()
    m = re.search(r'ROM_START\(\s*%s\s*\)(.*?)ROM_END' % re.escape(setname), src, re.S)
    if not m: raise SystemExit('set %s not found in %s' % (setname, path))
    body = m.group(1)
    # only the "cart" region
    cart = re.search(r'ROM_REGION32_BE\(\s*0x[0-9a-fA-F]+\s*,\s*"cart".*?(?=ROM_REGION|$)', body, re.S)
    body = cart.group(0) if cart else body
    lay = []
    for mm in re.finditer(r'(ROM_LOAD16_WORD_SWAP|ROM_LOAD16_BYTE|ROM_LOAD)\(\s*"([^"]+)"\s*,\s*0x([0-9a-fA-F]+)\s*,\s*0x([0-9a-fA-F]+)\s*,\s*CRC\(([0-9a-fA-F]+)\)', body):
        kind, name, off, size, c = mm.groups(); off = int(off, 16); size = int(size, 16); c = int(c, 16)
        if kind == 'ROM_LOAD16_BYTE': mode = 'b'; off &= ~1
        elif kind == 'ROM_LOAD16_WORD_SWAP': mode = 'w'
        else: mode = 'r'
        cs = 1 if off >= CS0_SIZE else 0
        lay.append((name, cs, off - (CS0_SIZE if cs else 0), size, mode, c))
    if not lay: raise SystemExit('no cart ROMs found for %s' % setname)
    return lay

def swap16(b):
    out = bytearray(len(b)); out[0::2] = b[1::2]; out[1::2] = b[0::2]; return bytes(out)

class Image:
    def __init__(self, outdir):
        self.outdir = outdir
        os.makedirs(outdir, exist_ok=True)
        self.cs0 = bytearray(b'\xff' * CS0_SIZE)
        self.cs1 = bytearray(b'\xff' * CS1_SIZE)
        self.have = set()
        self.total = (CS0_SIZE + CS1_SIZE) // BLOCK
        self.bad = 0
        self.chip = {}          # 315-5838 records: id -> bytearray
        self.chip_have = {}     # id -> set(addr)
        self.pass_done = False  # an 'STVE' arrived while the image was complete
    def put_chip(self, rid, addr, data):
        size = CHIP_SIZES.get(rid[0], 0) if rid[1].isdigit() else 0
        if rid not in self.chip:
            self.chip[rid] = bytearray(b'\xff' * max(size, addr + len(data))); self.chip_have[rid] = set()
        f = self.chip[rid]
        if addr + len(data) > len(f): f += b'\xff' * (addr + len(data) - len(f))
        f[addr:addr + len(data)] = data
        self.chip_have[rid].add(addr)
    def put(self, addr, data):
        if CS0_BASE <= addr < CS0_BASE + CS0_SIZE:
            o = addr - CS0_BASE; self.cs0[o:o+len(data)] = data
        elif CS1_BASE <= addr < CS1_BASE + CS1_SIZE:
            o = addr - CS1_BASE; self.cs1[o:o+len(data)] = data
        else:
            return False
        self.have.add(addr); return True
    def in_range(self, addr):
        return CS0_BASE <= addr < CS0_BASE + CS0_SIZE or CS1_BASE <= addr < CS1_BASE + CS1_SIZE
    def complete(self): return len(self.have) >= self.total
    def finished(self): return self.complete() and self.pass_done
    def save(self):
        open(os.path.join(self.outdir, 'cs0.bin'), 'wb').write(self.cs0)
        open(os.path.join(self.outdir, 'cs1.bin'), 'wb').write(self.cs1)
        if self.chip:
            cd = os.path.join(self.outdir, 'chip'); os.makedirs(cd, exist_ok=True)
            for k, v in self.chip.items(): open(os.path.join(cd, k + '.bin'), 'wb').write(v)
        missing = []
        for a in range(CS0_BASE, CS0_BASE + CS0_SIZE, BLOCK):
            if a not in self.have: missing.append(a)
        for a in range(CS1_BASE, CS1_BASE + CS1_SIZE, BLOCK):
            if a not in self.have: missing.append(a)
        with open(os.path.join(self.outdir, 'status.txt'), 'w') as f:
            f.write('blocks ok: %d / %d   bad blocks seen: %d\n' % (len(self.have), self.total, self.bad))
            f.write('cs0.bin crc32 %08x\ncs1.bin crc32 %08x\n' % (crc(self.cs0), crc(self.cs1)))
            if self.chip: f.write('315-5838 records: ' + ' '.join(sorted(self.chip)) + '\n')
            if missing: f.write('missing: ' + ' '.join('%08X' % a for a in missing) + '\n')
        return missing

def receive(port, outdir, baud=115200):
    import serial, threading, queue  # pip install pyserial
    img = Image(outdir)
    ser = serial.Serial(port, baud, timeout=0.05)
    try: ser.set_buffer_size(rx_size=1 << 20)      # Windows: enlarge driver RX buffer
    except Exception: pass
    # dedicated reader thread: the serial port is drained continuously even while we checksum blocks
    q = queue.Queue(); stop = threading.Event()
    def reader():
        while not stop.is_set():
            try:
                n = ser.in_waiting
                c = ser.read(n if n > 0 else 1)
            except Exception:
                break
            if c: q.put(c)
    threading.Thread(target=reader, daemon=True).start()
    def read_chunk():
        try: c = q.get(timeout=1)
        except queue.Empty: return b''
        parts = [c]
        try:
            while True: parts.append(q.get_nowait())
        except queue.Empty: pass
        return b''.join(parts)
    print('listening on %s ... (power-cycle / reset the ST-V now if nothing arrives)' % port)
    buf = bytearray(); t0 = time.time(); last = 0; lastsave = time.time(); passes = 0
    nbytes = 0; lastshow = 0; rawf = open(os.path.join(outdir, 'raw_head.bin'), 'wb'); rawleft = 1 << 20
    try:
        while not img.finished():
            chunk = read_chunk()
            if chunk:
                buf += chunk; nbytes += len(chunk)
                if rawleft > 0: rawf.write(chunk[:rawleft]); rawleft -= len(chunk)
            # parse as many blocks as possible
            while True:
                i = buf.find(b'STV')
                if i < 0:
                    if len(buf) > 2: buf = buf[-2:]
                    break
                if i > 0:
                    txt = bytes(buf[:i])
                    if all(32 <= c < 127 or c in (10, 13) for c in txt):
                        sys.stdout.write(txt.decode('ascii')); sys.stdout.flush()
                    del buf[:i]
                if len(buf) < 4: break
                tag = buf[3:4]
                if tag == b'E':
                    passes += 1; del buf[:4]
                    print('\n-- end of pass %d: %d/%d blocks, %d bad, %d chip records' % (passes, len(img.have), img.total, img.bad, len(img.chip)))
                    if img.complete(): img.pass_done = True
                    continue
                if tag == b'T':
                    if len(buf) < 16: break
                    rid = bytes(buf[4:8]).decode('ascii', 'replace'); addr, ln = struct.unpack('>II', buf[8:16])
                    if ln == 0 or ln > 0x100000 or (ln & 1) or not rid.replace('-', '').isalnum():
                        del buf[:3]; continue
                    if len(buf) < 16 + ln + 4: break
                    data = bytes(buf[16:16+ln]); (sumrx,) = struct.unpack('>I', buf[16+ln:20+ln])
                    if (sum(struct.unpack('>%dH' % (ln // 2), data)) & 0xffffffff) == sumrx:
                        img.put_chip(rid, addr, data); del buf[:20+ln]
                        if rid[0] != 'c' or addr == 0:
                            sys.stdout.write('\n[315-5838 %s] %s\n' % (rid, data[:16].hex(' '))); sys.stdout.flush()
                    else:
                        img.bad += 1; del buf[:3]
                    continue
                if tag != b'D':
                    del buf[:3]; continue
                if len(buf) < 12: break
                addr, ln = struct.unpack('>II', buf[4:12])
                if ln == 0 or ln > 0x100000 or (ln & 1):
                    del buf[:3]; continue
                if len(buf) < 12 + ln + 4: break
                data = bytes(buf[12:12+ln]); (sumrx,) = struct.unpack('>I', buf[12+ln:16+ln])
                s = sum(struct.unpack('>%dH' % (ln // 2), data))
                if (s & 0xffffffff) == sumrx and img.put(addr, data):
                    del buf[:16+ln]
                else:
                    if img.in_range(addr): img.bad += 1
                    del buf[:3]
            n = len(img.have)
            if n != last or time.time() - lastshow > 0.5:
                el = time.time() - t0
                rate = nbytes / el / 1024 if el > 0 else 0
                cn = sum(len(v) for k, v in img.chip_have.items() if k[0] == 'c')
                sys.stdout.write('\r[%5d/%5d blocks] rx %8d bytes %6.1f KB/s  bad=%d  chip=%d  %4.0fs   ' % (n, img.total, nbytes, rate, img.bad, cn, el)); sys.stdout.flush()
                last = n; lastshow = time.time()
                if time.time() - lastsave > 30:
                    img.save(); lastsave = time.time()
    except KeyboardInterrupt:
        print('\ninterrupted')
    stop.set(); rawf.close()
    head = open(os.path.join(outdir, 'raw_head.bin'), 'rb').read(64)
    print('\nfirst bytes: ' + head.hex(' ') + '\n  as text: ' + ''.join(chr(c) if 32 <= c < 127 else '.' for c in head))
    if img.chip:
        print('\n' + recover_5838(img))
    missing = img.save()
    print('\nsaved to %s/  (%d/%d blocks, %d bad)' % (outdir, len(img.have), img.total, img.bad))
    if missing: print('MISSING %d blocks (leave the board running and start again to fill them)' % len(missing))
    return img

# ---------------- 315-5838 read-through recovery ----------------
CHIP_SIZES = {'c': 0x800000, 'p': 64, 't': 256, 'u': 16, 'v': 32}
BANK = 0x800000

def recover_5838(img):
    """Build ROM-word -> chip-word mapping per bank from chip/cN-1.bin vs the raw image, invert the 8 words
    hidden under the register window (from uN/tN/vN/cN tail reads) and patch them into img.cs0/cs1.
    Returns the report text (also written to <out>/chip_report.txt)."""
    L = []
    def P(t): L.append(t)
    probes = sorted(k for k in img.chip if k[0] == 'p')
    banks = sorted(int(k[1]) for k in img.chip if k[0] == 'c' and k[1].isdigit())
    P('315-5838 read-through: probes %s, chip answered on bank(s) %s' % (
        ' '.join('%s=%s' % (k[:2], 'yes' if k.replace('p', 'c') in img.chip else 'no') for k in probes), banks or 'none'))
    if not banks:
        P('no 315-5838 found (or no answer): image left as received'); txt = '\n'.join(L)
        open(os.path.join(img.outdir, 'chip_report.txt'), 'w').write(txt + '\n'); return txt
    allmap = {}
    tails = {}
    for n in banks:
        chip = img.chip['c%d-1' % n]
        if len(img.chip_have['c%d-1' % n]) < BANK // BLOCK:
            P('bank %d: chip dump incomplete (%d/%d records), skipped' % (n, len(img.chip_have['c%d-1' % n]), BANK // BLOCK)); continue
        off = n * BANK
        raw = bytes(img.cs0[off:off + BANK]) if n < 4 else bytes(img.cs1[off - 4 * BANK:off - 4 * BANK + BANK])
        rw = struct.unpack('>%dH' % (BANK // 2), raw); cw = struct.unpack('>%dH' % (BANK // 2), bytes(chip))
        m = {}
        for i in range(len(rw) - 8):
            d = m.setdefault(rw[i], {}); d[cw[i]] = d.get(cw[i], 0) + 1
        conflicts = 0
        for c, d in m.items():
            best = max(d, key=d.get); conflicts += sum(v for k, v in d.items() if k != best)
        if conflicts > len(rw) // 100 or len(set(cw[:4096])) <= 2:
            P('bank %d: chip output is not a decoded ROM stream (%d distinct ROM words, %d conflicting words) -> treated as no chip' % (n, len(m), conflicts)); continue
        for c, d in m.items():
            ad = allmap.setdefault(c, {})
            for k, v in d.items(): ad[k] = ad.get(k, 0) + v
        P('bank %d: %d distinct ROM words seen, %d conflicting words' % (n, len(m), conflicts))
        reads = {}
        for k in ('u', 't', 'v'):
            b = img.chip.get('%s%d-1' % (k, n))
            if b: reads[k] = struct.unpack('>8H', bytes(b[-16:]))
        reads['c'] = cw[-8:]
        tails[n] = reads
    if not tails:
        P('no bank produced a usable chip stream: image left as received'); txt = '\n'.join(L)
        open(os.path.join(img.outdir, 'chip_report.txt'), 'w').write(txt + '\n'); return txt
    table = {c: max(d, key=d.get) for c, d in allmap.items()}
    inv = {}
    for c, p in table.items(): inv.setdefault(p, []).append(c)
    P('mapping table: %d / 65536 values, %d chip outputs with a unique ROM word' % (len(table), sum(1 for v in inv.values() if len(v) == 1)))
    os.makedirs(os.path.join(img.outdir, 'chip'), exist_ok=True)
    tb = open(os.path.join(img.outdir, 'chip', 'table_rom_to_chip.bin'), 'wb')
    tb.write(b''.join(struct.pack('>H', table.get(c, 0xFFFF)) for c in range(65536))); tb.close()
    for n, reads in tails.items():
        vals = set(reads.values())
        P('bank %d tail reads: ' % n + '; '.join('%s=%s' % (k, ' '.join('%04x' % w for w in v)) for k, v in reads.items()))
        if len(vals) > 1: P('   WARNING: tail reads disagree, using the direct 16-byte seek')
        tail = reads.get('u') or reads.get('t') or reads.get('v') or reads['c']
        rec = []; ok = True
        for p in tail:
            c = inv.get(p, [])
            if len(c) == 1: rec.append(c[0])
            else: rec.append(None); ok = False; P('   chip word %04x: %s' % (p, 'never seen elsewhere, cannot invert' if not c else 'ambiguous'))
        off = n * BANK if n < 4 else (n - 4) * BANK
        img_ = img.cs0 if n < 4 else img.cs1
        old = struct.unpack('>8H', bytes(img_[off + BANK - 16:off + BANK]))
        P('   register window as read by the CPU: ' + ' '.join('%04x' % w for w in old))
        P('   recovered ROM words              : ' + ' '.join('----' if c is None else '%04x' % c for c in rec))
        if ok:
            img_[off + BANK - 16:off + BANK] = struct.pack('>8H', *rec); P('   -> patched into cs%d.bin' % (0 if n < 4 else 1))
    txt = '\n'.join(L)
    open(os.path.join(img.outdir, 'chip_report.txt'), 'w').write(txt + '\n')
    return txt

def recover_from_files(outdir):
    """--recover: redo the 315-5838 recovery from <out>/chip/*.bin and <out>/cs0.bin, cs1.bin"""
    img = Image(outdir)
    img.cs0[:] = (open(os.path.join(outdir, 'cs0.bin'), 'rb').read() + b'\xff' * CS0_SIZE)[:CS0_SIZE]
    img.cs1[:] = (open(os.path.join(outdir, 'cs1.bin'), 'rb').read() + b'\xff' * CS1_SIZE)[:CS1_SIZE]
    cd = os.path.join(outdir, 'chip')
    for fn in sorted(os.listdir(cd)) if os.path.isdir(cd) else []:
        if fn.endswith('.bin') and len(fn) == 8:
            b = open(os.path.join(cd, fn), 'rb').read()
            for a in range(0, len(b), BLOCK): img.put_chip(fn[:4], a, b[a:a + BLOCK])
    print(recover_5838(img)); img.save()

def fix_5838_tail(data):
    """Carts with the 315-5838 chip return the chip's registers instead of ROM for the last 16 bytes
    of each 8MB bank. If the bytes just before that window are a repeating 4-byte filler pattern,
    extend the pattern over the window. Returns (data, True) when a fix was applied."""
    W = 16; pat = data[-W-4:-W]
    if len(data) < 128 or data[-W-64:-W] != pat * 16: return data, False
    if data[-W:] == pat * (W // 4): return data, False
    return data[:-W] + pat * (W // 4), True

def split(outdir, layout, mame=None, fix5838=False):
    cs0 = open(os.path.join(outdir, 'cs0.bin'), 'rb').read()
    cs1 = open(os.path.join(outdir, 'cs1.bin'), 'rb').read()
    ok = True
    lay = layout_from_mame(mame, layout) if mame else LAYOUTS[layout]
    for name, cs, off, size, mode, want in lay:
        src = cs1 if cs else cs0
        raw = src[off:off+size*(2 if mode == 'b' else 1)]
        if mode == 'b':
            data = raw[1::2]          # 8-bit ROM appears on odd bytes (D7-D0)
        elif mode == 'w':
            data = swap16(raw)        # MAME ROM_LOAD16_WORD_SWAP file order
        else:
            data = raw                # ROM_LOAD: plain big-endian order
        note = ''
        if fix5838 and crc(data) != want:
            data, fixed = fix_5838_tail(data)
            if fixed: note = '  [last 16 bytes filled with surrounding pattern]'
        got = crc(data)
        st = 'OK ' if got == want else 'NG '
        ok &= (got == want)
        open(os.path.join(outdir, name), 'wb').write(data)
        print('%s %-18s cs%d +%07X %7dKB crc32 %08x (mame %08x)%s' % (st, name, cs, off, size // 1024, got, want, note))
    if ok:
        print('ALL MATCH')
    else:
        # show the cart header: a readable "SEGA ST-V" means the data is sane (likely another revision),
        # garbled letters mean a read error (dirty contacts / slow ROM)
        first = min(lay, key=lambda e: (e[1], e[2]))
        hdr = (cs1 if first[1] else cs0)[first[2]:first[2] + 48]
        txt = ''.join(chr(c) if 32 <= c < 127 else '.' for c in hdr)
        print('mismatch. cart header at cs%d+%07X: "%s"' % (first[1], first[2], txt))
        print('  readable "SEGA ST-V ..." -> data is sane, probably an undumped revision')
        print('  garbled letters          -> read error: clean the edge connector, retry, or try the safe firmware')

def report(outdir):
    """generic 4MB-chunk report for unknown carts"""
    for n in ('cs0.bin', 'cs1.bin'):
        d = open(os.path.join(outdir, n), 'rb').read()
        for o in range(0, len(d), 0x400000):
            c = d[o:o+0x400000]
            kind = 'empty(FF)' if c.count(0xff) == len(c) else ('empty(00)' if c.count(0) == len(c) else 'data')
            print('%s +%07X %s crc32(swapped) %08x' % (n, o, kind, crc(swap16(c))))

if __name__ == '__main__':
    ap = argparse.ArgumentParser()
    ap.add_argument('port', nargs='?', help='serial port of the RP2040-Zero (e.g. COM9)')
    ap.add_argument('-o', '--out', default='dump')
    ap.add_argument('--split', metavar='SET', help='split into MAME files and verify (built-in: %s)' % ', '.join(LAYOUTS))
    ap.add_argument('--mame', metavar='STV_CPP', help='take ROM names/CRCs for SET from this MAME stv.cpp (any set, e.g. pclub2)')
    ap.add_argument('--report', action='store_true', help='print 4MB-chunk report')
    ap.add_argument('--fix-5838', action='store_true', help='315-5838 carts without a chip dump: extend a filler pattern over the 16-byte register window at the end of a ROM')
    ap.add_argument('--recover', action='store_true', help='redo the 315-5838 recovery from <out>/chip/ (SA7 dumps)')
    a = ap.parse_args()
    if a.port: receive(a.port, a.out)
    if a.recover: recover_from_files(a.out)
    if a.split: split(a.out, a.split, a.mame, a.fix_5838)
    if a.report or (not a.port and not a.split and not a.recover): report(a.out)
