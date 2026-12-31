# PIO benchmark history

Host time / virtual time of every commit on main, lower is better. Written by CI.

GitHub runners differ, compare the CPU before blaming a commit. The benchmark of a pull request measures both versions on one machine.

## hello_serial

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 0.047
    line [0.043, 0.033, 0.034, 0.042, 0.034]
```

## pio_uart_tx

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 0.092
    line [0.084, 0.062, 0.063, 0.081, 0.066]
```

## pio_blink

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 0.048
    line [0.043, 0.033, 0.032, 0.041, 0.033]
```

## pio_squarewave

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 1.564
    line [1.422, 0.808, 0.904, 1.105, 0.930]
```

## clock_1mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 1.657
    line [1.507, 1.100, 1.115, 1.415, 1.140]
```

## clock_1mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 0.093
    line [0.084, 0.053, 0.051, 0.067, 0.056]
```

## clock_30mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 3.848
    line [3.499, 2.425, 2.436, 2.971, 2.471]
```

## clock_30mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 2.341
    line [2.128, 1.362, 1.301, 1.697, 1.377]
```

## bus_30mhz_dma_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 5.670
    line [5.155, 3.660, 3.674, 4.598, 3.854]
```

## bus_30mhz_dma_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77"]
    y-axis "x real time" 0 --> 2.768
    line [2.516, 1.606, 1.676, 2.039, 1.673]
```

## Commits

| Date | Commit | CPU |
|---|---|---|
| 2026-12-31 | 6340c77 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | 850d292 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | b4ff79d | AMD EPYC 9V45 96-Core Processor |
| 2026-12-30 | 786bcb1 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-30 | a3ff805 | AMD EPYC 9V74 80-Core Processor |
