import struct, zlib, subprocess
subprocess.check_call(['bash','build_sa.sh'],stdout=subprocess.DEVNULL)
rom=bytearray(open('rom.bin','rb').read()); pay=bytearray(open('dump.bin','rb').read())
pay+=b'\0'*((-len(pay))%4)
cfg=pay.index(b'\x12\x34'); assert pay.count(b'\x12\x34')==1
PAY=0x1000; CNT=0x330
assert len(rom)<=PAY
rom[CNT:CNT+4]=struct.pack('>I',len(pay)//4)
def make(ticks,name):
    p=bytearray(pay); p[cfg:cfg+2]=struct.pack('>H',ticks)
    img=bytearray(b'\xff'*0x80000); img[:len(rom)]=rom; img[PAY:PAY+len(p)]=p
    sw=bytearray(len(img)); sw[0::2]=img[1::2]; sw[1::2]=img[0::2]
    open(name,'wb').write(sw); print(name,'crc32 %08x'%(zlib.crc32(sw)&0xffffffff),'payload',len(p))
make(38,'stv_dumper_sa7_fast_27c4002.bin')   # 10.6us per 2 bytes -> ~4.5 min
make(48,'stv_dumper_sa7_safe_27c4002.bin')   # 13.4us per 2 bytes -> ~5.5 min
