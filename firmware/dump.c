/* ST-V cartridge dumper firmware (SA7) — standalone, replaces EPR-17740 (IC8).
 * Streams CS0 (32MB) + CS1 (16MB) over the 315-5649 RS-422 ch2 (CN18) at 2 Mbps 8N1, then, if the cart
 * carries a 315-5838 compression/decryption chip, reads the cart a second time THROUGH that chip.
 *
 * Normal dump:   'S''T''V''D' addr32 len32 data[len] sum32(16-bit word sum)        64KB blocks
 * Chip records:  'S''T''V''T' id[4]  addr32 len32 data[len] sum32                  see below
 * End of pass:   'S''T''V''E'  then ~4 s pause, and the whole thing repeats forever.
 *
 * 315-5838 (Decathlete, Name Club, some Print Club) hides the last 16 bytes of every 8MB bank behind its
 * registers (bank+0x7FFFF0: +0/+2 read position, +4 table select, +6 table data, +8 32-bit output).
 * Enabled with a 16-bit write of 2 to 0x04200000 (1 = back to ROM reads).  With a "pass-through" code
 * table (every 8-bit code = that byte) the chip outputs the ROM word stream with only its word cipher
 * applied, including the 16 bytes under the register window, which the PC side inverts.
 * Chip record ids: rb--/ra-- raw CPU view of each bank tail before/after,  pN-1 probe (64B @0x400000),
 *                  tN-1 / uN-1 / vN-1 tail reads (seek 0x7FFF00/0x7FFFF0/0x7FFFE0),  cN-1 whole 8MB bank.
 *                  N = bank 0..3 (CS0 0x02000000 + N*8MB), 4..5 (CS1 0x04000000 + (N-4)*8MB).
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

#define ENREG    0x24200000u      /* 315-5838 control: 2 = decoder output, 1 = ROM reads */
#define BANKSZ   0x800000u
#define NBANK    6

/* FRC @ phi/8 = 3.58MHz. pacing ticks per byte pair, patchable (see build_sa.py) */
volatile const u16 TICKS_PER_PAIR __attribute__((section(".cfg"))) = 0x1234;

static u16 frc(void){ u16 h=R8(FRC_H); u16 l=R8(FRC_L); return (u16)((h<<8)|l); }

static u16 next_t;
/* The 315-5649 sends two byte slots per TXD1 write: the TXD1 byte, then whatever is pending in TXD2.
   Writing TXD2 first and TXD1 second therefore transmits 2 bytes per trigger (~10us at 2Mbps). */
static void tx2(u8 hi, u8 lo){
    u16 now;
    for(;;){ now=frc(); if((short)(now-next_t)>=0) break; }
    /* Schedule from the ACTUAL send time: a TXD1 write while the previous frame is still shifting loses a
       byte and permanently swaps the two slots (seen on real hardware), so the gap must never shrink. */
    next_t = now + TICKS_PER_PAIR;
    R8(TXD2)=lo;
    R8(TXD1)=hi;
}
static void wait_ticks(u16 n){ u16 s=frc(); while((u16)(frc()-s) < n){} }
static void slow_banner(const char *m){ while(*m){ R8(TXD1)=*m; m++; wait_ticks(10700); } }
static void tx32(u32 v){ tx2(v>>24,v>>16); tx2(v>>8,v); }
static void delay_frames(u32 n){ while(n--){ u16 s=frc(); while((u16)(frc()-s) < 60000u){} } }

/* Some flash/mask ROMs are too slow for the first access after an address change (bit 3/2/0 of the low
   byte read as 1).  Reading again gives the settled value, so read until two consecutive reads agree. */
static u16 rd16(const volatile u16 *p){
    u16 a=*p, b=*p; int n=0;
    while(a!=b && n<2){ a=b; b=*p; n++; }
    return b;
}

/* ---------------- normal dump ---------------- */
static void send_block(u32 addr, u32 len){
    const volatile u16 *p=(const volatile u16*)addr;
    u32 sum=0, i;
    tx2('S','T'); tx2('V','D'); tx32(addr); tx32(len);
    for(i=0;i<len;i+=2){ u16 w=rd16(p++); sum+=w; tx2(w>>8,w); }
    tx32(sum);
}
static void dump_region(u32 base, u32 size, u16 color){
    u32 a; u16 c=color;
    for(a=0;a<size;a+=BLOCK){
        R16(VRAM0) = c; c+=16;                 /* progress: back colour drifts */
        send_block(base+a, BLOCK);
    }
}

/* ---------------- 315-5838 read-through ---------------- */
static u32 rec_sum;
static void rec_begin(const char *id, u32 addr, u32 len){
    tx2('S','T'); tx2('V','T'); tx2(id[0],id[1]); tx2(id[2],id[3]); tx32(addr); tx32(len); rec_sum=0;
}
static void rec_w16(u16 w){ rec_sum+=w; tx2(w>>8,w); }
static void rec_end(void){ tx32(rec_sum); }

static const u32 bank_base[NBANK]={0x22000000u,0x22800000u,0x23000000u,0x23800000u,0x24000000u,0x24800000u};
static u32 g_reg;
static u16 tbl_len[24], tbl_sym[128];
static char idbuf[5];
static const char *mkid(char a, int bank){ idbuf[0]=a; idbuf[1]=(char)('0'+bank); idbuf[2]='-'; idbuf[3]='1'; idbuf[4]=0; return idbuf; }

static void tables_passthru(void){
    int i;
    for(i=0;i<24;i+=2){ tbl_len[i]=0x0800; tbl_len[i+1]=0x0000; }   /* 12 x (code length 8, first symbol 0) */
    for(i=0;i<128;i++) tbl_sym[i]=(u16)(((i*2)<<8)|(i*2+1));         /* symbol n = byte n */
}
static void chip_tables(void){                  /* same order as the games' routine */
    int i;
    R16(g_reg+4)=0x0000;
    for(i=0;i<24;i++)  R16(g_reg+6)=tbl_len[i];
    R16(g_reg+4)=0x0080;
    for(i=0;i<128;i++) R16(g_reg+6)=tbl_sym[i];
}
static void chip_seek(u32 addr){                /* byte offset inside the 8MB bank */
    R16(g_reg+0)=(u16)((addr>>17)&0x3F);
    R16(g_reg+2)=(u16)((addr>>1)&0xFFFF);
}
static void chip_read_stream(u32 n){
    const volatile u32 *p=(const volatile u32*)(g_reg+8);
    u32 i;
    for(i=0;i<n;i+=4){ u32 v=*p; rec_w16(v>>16); rec_w16(v); }
}
static void raw_tails(const char *id){          /* CPU-side view of each bank tail (32 bytes) */
    int b; u32 i;
    rec_begin(id, 0, NBANK*32);
    for(b=0;b<NBANK;b++){
        const volatile u16 *p=(const volatile u16*)(bank_base[b]+BANKSZ-32);
        for(i=0;i<16;i++) rec_w16(rd16(p++));
    }
    rec_end();
}
/* probe: 64 bytes at bank pos 0x400000 through the chip.  No chip (or no registers in this bank) when every
   word is the same value, or when every 32-bit read equals what the CPU reads at bank+0x7FFFF8 without the chip
   (a chip-less cart simply returns the ROM there; a real chip returns decoded words that differ from it). */
static int probe_bank(int bank){
    const volatile u32 *p; u32 first, v, i, rawv; int differ=0, same_raw=1;
    g_reg=bank_base[bank]+BANKSZ-0x10;
    R16(ENREG)=1;                               /* ROM view of the register window */
    rawv=((u32)rd16((const volatile u16*)(g_reg+8))<<16) | rd16((const volatile u16*)(g_reg+10));
    R16(ENREG)=2;
    chip_tables();
    chip_seek(0x400000u);
    p=(const volatile u32*)(g_reg+8);
    rec_begin(mkid('p',bank), 0, 64);
    first=*p; rec_w16(first>>16); rec_w16(first);
    if((first>>16)!=(first&0xFFFF)) differ=1;
    if(first!=rawv) same_raw=0;
    for(i=4;i<64;i+=4){ v=*p; if(v!=first) differ=1; if(v!=rawv) same_raw=0; rec_w16(v>>16); rec_w16(v); }
    rec_end();
    return differ && !same_raw;
}
static void chip_dump_bank(int bank){
    u32 a; u16 c=0xFFE0;
    g_reg=bank_base[bank]+BANKSZ-0x10;
    chip_tables(); chip_seek(BANKSZ-0x100); rec_begin(mkid('t',bank),0,256); chip_read_stream(256); rec_end();
    chip_tables(); chip_seek(BANKSZ-0x10);  rec_begin(mkid('u',bank),0,16);  chip_read_stream(16);  rec_end();
    chip_tables(); chip_seek(BANKSZ-0x20);  rec_begin(mkid('v',bank),0,32);  chip_read_stream(32);  rec_end();
    chip_tables(); chip_seek(0);
    for(a=0;a<BANKSZ;a+=BLOCK){
        R16(VRAM0)=c; c-=16;
        rec_begin(mkid('c',bank), a, BLOCK);
        chip_read_stream(BLOCK);
        rec_end();
    }
}
static void chip_phase(void){
    int b;
    tables_passthru();
    raw_tails("rb--");
    R16(ENREG)=2;
    for(b=0;b<NBANK;b++){
        R16(VRAM0)=0x001F;
        if(probe_bank(b)) chip_dump_bank(b);
    }
    R16(ENREG)=1;
    raw_tails("ra--");
}

void entry(void){
    __asm__ volatile("mov #0xf0,r0\n\textu.b r0,r0\n\tldc r0,sr":::"r0");
    /* SCU A-bus setup exactly as EPR-17740 does */
    R32(ASR0)=0x1FF01FF0u; R32(ASR1)=0x1FF01FF0u; R32(AREF)=0x1Fu;
    /* VDP2 back screen for visual progress */
    R16(BKTAU)=0; R16(BKTAL)=0; R16(VRAM0)=0; R16(TVMD)=0x8000;
    /* what EPR-17740 does in its port setup (0x3308) */
    R8(0x2010007Du)=3; R8(0x2010007Fu)=0; R8(0x20100079u)=0x3F; R8(0x2010007Bu)=0x18;   /* SMPC DDR1/IOSEL/PDR1/PDR2 */
    R8(0x20400011u)=0x77;    /* 315-5649 PORT_DIRECTION */
    R8(0x20400007u)=0;       /* PORT-D */
    R8(TCR)=0;               /* FRT: phi/8 */
    R8(MODE)=0;
    next_t=frc();
    slow_banner("\r\n** ST-V CART DUMPER SA7 (standalone, CS0 32MB + CS1 16MB + 315-5838) **\r\n");
    for(;;){
        dump_region(CS0_BASE, CS0_SIZE, 0x0000);
        dump_region(CS1_BASE, CS1_SIZE, 0x8000);
        chip_phase();
        tx2('S','T'); tx2('V','E');
        R16(VRAM0)=0x7FFF;
        delay_frames(200);     /* ~4 s */
    }
}
