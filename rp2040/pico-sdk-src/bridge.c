/* ST-V Cart Dumper : RP2040-Zero UART -> USB CDC bridge (pico-sdk build, no Arduino needed)
 * GP1 = UART0 RX @ 2,000,000 bps 8N1.  USB CDC passes bytes through unchanged.
 * 64KB ring buffer filled from the UART RX interrupt so nothing is lost while USB is busy.
 */
#include "pico/stdlib.h"
#include "pico/stdio_usb.h"
#include "pico/stdio/driver.h"
#include "hardware/uart.h"
#include "hardware/irq.h"
#include "hardware/pio.h"
#include "hardware/clocks.h"
#include "ws2812.pio.h"

#define UART_ID   uart0
#define BAUD      2000000
#define RX_PIN    1
#define TX_PIN    0
#define LED_PIN   16          /* RP2040-Zero WS2812 */
#define RING      (1u << 16)

static volatile uint8_t ring[RING];
static volatile uint32_t head = 0, tail = 0;

static void on_uart_rx(void) {
    while (uart_is_readable(UART_ID)) {
        uint8_t c = (uint8_t)uart_get_hw(UART_ID)->dr;
        uint32_t n = (head + 1) & (RING - 1);
        if (n != tail) { ring[head] = c; head = n; }   /* drop on overflow */
    }
}

static void led(uint8_t r, uint8_t g, uint8_t b) {
    pio_sm_put_blocking(pio0, 0, ((uint32_t)g << 24) | ((uint32_t)r << 16) | ((uint32_t)b << 8));
}

int main(void) {
    set_sys_clock_khz(125000, true);
    stdio_usb_init();
    stdio_set_translate_crlf(&stdio_usb, false);

    uint off = pio_add_program(pio0, &ws2812_program);
    ws2812_program_init(pio0, 0, off, LED_PIN, 800000, false);
    led(0, 0, 8);                                   /* blue: idle */

    uart_init(UART_ID, BAUD);
    gpio_set_function(TX_PIN, GPIO_FUNC_UART);
    gpio_set_function(RX_PIN, GPIO_FUNC_UART);
    uart_set_hw_flow(UART_ID, false, false);
    uart_set_format(UART_ID, 8, 1, UART_PARITY_NONE);
    uart_set_fifo_enabled(UART_ID, true);
    irq_set_exclusive_handler(UART0_IRQ, on_uart_rx);
    irq_set_enabled(UART0_IRQ, true);
    uart_set_irq_enables(UART_ID, true, false);

    static uint8_t out[2048];
    absolute_time_t last_rx = get_absolute_time();
    bool lit = false;
    for (;;) {
        uint32_t n = 0;
        while (tail != head && n < sizeof(out)) { out[n++] = ring[tail]; tail = (tail + 1) & (RING - 1); }
        if (n) {
            if (stdio_usb_connected()) stdio_usb.out_chars((const char *)out, (int)n);
            last_rx = get_absolute_time();
            if (!lit) { led(0, 16, 0); lit = true; }   /* green: receiving */
        } else {
            if (lit && absolute_time_diff_us(last_rx, get_absolute_time()) > 500000) { led(0, 0, 8); lit = false; }
            tight_loop_contents();
        }
    }
}
