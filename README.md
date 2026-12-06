# ST-V Cart Dumper — セガ ST-V カートリッジ非破壊ダンパー

**BIOS ROM を 1 個差し替えて、RP2040-Zero をつなぎ、Windows アプリのボタンを押すだけ。**
ST-V（Titan Video）のカートリッジを、はんだごてを使わず、ROM を剥がさず、マザーボードのシリアルポート (CN18) 経由で
PC に吸い出し、MAME 形式のファイルに分割して CRC まで照合します。

*Non-destructive Sega ST-V cartridge dumper: replace the BIOS EPROM (IC8) with this standalone firmware, wire CN18 to an
RP2040-Zero, press "Dump" in the Windows GUI, and the whole cartridge (CS0 32MB + CS1 16MB) streams to your PC over the
board's 2 Mbaud serial port at about 170 KB/s (48 MB in ~5 minutes), is identified against MAME's stv.cpp and split into
MAME ROM files. Contains no Sega code. English summary at the bottom.*

## 実績

| カートリッジ | ROM BD | 結果 |
|---|---|---|
| ぷよぷよSUN (puyosun) | 837-11124 (マスクROM×8 + EPROM) | MAME 9/9 ファイル CRC 一致（48MB を 289 秒、170KB/s、エラー 0） |
| プリント倶楽部2 '97 Winter (prc297wi) | 837-12765-12 (LH28F016 フラッシュ×11) | MAME 11/11 ファイル CRC 一致 |
| プリント倶楽部2 '98 Spring (prc298sp) | LH28F016 フラッシュ×8 | MAME 8/8 ファイル CRC 一致 |
| プリント倶楽部2 Vol.7 Spring (pclub27s) | LH28F016 フラッシュ×5 | MAME 5/5 ファイル CRC 一致 |
| デカスリート (decathlto) | 315-5838 圧縮チップ搭載 | 6 枚中 5 枚一致（末尾 16 バイト補完使用）。IC6 は 315-5838 に隠され補完不可 |

## 必要なもの

- ST-V マザーボード（BIOS IC8 がソケット実装のもの。大半はソケットです）
- ROM ライタ（XGecu T48 で確認。27C4002 を扱えるものなら可）と **27C4002 / 27C240 互換 4Mbit (256K×16) EPROM** 1 個（ST M27C4002 で動作確認）
- **RP2040-Zero**（Waveshare 互換品、数百円）と抵抗 **1kΩ・2kΩ** 各 1 本（5V → 3.3V 分圧用）
  — または **RP2350-Zero**（GPIO が 5V トレラントなので抵抗不要、CN18 に直結可）
- ジャンパ線 2 本（CN18 用。JST NH 6P のハウジングがあればなお良い）、ブレッドボード（あると楽）
- Windows PC（GUI 版は **.NET 8 Desktop Runtime** が必要。無ければ起動時に案内が出るのでインストール）

## 手順（GUI 版・推奨）

1. **自分の BIOS を保管する**：IC8 を抜き、ROM ライタで読んで保存（元に戻すときに使う）
2. **ファームを焼く**：`firmware/prebuilt/stv_dumper_sa5_fast_27c4002.bin` をそのまま EPROM に焼く（バイトスワップ不要）。IC8 に差す
3. **RP2040-Zero を用意**：BOOT ボタンを押しながら USB 接続 → 現れる `RPI-RP2` ドライブに `rp2040/stv_uart_bridge.uf2` をコピー
   （RP2350-Zero なら `stv_uart_bridge_rp2350.uf2`）
4. **配線**：
   ```
   RP2040-Zero:  CN18 pin1 (TX+) ──[1kΩ]──┬── GP1      CN18 pin3 (GND) ── GND
                                          └──[2kΩ]── GND
   RP2350-Zero:  CN18 pin1 (TX+) ── GP1（直結）          CN18 pin3 (GND) ── GND
   ```
   ブレッドボードでの差し込み位置は [docs/wiring_breadboard.png](docs/wiring_breadboard.png)、実際の接続例は [docs/photo_setup.jpg](docs/photo_setup.jpg)。
   RP2040/RP2350-Zero は PC に USB 接続（電源も USB から）。ST-V の電源は別。
5. **GUI を準備**：Release の zip を展開した `gui/` フォルダに、MAME の `stv.cpp` を置く
   （[GitHub の stv.cpp](https://github.com/mamedev/mame/blob/master/src/mame/sega/stv.cpp) を「Raw」で表示して `stv.cpp` の名前で保存）
6. **吸い出し**：`gui/StvDumperGUI.exe` を起動 → COM ポートを選んで「吸い出し開始」→ ST-V の電源 ON。
   約 5 分で完了し、自動で stv.cpp と照合してゲームを判別します（◎ = 全ファイル一致）
7. **書き出し**：「この名前で書き出し」→ `gui/out/<セット名>/` に MAME のファイル名で保存、同時に `<セット名>.zip` も作成。
   そのまま MAME や SSF に渡せます
8. 終わったら BIOS を元に戻す

GUI の詳しい使い方（判別結果の読み方、カスタム分割）は **[docs/gui.html](docs/gui.html)**、
ハードの準備・配線図・トラブルシュートは **[docs/index.html](docs/index.html)**（GitHub Pages で公開可）。

## 上級者向け：コマンドライン版（Python）

Windows 以外や自動化には `receiver/stv_receive.py`（Python 3 + pyserial）が使えます。GUI と同じプロトコル・同じ判定です。
```
pip install pyserial
python receiver/stv_receive.py COM9 -o mygame                        # 受信 → mygame/cs0.bin, cs1.bin
python receiver/stv_receive.py --split puyosun -o mygame --mame stv.cpp   # MAME 形式に分割・CRC 照合
```
セット名は stv.cpp の `ROM_START( xxx )` の名前。全部 OK なら `ALL MATCH`。セットが分からなければ `--split` なしで 4MB ごとの CRC 一覧。
315-5838 搭載カートは `--fix-5838` で末尾 16 バイトを補完。`cs0.bin`/`cs1.bin` は SH-2 のバイト順（ビッグエンディアン）で、
MAME の 16bit ROM は 2 バイト入れ替え、8bit ROM (ROM_LOAD16_BYTE) は奇数バイト側 — `--split` が自動で処理します。

## リポジトリ構成

```
gui/               Windows GUI 版（C# / .NET 8 / WinForms、NuGet 不要）
  StvDumperGUI.sln / StvDumperGUI/   ソース。Visual Studio 2026 で Release ビルド
  README_GUI.txt   GUI の説明（Release zip の gui/ にはビルド済み exe を同梱）
firmware/          スタンドアロン・ファームウェア SA5（セガのコードを含まない）
  rom.S            リセット〜初期化（マスター/スレーブ判定、キャッシュ、BSC、SCU、SMPC SYSRES）
  dump.c           ダンプ本体（RAM 上で実行。各ワード 2 回読み、2 バイト同時送信、64KB ブロック）
  start_ram.S / link.ld / rom.ld / build_sa.sh / build_sa.py   ビルド一式
  prebuilt/        焼くだけの .bin（fast = 10.6µs/2byte、safe = 13.4µs/2byte）
rp2040/
  stv_uart_bridge.uf2         RP2040-Zero 用ブリッジ（LED 青=待機/緑=受信中）
  stv_uart_bridge_rp2350.uf2  RP2350-Zero 用（抵抗なしで CN18 直結可）
  pico-sdk-src/               UF2 のソース（pico-sdk）
  rp2040_zero_bridge.ino      Arduino 版（低速。参考用）
receiver/
  stv_receive.py   コマンドライン版 受信・検証・MAME 形式分割・CRC 照合
  romdiff.py       2 ファイルの差分範囲表示
legacy/epr17740-hook/      純正 EPR-17740 にフックする旧方式（自分の BIOS から生成。通常は不要）
docs/
  index.html       解説ページ（ハード準備・配線図・トラブルシュート・技術メモ）
  gui.html         GUI 版の使い方
  hardware_notes_ja.md   カートエッジ信号表、カート内部回路、CN18、シリアル仕様などの実測記録
```

## ビルド（任意）

- ファームウェア：Debian/Ubuntu で `apt install binutils-sh-elf gcc-13-sh4-linux-gnu` → `cd firmware && python3 build_sa.py`。
  C は sh4 用 gcc で `-mb -m4-nofpu` で生成し、`sh-elf-as --isa=sh2` で SH-2 命令のみであることを検証しています
- GUI：`gui/StvDumperGUI.sln` を Visual Studio 2026 で開いて Release ビルド（.NET デスクトップ開発ワークロード）

## プロトコル

2,000,000 bps 8N1（315-5649 内蔵 UART、CN18 は RS-422 差動出力の + 側を受信）。
```
'STVD' addr(4,BE) len(4,BE) data[len] sum32(16bit ワード和)   … 64KB ブロック
'STVE'                                                       … 1 周終了、約 4 秒後に先頭から繰り返し
```
受信側はチェックサム NG のブロックを捨て、次の周回で埋めます。途中で止めても続きから埋まります。

## 既知の制限

- **315-5838 搭載カート**（デカスリート等）：各 8MB バンクの末尾 16 バイト (0x7FFFF0〜) がチップのレジスタに置き換わり、ROM 本来の値が読めません。
  手前が埋め草パターンなら補完できます（GUI のチェックボックス／`--fix-5838`）。実データが入っている ROM は補完できません
- 保護チップ (317-xxxx) 搭載カートは ROM 自体は読めますが、動作にはチップのエミュレーションが必要です
- 速度は実測約 170KB/s（48MB で約 5 分）。UART 2,000,000 bps・8N1 の上限（200KB/s）にほぼ張り付いています
- ST-V 以外（サターン本体）では動きません。カートエッジ信号表はサターン用変換基板の設計資料として docs に収録

## 謝辞

MAME プロジェクト（stv.cpp / 315_5649.cpp の資料）。

## English summary

Burn `firmware/prebuilt/stv_dumper_sa5_fast_27c4002.bin` to a 27C4002-class EPROM and put it in the ST-V BIOS socket
(IC8, keep your original!). Flash `rp2040/stv_uart_bridge.uf2` to an RP2040-Zero (hold BOOT, plug USB, drop the file on
`RPI-RP2`) and wire CN18 pin1 → 1kΩ → GP1, GP1 → 2kΩ → GND, CN18 pin3 → GND (an RP2350-Zero needs no resistors; use
`stv_uart_bridge_rp2350.uf2`). Put MAME's `stv.cpp` next to `gui/StvDumperGUI.exe`, pick the COM port, press Dump and power
on the ST-V: ~5 minutes later the 48 MB image is identified against every set in stv.cpp and written out as MAME ROM files
plus a zip. `receiver/stv_receive.py` does the same from the command line. The firmware contains no Sega code: it does its
own cache/BSC/SCU/SMPC init, parks the slave SH-2, copies itself to work RAM and streams the cartridge through the
315-5649's RS-422 channel (2,000,000 baud, 8N1) at close to the line's 200 KB/s ceiling by writing TXD2 then TXD1 so each
trigger sends two bytes. Verified: Puyo Puyo Sun (9/9), Print Club 2 '97 Winter (11/11), '98 Spring (8/8), Vol.7 Spring (5/5).
Carts with the 315-5838 compression chip return the chip's registers instead of ROM for the last 16 bytes of each 8MB bank.
