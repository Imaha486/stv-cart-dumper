// RP2040-Zero : ST-V CN18 (2,000,000bps 8N1) -> USB CDC bridge
// Board package: "Raspberry Pi Pico/RP2040" by Earle Philhower, board "Waveshare RP2040 Zero"
// Wiring: CN18 pin1 -> 1k -> GP1 ; GP1 -> 2k -> GND ; CN18 pin3/4 GND -> Zero GND
void setup() {
  Serial.begin(115200);              // USB CDC (baud value is ignored by USB)
  Serial1.setRX(1);
  Serial1.setTX(0);
  Serial1.setFIFOSize(16384);
  Serial1.begin(2000000);
}
void loop() {
  static uint8_t buf[1024];
  int n = 0;
  while (Serial1.available() && n < (int)sizeof(buf)) buf[n++] = Serial1.read();
  if (n) Serial.write(buf, n);
}
