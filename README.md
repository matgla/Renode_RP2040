# PIO benchmark history

Host time / virtual time of every commit on main, lower is better. Written by CI.

GitHub runners differ, compare the CPU before blaming a commit. The benchmark of a pull request measures both versions on one machine.

## hello_serial

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 0.049
    line [0.043, 0.033, 0.034, 0.042, 0.034, 0.044]
```

## pio_uart_tx

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 0.092
    line [0.084, 0.062, 0.063, 0.081, 0.066, 0.084]
```

## pio_blink

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 0.050
    line [0.043, 0.033, 0.032, 0.041, 0.033, 0.046]
```

## pio_squarewave

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 1.564
    line [1.422, 0.808, 0.904, 1.105, 0.930, 1.331]
```

## clock_1mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 1.657
    line [1.507, 1.100, 1.115, 1.415, 1.140, 1.480]
```

## clock_1mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 0.093
    line [0.084, 0.053, 0.051, 0.067, 0.056, 0.083]
```

## clock_30mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 3.882
    line [3.499, 2.425, 2.436, 2.971, 2.471, 3.530]
```

## clock_30mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 2.341
    line [2.128, 1.362, 1.301, 1.697, 1.377, 2.114]
```

## bus_30mhz_dma_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 5.703
    line [5.155, 3.660, 3.674, 4.598, 3.854, 5.185]
```

## bus_30mhz_dma_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45"]
    y-axis "x real time" 0 --> 2.768
    line [2.516, 1.606, 1.676, 2.039, 1.673, 2.503]
```

## Commits

| Date | Commit | CPU |
|---|---|---|
| 2026-12-31 | 92fbc45 | AMD EPYC 9V74 80-Core Processor |
| 2026-12-31 | 6340c77 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | 850d292 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | b4ff79d | AMD EPYC 9V45 96-Core Processor |
| 2026-12-30 | 786bcb1 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-30 | a3ff805 | AMD EPYC 9V74 80-Core Processor |
