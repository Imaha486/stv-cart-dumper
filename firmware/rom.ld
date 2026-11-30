OUTPUT_FORMAT("elf32-sh")
ENTRY(_start)
SECTIONS {
  . = 0x20000000;
  .vect : { *(.vect) }
  . = 0x20000200;
  .text : { *(.text*) }
}
