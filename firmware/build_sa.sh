set -e
CF="-O2 -m4-nofpu -mb -fomit-frame-pointer -ffreestanding -fno-builtin -fno-pic -fno-asynchronous-unwind-tables -fno-stack-protector -fno-jump-tables -DSTANDALONE"
sh4-linux-gnu-gcc-13 -S $CF dump.c -o dump.s
sh-elf-as -big --isa=sh2 dump.s -o dump.o
sh-elf-as -big --isa=sh2 start_ram.S -o start_ram.o
sh-elf-ld -T link.ld start_ram.o dump.o -o dump.elf 2>/dev/null
sh-elf-objcopy -O binary -j .text -j .cfg -j .data dump.elf dump.bin
sh-elf-as -big --isa=sh2 rom.S -o rom.o
sh-elf-ld -T rom.ld rom.o -o rom.elf 2>/dev/null
sh-elf-objcopy -O binary rom.elf rom.bin
ls -l dump.bin rom.bin
