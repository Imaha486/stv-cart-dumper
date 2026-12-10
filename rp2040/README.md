# RP2040-Zero ブリッジ

CN18 からの 2,000,000bps UART を USB CDC（仮想 COM ポート）へ素通しします。

## 書き込み（Arduino IDE 不要）

1. RP2040-Zero の **BOOT ボタンを押したまま** USB を PC に接続（または接続したまま BOOT を押しながら RESET）
2. `RPI-RP2` という USB ドライブが現れる
3. `stv_uart_bridge.uf2` をそのドライブにコピーする → 自動で再起動し、COM ポートとして認識される

LED（基板上の RGB LED）: 青 = 待機、緑 = データ受信中。

## RP2350-Zero 版（抵抗なしで直結できる）

RP2350 の GPIO は電源が入っていれば 5V トレラントなので、分圧抵抗を省いて CN18 pin1 → GP1 を直結できます。
`stv_uart_bridge_rp2350.uf2` を同じ手順（BOOT を押しながら USB 接続 → `RP2350` ドライブにコピー）で書き込みます。
配線は CN18 pin1 → GP1、CN18 pin3 → GND の 2 本だけ。**必ず RP2350-Zero の USB を先につないでから ST-V の電源を入れてください**
（5V 許容は RP2350 に電源が入っている間の保証です）。ピン配置・LED・COM ポートの見え方は RP2040-Zero 版と同じです。実機で動作確認済み（2026-12-10）。

## 中身

- `stv_uart_bridge.uf2` … RP2040-Zero 用（pico-sdk 2.1.1 でビルド）
- `stv_uart_bridge_rp2350.uf2` … RP2350-Zero 用（同ソース、`-DPICO_BOARD=waveshare_rp2350_zero -DPICO_PLATFORM=rp2350-arm-s`）
- `pico-sdk-src/` … UF2 のソース（bridge.c, CMakeLists.txt, ws2812.pio）。`PICO_SDK_PATH` を設定して `cmake` + `make`
- `rp2040_zero_bridge.ino` … Arduino 版（参考）。USB 側の排出が遅く 170KB/s の転送では取りこぼすため、実運用は UF2 版を使うこと

受信は UART 割り込みで 64KB のリングバッファに溜め、USB 側へまとめて送るので、USB が一瞬詰まっても取りこぼしません。
