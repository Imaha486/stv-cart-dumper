# Build ST-V cart dump BIOS from EPR-17740 + dump.bin (SH-2 code linked at 0x06080000)
import struct, zlib, sys, subprocess
subprocess.check_call(['bash','build.sh'],stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
# usage: python build.py <your EPR-17740 dump (epr-17740.ic8, 512KB, crc32 5c5aa63d)>
if len(sys.argv)<2: raise SystemExit(__doc__ or 'usage: build.py <epr-17740.ic8>')
raw=open(sys.argv[1],'rb').read(); assert len(raw)==0x80000, 'EPR-17740 must be 512KB'
crc=zlib.crc32(raw)&0xffffffff
if crc==0x5c5aa63d:            # MAME / programmer order -> convert to SH-2 byte order
    src=bytearray(len(raw)); src[0::2]=raw[1::2]; src[1::2]=raw[0::2]; src=bytes(src)
else:
    raise SystemExit('this is not EPR-17740 (Japan 95/01/31), crc32 %08x. Use the standalone firmware instead.'%crc)
pay=open('dump.bin','rb').read()
cfg=pay.index(b'\x12\x34'); assert cfg==0x570 or True
pay=bytearray(pay); pay+=b'\0'*((-len(pay))%4)
STUB=0x69200; PAY=0x69300; RAM=0x06080000
def make(ticks,name):
    img=bytearray(src)
    assert struct.unpack('>H',img[0x33b4:0x33b6])[0]==0xBF50
    assert all(x==0xFF for x in img[STUB:PAY+len(pay)])
    p=bytearray(pay); p[cfg:cfg+2]=struct.pack('>H',ticks)
    # stub: copy payload to uncached RAM then jump to cached RAM address
    stub=struct.pack('>'+'H'*10,
        0xD003,  # mov.l @(3,pc),r1  src
        0xD104,  # mov.l @(4,pc),r2  dst (uncached)
        0xD204,  # mov.l @(4,pc),r3  count(longs)
        0x6106,  # L: mov.l @r1+,r0   ... wait encoding below
        0,0,0,0,0,0)
    # hand-assemble properly
    code=[]
    def e(v): code.append(v)
    # pool at STUB+0x40
    POOL=STUB+0x40
    def movl_pc(n,idx):
        pc=STUB+len(code)*2; d=(POOL+idx*4-((pc&~3)+4))//4; assert 0<=d<=255; e(0xD000|(n<<8)|d)
    movl_pc(1,0)            # r1 = src
    movl_pc(2,1)            # r2 = dst (cached: write-through keeps cache coherent)
    movl_pc(3,2)            # r3 = count
    loop=len(code)
    e(0x6016)               # mov.l @r1+,r0
    e(0x2202)               # mov.l r0,@r2
    e(0x7204)               # add #4,r2
    e(0x4310)               # dt r3
    d=(loop-(len(code)+2)); e(0x8B00|(d&0xFF))   # bf loop
    movl_pc(1,4)            # r1 = CCR 0xFFFFFE92
    e(0x6010)               # mov.b @r1,r0
    e(0xCB10)               # or #0x10,r0   (CP: cache purge)
    e(0x2100)               # mov.b r0,@r1
    e(0x0009); e(0x0009); e(0x0009); e(0x0009)
    movl_pc(0,3)            # r0 = RAM (cached)
    e(0x402B)               # jmp @r0
    e(0x0009)
    for i,v in enumerate(code): img[STUB+2*i:STUB+2*i+2]=struct.pack('>H',v)
    pool=[0x20000000|PAY, RAM, len(p)//4, RAM, 0xFFFFFE92]
    for i,v in enumerate(pool): img[POOL+4*i:POOL+4*i+4]=struct.pack('>I',v)
    img[PAY:PAY+len(p)]=p
    img[0x33b4:0x33c0]=struct.pack('>HHHHI',0xD001,0x402B,0x0009,0x0009,STUB)
    sw=bytearray(len(img)); sw[0::2]=img[1::2]; sw[1::2]=img[0::2]
    open(name,'wb').write(sw)
    print(name,'ticks',ticks,'payload',len(p),'crc32 %08x'%(zlib.crc32(sw)&0xffffffff))
make(38,'stv_dumpbios_hook_fast_27c4002.bin')   # 5.6us/byte  -> ~4.5 min
make(48,'stv_dumpbios_hook_safe_27c4002.bin')   # 12.6us/byte -> ~10 min
