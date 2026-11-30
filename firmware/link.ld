OUTPUT_FORMAT("elf32-sh")
ENTRY(_start)
SECTIONS {
  . = 0x06080000;
  .text : { *(.start) *(.text*) *(.rodata*) }
  . = ALIGN(4);
  .cfg : { _cfg = .; *(.cfg) }
  .data : { *(.data*) }
  .bss  : { *(.bss*) *(COMMON) }
}
