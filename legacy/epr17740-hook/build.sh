set -e
CF="-O2 -m4-nofpu -mb -fomit-frame-pointer -ffreestanding -fno-builtin -fno-pic -fno-asynchronous-unwind-tables -fno-stack-protector -fno-jump-tables"
sh4-linux-gnu-gcc-13 -S $CF dump.c -o dump.s
sh-elf-as -big --isa=sh2 dump.s -o dump.o
sh-elf-as -big --isa=sh2 start.S -o start.o
sh-elf-ld -T link.ld start.o dump.o -o dump.elf
sh-elf-objcopy -O binary -j .text -j .cfg -j .data dump.elf dump.bin
sh-elf-nm dump.elf | grep -E " (T|D|R|B) " | sort
ls -l dump.bin
