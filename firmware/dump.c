/* ST-V cartridge dumper — hooked into EPR-17740 after I/O init.
 * Streams CS0 (32MB) + CS1 (16MB) over the 315-5649 RS-422 ch2 (CN18) at 2 Mbps 8N1.
 * Block format (big-endian): 'S''T''V''D' addr32 len32 data[len] sum32(16-bit word sum)
 * End marker: 'S''T''V''E' then pause and repeat forever.
 */
typedef unsigned char  u8;
typedef unsigned short u16;
typedef unsigned int   u32;
#define R8(a)  (*(volatile u8 *)(a))
#define R16(a) (*(volatile u16*)(a))
#define R32(a) (*(volatile u32*)(a))

#define TXD2   0x20400015u
#define TXD1   0x20400013u
#define MODE   0x2040001Du
#define FLAG   0x2040001Bu
#define ASR0   0x25FE00B0u
#define ASR1   0x25FE00B4u
#define AREF   0x25FE00B8u
#define FRC_H  0xFFFFFE12u
#define FRC_L  0xFFFFFE13u
#define TCR    0xFFFFFE16u
#define TVMD   0x25F80000u
#define BKTAU  0x25F800ACu
#define BKTAL  0x25F800AEu
#define VRAM0  0x25E00000u

#define CS0_BASE 0x22000000u
#define CS0_SIZE 0x02000000u
#define CS1_BASE 0x24000000u
#define CS1_SIZE 0x01000000u
#define BLOCK    0x10000u
/* FRC @ phi/8 = 3.58MHz. pacing ticks per byte, patchable (see build.py) */
volatile const u16 TICKS_PER_BYTE __attribute__((section(".cfg"))) = 0x1234;

static u16 frc(void){ u16 h=R8(FRC_H); u16 l=R8(FRC_L); return (u16)((h<<8)|l); }

static u16 next_t;
static void tx(u8 b){
    u16 s;
    for(;;){ u16 now=frc(); if((short)(now-next_t)>=0) break; }
    next_t += TICKS_PER_BYTE;
    /* TXD1 is the transmit trigger on real HW (TXD2 only goes out together with a TXD1 write).
       BIOS-style: wait while TX1 buffer full (FLAG bit0), with ~20us timeout */
    s=frc(); while((R8(FLAG)&1) && (u16)(frc()-s) < 72u){}
    R8(TXD1)=b;
}
static void wait_ticks(u16 n){ u16 s=frc(); while((u16)(frc()-s) < n){} }
static void slow_banner(const char *m, int ch){   /* ch:1=TXD1 2=TXD2 3=both, 3ms/char */
    while(*m){ if(ch&2) R8(TXD2)=*m; if(ch&1) R8(TXD1)=*m; m++; wait_ticks(10700); }
}
static void tx32(u32 v){ tx(v>>24); tx(v>>16); tx(v>>8); tx(v); }

static void delay_frames(u32 n){ /* crude delay: n * 65536 FRC ticks (~18ms) */
    while(n--){ u16 s=frc(); while((u16)(frc()-s) < 60000u){} }
}

static void send_block(u32 addr, u32 len){
    const volatile u16 *p=(const volatile u16*)addr;
    u32 sum=0, i;
    tx('S'); tx('T'); tx('V'); tx('D'); tx32(addr); tx32(len);
    for(i=0;i<len;i+=2){ u16 w=*p++; sum+=w; tx(w>>8); tx(w); }
    tx32(sum);
}

static void dump_region(u32 base, u32 size, u16 color){
    u32 a; u16 c=color;
    for(a=0;a<size;a+=BLOCK){
        R16(VRAM0) = c; c+=16;                 /* progress: back colour drifts */
        send_block(base+a, BLOCK);
    }
}

void entry(void){
    __asm__ volatile("mov #0xf0,r0\n\textu.b r0,r0\n\tldc r0,sr":::"r0");
    /* SCU A-bus setup exactly as EPR-17740 does */
    R32(ASR0)=0x1FF01FF0u; R32(ASR1)=0x1FF01FF0u; R32(AREF)=0x1Fu;
    /* VDP2 back screen for visual progress */
    R16(BKTAU)=0; R16(BKTAL)=0; R16(VRAM0)=0; R16(TVMD)=0x8000;
#ifdef STANDALONE
    /* what EPR-17740 does in its port setup (0x3308) before we hooked it */
    R8(0x2010007Du)=3; R8(0x2010007Fu)=0; R8(0x20100079u)=0x3F; R8(0x2010007Bu)=0x18;   /* SMPC DDR1/IOSEL/PDR1/PDR2 */
    R8(0x20400011u)=0x77;    /* 315-5649 PORT_DIRECTION */
    R8(0x20400007u)=0;       /* PORT-D */
#endif
    /* FRT: phi/8 */
    R8(TCR)=0;
    R8(MODE)=0;
    next_t=frc();
    #ifdef STANDALONE
    slow_banner("\r\n** ST-V CART DUMPER SA1 (standalone, CS0 32MB + CS1 16MB) **\r\n",1);
#else
    slow_banner("\r\n** ST-V CART DUMPER v1 (CS0 32MB + CS1 16MB) **\r\n",1);
#endif
    for(;;){
        dump_region(CS0_BASE, CS0_SIZE, 0x0000);
        dump_region(CS1_BASE, CS1_SIZE, 0x8000);
        tx('S'); tx('T'); tx('V'); tx('E');
        R16(VRAM0)=0x7FFF;
        delay_frames(200);     /* ~4 s */
    }
}
