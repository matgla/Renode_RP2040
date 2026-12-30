# PIO benchmark history

Host time / virtual time of every commit on main, lower is better. Written by CI.

GitHub runners differ, compare the CPU before blaming a commit. The benchmark of a pull request measures both versions on one machine.

## hello_serial

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 0.047
    line [0.043, 0.033]
```

## pio_uart_tx

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 0.092
    line [0.084, 0.062]
```

## pio_blink

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 0.048
    line [0.043, 0.033]
```

## pio_squarewave

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 1.564
    line [1.422, 0.808]
```

## clock_1mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 1.657
    line [1.507, 1.100]
```

## clock_1mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 0.093
    line [0.084, 0.053]
```

## clock_30mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 3.848
    line [3.499, 2.425]
```

## clock_30mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 2.341
    line [2.128, 1.362]
```

## bus_30mhz_dma_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 5.670
    line [5.155, 3.660]
```

## bus_30mhz_dma_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1"]
    y-axis "x real time" 0 --> 2.768
    line [2.516, 1.606]
```

## Commits

| Date | Commit | CPU |
|---|---|---|
| 2026-12-30 | 786bcb1 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-30 | a3ff805 | AMD EPYC 9V74 80-Core Processor |
