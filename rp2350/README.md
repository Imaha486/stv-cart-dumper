# RP2350-Zero ブリッジ（抵抗なしで CN18 に直結できる）

CN18 からの 2,000,000bps UART を USB CDC（仮想 COM ポート）へ素通しします。
RP2350 の GPIO は電源が入っていれば 5V トレラントなので、RP2040-Zero 版で必要だった分圧抵抗（1kΩ・2kΩ）が要りません。

## 配線

- CN18 pin1 (TX+) → RP2350-Zero **GP1**（直結）
- CN18 pin3 (GND) → RP2350-Zero **GND**

**必ず RP2350-Zero の USB を先に PC につないでから ST-V の電源を入れてください**（5V 許容は RP2350 に電源が入っている間の保証です）。
終わるときは ST-V の電源を切ってから USB を抜きます。配線図と写真は `docs/wiring_rp2350.html`。

## 書き込み（Arduino IDE 不要）

1. RP2350-Zero の **BOOT ボタンを押したまま** USB を PC に接続
2. `RP2350` という USB ドライブが現れる
3. `stv_uart_bridge_rp2350.uf2` をそのドライブにコピーする → 自動で再起動し、COM ポートとして認識される

LED（基板上の RGB LED）: 青 = 待機、緑 = データ受信中。RP2040-Zero 用の `stv_uart_bridge.uf2` は RP2350 では動きません。

## 中身

- `stv_uart_bridge_rp2350.uf2` … RP2350-Zero 用。ソースは `../rp2040/pico-sdk-src/` と共通で、
  `cmake -DPICO_BOARD=waveshare_rp2350_zero -DPICO_PLATFORM=rp2350-arm-s` でビルド（pico-sdk 2.1.1）

実機で動作確認済み（2026-12-10）。
