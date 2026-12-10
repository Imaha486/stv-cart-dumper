# RP2040-Zero ブリッジ

CN18 からの 2,000,000bps UART を USB CDC（仮想 COM ポート）へ素通しします。

## 書き込み（Arduino IDE 不要）

1. RP2040-Zero の **BOOT ボタンを押したまま** USB を PC に接続（または接続したまま BOOT を押しながら RESET）
2. `RPI-RP2` という USB ドライブが現れる
3. `stv_uart_bridge.uf2` をそのドライブにコピーする → 自動で再起動し、COM ポートとして認識される

LED（基板上の RGB LED）: 青 = 待機、緑 = データ受信中。

RP2350-Zero を使う場合（抵抗なしで直結できる）は `../rp2350/` を見てください。

## 中身

- `stv_uart_bridge.uf2` … RP2040-Zero 用（pico-sdk 2.1.1 でビルド）
- （RP2350-Zero 用の UF2 は `../rp2350/` にあります。ソースはこの `pico-sdk-src/` と共通）
- `pico-sdk-src/` … UF2 のソース（bridge.c, CMakeLists.txt, ws2812.pio）。`PICO_SDK_PATH` を設定して `cmake` + `make`
- `rp2040_zero_bridge.ino` … Arduino 版（参考）。USB 側の排出が遅く 170KB/s の転送では取りこぼすため、実運用は UF2 版を使うこと

受信は UART 割り込みで 64KB のリングバッファに溜め、USB 側へまとめて送るので、USB が一瞬詰まっても取りこぼしません。
