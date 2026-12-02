# ST-V Cart Dumper — セガ ST-V カートリッジ非破壊ダンパー

**BIOS ROM を 1 個差し替えて、RP2040-Zero を 3 本つなぐだけ。** ST-V（Titan Video）のカートリッジを、
はんだごてを使わず、ROM を剥がさず、マザーボードのシリアルポート (CN18) 経由で PC に吸い出します。

*Non-destructive Sega ST-V cartridge dumper: replace the BIOS EPROM (IC8) with this standalone
firmware, wire CN18 to an RP2040-Zero, and the whole cartridge (CS0 32MB + CS1 16MB) streams to your PC over the
board's 2 Mbaud serial port at about 170 KB/s (48 MB in ~5 minutes). Contains no Sega code. English summary at the bottom.*

## 実績

| カートリッジ | ROM BD | 結果 |
|---|---|---|
| ぷよぷよSUN (puyosun) | 837-11124 (マスクROM×8 + EPROM) | MAME 9/9 ファイル CRC 一致（SA2: 48MB を 289 秒、170KB/s、エラー 0） |
| プリント倶楽部2 '97 Winter (prc297wi) | 837-12765-12 (LH28F016 フラッシュ×11) | MAME 11/11 ファイル CRC 一致 |
| プリント倶楽部2 '98 Spring (prc298sp) | LH28F016 フラッシュ×8 | MAME 8/8 ファイル CRC 一致 |
| プリント倶楽部2 Vol.7 Spring (pclub27s) | LH28F016 フラッシュ×5 | MAME 5/5 ファイル CRC 一致（応答の遅いチップ。2 回読みで解決） |
| デカスリート (decathlto) | 315-5838 圧縮チップ搭載 | 6 枚中 5 枚一致（IC2/IC4 は `--fix-5838` で末尾 16 バイトの埋め草を延長して一致）。IC6 は末尾 16 バイトがチップに隠され実データのため補完不可 |

## 必要なもの

- ST-V マザーボード（BIOS IC8 がソケット実装のもの。大半はソケットです）
- ROM ライタ（XGecu T48 で確認。27C4002 を扱えるものなら可）と **27C4002 / 27C240 互換 4Mbit (256K×16) EPROM** 1 個（ST M27C4002 で動作確認）
- **RP2040-Zero**（Waveshare 互換品、数百円）
- 抵抗 **1kΩ と 2kΩ** 各 1 本（5V → 3.3V 分圧用）
- JST NH 6P コネクタまたはジャンパ線（CN18 用）、Python 3 + pyserial の入った PC

## 手順（5 分で読める版）

1. **自分の BIOS を保管する**：IC8 を抜き、ROM ライタで読んで保存（元に戻すときに使う）。
2. **ファームを焼く**：`firmware/prebuilt/stv_dumper_sa5_fast_27c4002.bin` をそのまま EPROM に焼く
   （バイトスワップ不要。ライタの読み出し順＝ファイルの順）。IC8 に差す。
3. **RP2040-Zero を用意**：BOOT ボタンを押しながら USB 接続 → 現れる `RPI-RP2` ドライブに
   `rp2040/stv_uart_bridge.uf2` をコピーするだけ（Arduino IDE 不要）。
   ※ 同梱の Arduino 版スケッチは 170KB/s に追いつけず取りこぼすので、必ず UF2 版を使ってください。
4. **配線**（下図）：
   ```
   CN18 pin1 (TX+) ──[1kΩ]──┬── RP2040-Zero GP1
                            └──[2kΩ]── GND
   CN18 pin3 (GND) ───────────── RP2040-Zero GND
   ```
   RP2040-Zero は PC に USB 接続（電源も USB から）。ST-V の電源は別。
   ブレッドボードを使う場合の差し込み位置は [docs/wiring_breadboard.png](docs/wiring_breadboard.png)、実際の接続例は [docs/photo_setup.jpg](docs/photo_setup.jpg) を参照。
5. **受信**：
   ```
   pip install pyserial
   python receiver/stv_receive.py COM9 -o mygame      # COM 番号は環境に合わせる
   ```
   「listening」が出たら ST-V の電源 ON。画面の背景色が赤→緑→（青）→刻々と変化すれば動作中。
   約 5 分で 768/768 ブロックになり自動終了、`mygame/cs0.bin` (32MB) と `cs1.bin` (16MB) ができます。
6. **MAME 形式に分割・照合**（MAME の `src/mame/sega/stv.cpp` を Raw 保存しておく）：
   ```
   python receiver/stv_receive.py --split puyosun -o mygame --mame stv.cpp
   ```
   セット名は stv.cpp の `ROM_START( xxx )` の名前。全部 OK なら `ALL MATCH`。
7. 終わったら BIOS を元に戻す。

詳しい解説・配線図・トラブルシュートは **[docs/index.html](docs/index.html)**（GitHub Pages で公開可）、
ハードの実測資料は [docs/hardware_notes_ja.md](docs/hardware_notes_ja.md)。

## リポジトリ構成

```
firmware/          スタンドアロン・ファームウェア SA1（セガのコードを含まない）
  rom.S            リセット〜初期化（マスター/スレーブ判定、キャッシュ、BSC、SCU、SMPC SYSRES）
  dump.c           ダンプ本体（RAM 上で実行。CS0/CS1 を 64KB ブロックで 2 バイト同時送信）
  start_ram.S / link.ld / rom.ld / build_sa.sh / build_sa.py   ビルド一式
  prebuilt/        焼くだけの .bin（fast = 10.6µs/2byte、safe = 13.4µs/2byte）
receiver/
  stv_receive.py   受信・検証・MAME 形式分割・CRC 照合
  romdiff.py       2 ファイルの差分範囲表示
rp2040/
  stv_uart_bridge.uf2      RP2040-Zero に USB ドライブ経由でコピーするだけのブリッジ（LED 青=待機/緑=受信中）
  pico-sdk-src/            その UF2 のソース（pico-sdk）
  rp2040_zero_bridge.ino   Arduino 版（低速。SA2 の速度には追いつかないため参考用）
legacy/epr17740-hook/      純正 EPR-17740 にフックする旧方式（自分の BIOS から生成。通常は不要）
docs/
  index.html       解説ページ（配線図・手順・技術メモ）
  hardware_notes_ja.md   カートエッジ信号表、カート内部回路、CN18、シリアル仕様などの実測記録
```

## ビルド（任意）

Debian/Ubuntu: `apt install binutils-sh-elf gcc-13-sh4-linux-gnu` → `cd firmware && python3 build_sa.py`。
C は sh4 用 gcc で `-mb -m4-nofpu` で生成し、`sh-elf-as --isa=sh2` で SH-2 命令のみであることを検証しています。

## プロトコル

2,000,000 bps 8N1（315-5649 内蔵 UART、CN18 は RS-422 差動出力の + 側を分圧して受信）。

```
'STVD' addr(4,BE) len(4,BE) data[len] sum32(16bit ワード和)   … 64KB ブロック
'STVE'                                                       … 1 周終了、約 4 秒後に先頭から繰り返し
```

受信側はチェックサム NG のブロックを捨て、次の周回で埋めます。途中で止めても同じコマンドで続きから埋まります。
`cs0.bin`/`cs1.bin` は SH-2 から見たバイト順（ビッグエンディアン）。MAME の 16bit ROM ファイルは 2 バイト入れ替え、
8bit ROM（ROM_LOAD16_BYTE）は奇数バイト側 — `--split` が自動で処理します。

## 既知の制限

- **315-5838 搭載カート**（デカスリート等）：各 8MB バンクの末尾 16 バイト (0x7FFFF0〜0x7FFFFF) がチップのレジスタに置き換わり、ROM 本来の値が読めません。
  その 16 バイトの手前が埋め草パターン（"SEGA" 繰り返し等）なら `--split ... --fix-5838` でパターンを延長でき、デカスリートの IC2/IC4 はこれで MAME と一致しました。実データが入っている IC6 は補完できません。
- 保護チップ (317-xxxx) 搭載カートは ROM 自体は読めますが、動作にはチップのエミュレーションが必要です。
- 速度は実測約 170KB/s（48MB で約 5 分）。UART 2,000,000 bps・8N1 の上限（200KB/s）にほぼ張り付いています。
- ST-V 以外（サターン本体）では動きません。カートエッジ信号表はサターン用変換基板の設計資料として docs に収録。

## 謝辞

MAME プロジェクト（stv.cpp / 315_5649.cpp の資料）。

## English summary

Burn `firmware/prebuilt/stv_dumper_sa5_fast_27c4002.bin` to a 27C4002-class EPROM and put it in the ST-V BIOS
socket (IC8, keep your original!). Wire CN18 pin1 → 1kΩ → RP2040-Zero GP1, GP1 → 2kΩ → GND, CN18 pin3 → GND;
copy `rp2040/stv_uart_bridge.uf2` to the RP2040-Zero (hold BOOT, plug USB, drop the file on `RPI-RP2`). Run `python receiver/stv_receive.py COMx -o out`, power on the ST-V;
~5 min later you have `cs0.bin` (A-bus 0x02000000-0x03FFFFFF) and `cs1.bin` (0x04000000-0x04FFFFFF).
`--split <mame set> --mame stv.cpp` splits into MAME files and checks CRC32. The firmware contains no Sega code:
it does its own cache/BSC/SCU/SMPC init (mirroring what the real BIOS does), parks the slave SH-2, copies itself
to work RAM and streams the cartridge through the 315-5649's RS-422 channel (2,000,000 baud, 8N1) at close to the line's 200 KB/s ceiling: every TXD1 write transmits
the TXD1 byte plus the pending TXD2 byte, so writing TXD2 then TXD1 sends 2 bytes per trigger (~190 KB/s). Verified: Puyo Puyo Sun (9/9), Print Club 2 '97 Winter (11/11), '98 Spring (8/8), Vol.7 Spring (5/5).
Carts with the 315-5838 compression chip return the chip's registers instead of ROM for the last 16 bytes of each 8MB bank; `--fix-5838` extends a surrounding filler pattern over that window where possible.
