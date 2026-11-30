#!/usr/bin/env python3
# romdiff.py A B  -> list differing byte ranges between two files (same size)
import sys
a = open(sys.argv[1], 'rb').read(); b = open(sys.argv[2], 'rb').read()
if len(a) != len(b): print('size differs: %d vs %d' % (len(a), len(b)))
n = min(len(a), len(b)); i = 0; total = 0; ranges = 0
while i < n:
    if a[i] != b[i]:
        j = i
        while j < n and a[j] != b[j]: j += 1
        print('diff %08X-%08X (%d bytes)  A=%s  B=%s' % (i, j - 1, j - i, a[i:min(j, i+16)].hex(' '), b[i:min(j, i+16)].hex(' ')))
        total += j - i; ranges += 1; i = j
    else:
        i += 1
print('%d ranges, %d bytes differ' % (ranges, total))
