# PIO benchmark history

Host time / virtual time of every commit on main, lower is better. Written by CI.

GitHub runners differ, compare the CPU before blaming a commit. The benchmark of a pull request measures both versions on one machine.

## hello_serial

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 0.209
    line [0.043, 0.033, 0.034, 0.042, 0.034, 0.044, 0.055, 0.043, 0.059, 0.031, 0.036, 0.185, 0.161, 0.158, 0.138, 0.146, 0.158, 0.148, 0.189, 0.153, 0.155, 0.190, 0.157, 0.118, 0.184, 0.113]
```

## pio_uart_tx

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 0.249
    line [0.084, 0.062, 0.063, 0.081, 0.066, 0.084, 0.099, 0.085, 0.114, 0.068, 0.074, 0.220, 0.178, 0.173, 0.164, 0.159, 0.176, 0.171, 0.225, 0.172, 0.171, 0.227, 0.180, 0.140, 0.219, 0.135]
```

## pio_blink

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 0.195
    line [0.043, 0.033, 0.032, 0.041, 0.033, 0.046, 0.057, 0.046, 0.060, 0.033, 0.034, 0.156, 0.160, 0.156, 0.138, 0.144, 0.158, 0.149, 0.166, 0.154, 0.156, 0.174, 0.147, 0.113, 0.177, 0.108]
```

## pio_squarewave

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 2.495
    line [1.422, 0.808, 0.904, 1.105, 0.930, 1.331, 1.201, 1.438, 1.852, 0.824, 1.045, 1.910, 1.294, 1.785, 1.565, 1.247, 1.078, 1.048, 2.055, 1.160, 1.147, 2.268, 1.900, 1.105, 2.048, 1.090]
```

## clock_1mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 8.133
    line [1.507, 1.100, 1.115, 1.415, 1.140, 1.480, 1.546, 1.464, 1.932, 1.211, 1.209, 7.003, 5.485, 6.656, 5.687, 5.169, 5.476, 5.329, 7.153, 5.471, 5.483, 7.394, 6.521, 4.337, 7.229, 4.164]
```

## clock_1mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 0.196
    line [0.084, 0.053, 0.051, 0.067, 0.056, 0.083, 0.072, 0.084, 0.105, 0.055, 0.055, 0.156, 0.113, 0.152, 0.126, 0.106, 0.107, 0.105, 0.171, 0.108, 0.109, 0.178, 0.156, 0.097, 0.174, 0.091]
```

## clock_30mhz_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 11.351
    line [3.499, 2.425, 2.436, 2.971, 2.471, 3.530, 3.282, 3.540, 4.517, 2.474, 2.590, 9.745, 7.419, 8.876, 7.902, 6.833, 7.123, 6.973, 10.180, 7.079, 7.229, 10.221, 9.069, 6.042, 10.319, 5.793]
```

## clock_30mhz_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 3.484
    line [2.128, 1.362, 1.301, 1.697, 1.377, 2.114, 1.745, 2.112, 2.740, 1.296, 1.315, 2.763, 1.779, 2.489, 2.175, 1.714, 1.666, 1.627, 2.988, 1.733, 1.734, 3.167, 2.804, 1.636, 3.157, 1.521]
```

## bus_30mhz_dma_q1us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 13.551
    line [5.155, 3.660, 3.674, 4.598, 3.854, 5.185, 4.916, 5.226, 6.153, 3.437, 3.477, 11.680, 8.863, 10.120, 9.358, 8.202, 8.690, 8.421, 12.130, 8.738, 8.867, 12.319, 10.118, 7.250, 12.281, 6.891]
```

## bus_30mhz_dma_q100us

```mermaid
xychart-beta
    x-axis ["a3ff805", "786bcb1", "b4ff79d", "850d292", "6340c77", "92fbc45", "6d56e9d", "c96936c", "0e2ce51", "5846126", "18d5cef", "9538130", "1f27706", "59afb3e", "239b58b", "f9ca4d1", "e005df9", "ad0c8b0", "c1c8bbf", "a7127f8", "b00d148", "f5b1bad", "f9e8648", "e8e55e9", "fad37e0", "9a8fb80"]
    y-axis "x real time" 0 --> 4.166
    line [2.516, 1.606, 1.676, 2.039, 1.673, 2.503, 2.078, 2.508, 3.242, 1.613, 1.702, 3.356, 2.100, 2.906, 2.537, 1.953, 1.970, 1.937, 3.587, 2.140, 2.181, 3.787, 3.222, 1.912, 3.777, 1.883]
```

## Commits

| Date | Commit | CPU |
|---|---|---|
| 2027-01-02 | 9a8fb80 | AMD EPYC 9V45 96-Core Processor |
| 2027-01-02 | fad37e0 | AMD EPYC 7763 64-Core Processor |
| 2027-01-02 | e8e55e9 | AMD EPYC 9V45 96-Core Processor |
| 2027-01-02 | f9e8648 | AMD EPYC 9V74 80-Core Processor |
| 2027-01-02 | f5b1bad | AMD EPYC 7763 64-Core Processor |
| 2027-01-02 | b00d148 | Intel(R) Xeon(R) 6975P-C |
| 2027-01-02 | a7127f8 | Intel(R) Xeon(R) 6975P-C |
| 2027-01-02 | c1c8bbf | AMD EPYC 7763 64-Core Processor |
| 2027-01-01 | ad0c8b0 | Intel(R) Xeon(R) 6975P-C |
| 2027-01-01 | e005df9 | Intel(R) Xeon(R) 6975P-C |
| 2027-01-01 | f9ca4d1 | Intel(R) Xeon(R) 6973P-C |
| 2027-01-01 | 239b58b | AMD EPYC 9V74 80-Core Processor |
| 2027-01-01 | 59afb3e | AMD EPYC 9V74 80-Core Processor |
| 2026-12-31 | 1f27706 | INTEL(R) XEON(R) PLATINUM 8573C |
| 2026-12-31 | 9538130 | AMD EPYC 7763 64-Core Processor |
| 2026-12-31 | 18d5cef | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | 5846126 | AMD EPYC 9V45 96-Core Processor |
| 2026-12-31 | 0e2ce51 | AMD EPYC 7763 64-Core Processor |
| 2026-12-31 | c96936c | AMD EPYC 9V74 80-Core Processor |
| 2026-12-31 | 6d56e9d | INTEL(R) XEON(R) PLATINUM 8573C |
