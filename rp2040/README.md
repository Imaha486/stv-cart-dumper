# RP2040-Zero ブリッジ

CN18 からの 2,000,000bps UART を USB CDC（仮想 COM ポート）へ素通しします。

## 書き込み（Arduino IDE 不要）

1. RP2040-Zero の **BOOT ボタンを押したまま** USB を PC に接続（または接続したまま BOOT を押しながら RESET）
2. `RPI-RP2` という USB ドライブが現れる
3. `stv_uart_bridge.uf2` をそのドライブにコピーする → 自動で再起動し、COM ポートとして認識される

LED（基板上の RGB LED）: 青 = 待機、緑 = データ受信中。

## 中身

- `stv_uart_bridge.uf2` … 書き込み用（pico-sdk 2.1.1 でビルド）
- `pico-sdk-src/` … UF2 のソース（bridge.c, CMakeLists.txt, ws2812.pio）。`PICO_SDK_PATH` を設定して `cmake` + `make`
- `rp2040_zero_bridge.ino` … Arduino IDE 派向けの同等スケッチ（Earle Philhower コア、ボード "Waveshare RP2040 Zero"）

受信は UART 割り込みで 64KB のリングバッファに溜め、USB 側へまとめて送るので、USB が一瞬詰まっても取りこぼしません。
