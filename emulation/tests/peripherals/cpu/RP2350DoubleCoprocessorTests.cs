/**
 * RP2350DoubleCoprocessorTests.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Globalization;
using System.Linq;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.Cpu
{
    public class RP2350DoubleCoprocessorTests
    {
        // Measured on RP2350 with tests/hardware/dcp_questions: the state before the instruction, the words written or read,
        // the state after it
        [Theory]
        [InlineData("INIT", "Execute", 0x0, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "00000000 00000000 00000000 00000000 00000000 00000000")]
        [InlineData("ADD0", "Execute", 0x10, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 004ffe36 40001d11")]
        [InlineData("ADD0", "Execute", 0x10, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff80 400002ff 00000000 40000300 00403fff 80003fff")]
        [InlineData("ADD0", "Execute", 0x10, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000380 cdf1ffff fe000000 437c7fff 00407ffe 80003fff")]
        [InlineData("ADD1", "Execute", 0x110, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "541e8600 7b8eb654 4d1f5fa1 7b8eb654 00485d11 40001d11")]
        [InlineData("ADD1", "Execute", 0x110, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff80 400002ff 00000000 40000300 004fffff 80003fff")]
        [InlineData("ADD1", "Execute", 0x110, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "ffffff80 0fffffff fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("SUB1", "Execute", 0x111, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "46203900 7b8eb654 4d1f5fa1 7b8eb654 00485d11 40001d11")]
        [InlineData("SUB1", "Execute", 0x111, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "00000080 40000300 00000000 40000300 004fffff 80003fff")]
        [InlineData("SUB1", "Execute", 0x111, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "fc000080 76f8ffff fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("SQR0", "Execute", 0x210, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "529d6d00 1bfc9b48 4d1f5fa1 7b8eb654 00487f1c 40001d11")]
        [InlineData("SQR0", "Execute", 0x210, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff80 400002ff 00000000 40000300 004fc001 80003fff")]
        [InlineData("SQR0", "Execute", 0x210, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f0000700 9be3ffff fe000000 437c7fff 00408000 80003fff")]
        [InlineData("NORM", "Execute", 0x820, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "94eb6e80 dfe4da42 4d1f5fa1 7b8eb654 00487e33 40001d11")]
        [InlineData("NORM", "Execute", 0x820, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff00 800005ff 00000000 40000300 004fffff 80003fff")]
        [InlineData("NORM", "Execute", 0x820, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000380 cdf1ffff fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("NRDF", "Execute", 0x821, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "94eb6e00 dfe4dac2 4d1f5fa1 7b8eb654 00487e33 40001d11")]
        [InlineData("NRDF", "Execute", 0x821, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff00 8000067f 00000000 40000300 004fffff 80003fff")]
        [InlineData("NRDF", "Execute", 0x821, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000380 cdf2007f fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("NRDD", "Execute", 0x801, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "94eb7280 dfe4da42 4d1f5fa1 7b8eb654 00487e33 40001d11")]
        [InlineData("NRDD", "Execute", 0x801, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "00000300 80000600 00000000 40000300 004fffff 80003fff")]
        [InlineData("NRDD", "Execute", 0x801, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000700 cdf1ffff fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("NTDC", "Execute", 0x802, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "94eb6e80 dfe4da42 4d1f5fa1 7b8eb654 00487e00 40001d11")]
        [InlineData("NTDC", "Execute", 0x802, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "ffffff00 800005ff 00000000 40000300 004fffcc 80003fff")]
        [InlineData("NTDC", "Execute", 0x802, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000380 cdf1ffff fe000000 437c7fff 0040bfcc 80003fff")]
        [InlineData("NRDC", "Execute", 0x803, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "", "94eb7280 dfe4da42 4d1f5fa1 7b8eb654 00487e00 40001d11")]
        [InlineData("NRDC", "Execute", 0x803, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "", "00000300 80000600 00000000 40000300 004fffcc 80003fff")]
        [InlineData("NRDC", "Execute", 0x803, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "", "f8000700 cdf1ffff fe000000 437c7fff 0040bfcc 80003fff")]
        [InlineData("WXMD", "Write", 0x0, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00487e36 40001d11")]
        [InlineData("WXMD", "Write", 0x0, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fffff 80003fff")]
        [InlineData("WXMD", "Write", 0x0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("WYMD", "Write", 0x1, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "294eb6ed 0dfe4da4 7f0360ac 71cbcdc7 00487e36 40001d11")]
        [InlineData("WYMD", "Write", 0x1, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "ffffff80 400002ff 00000000 e5da7fff 004fffff 80003fff")]
        [InlineData("WYMD", "Write", 0x1, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "f8000380 cdf1ffff 7f800001 00800000 0040bffe 80003fff")]
        [InlineData("WEFD", "Write", 0x2, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 700360ac 70000dc7")]
        [InlineData("WEFD", "Write", 0x2, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "ffffff80 400002ff 00000000 40000300 00000000 e0003fff")]
        [InlineData("WEFD", "Write", 0x2, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "f8000380 cdf1ffff fe000000 437c7fff 70000001 00000000")]
        [InlineData("WXUP", "Write", 0x10, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "0d82b000 6f371dfc 4d1f5fa1 7b8eb654 0048431c 40001d11")]
        [InlineData("WXUP", "Write", 0x10, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 69fffc00 00000000 40000300 804fc25d 80003fff")]
        [InlineData("WXUP", "Write", 0x10, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000400 400001fe fe000000 437c7fff 0040bc08 80003fff")]
        [InlineData("WYUP", "Write", 0x11, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "294eb6ed 0dfe4da4 0d82b000 6f371dfc 00487e36 0000031c")]
        [InlineData("WYUP", "Write", 0x11, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "ffffff80 400002ff 00000000 69fffc00 004fffff 8000025d")]
        [InlineData("WYUP", "Write", 0x11, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "f8000380 cdf1ffff 00000400 400001fe 0040bffe 00003c08")]
        [InlineData("WXYU", "Write", 0x12, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "00000000 41b05600 00000000 65e6e380 0048407e 00000063")]
        [InlineData("WXYU", "Write", 0x12, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 00000000 00000000 6d3fff80 404ff800 8000004b")]
        [InlineData("WXYU", "Write", 0x12, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000000 40000080 00000000 40000000 1040807f 00003f81")]
        [InlineData("WXMS", "Write", 0x20, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ad 71cbcdc7 4d1f5fa1 7b8eb654 00487e36 40001d11")]
        [InlineData("WXMS", "Write", 0x20, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000001 e5da7fff 00000000 40000300 004fffff 80003fff")]
        [InlineData("WXMS", "Write", 0x20, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("WXMO", "Write", 0x30, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ad 71cbcdc7 4d1f5fa1 7b8eb654 00485b4a 40001d11")]
        [InlineData("WXMO", "Write", 0x30, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fc001 80003fff")]
        [InlineData("WXMO", "Write", 0x30, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 00408000 80003fff")]
        [InlineData("WXDD", "Write", 0x40, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00486129 40001d11")]
        [InlineData("WXDD", "Write", 0x40, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fc004 80003fff")]
        [InlineData("WXDD", "Write", 0x40, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 00408003 80003fff")]
        [InlineData("WXDQ", "Write", 0x50, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00487e36 40001d11")]
        [InlineData("WXDQ", "Write", 0x50, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fffff 80003fff")]
        [InlineData("WXDQ", "Write", 0x50, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("WXUC", "Write", 0x60, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "0d82b000 400005fc 00000000 40000400 00484033 00000033")]
        [InlineData("WXUC", "Write", 0x60, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 40000400 00000000 40000400 004fc033 00000033")]
        [InlineData("WXUC", "Write", 0x60, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000400 400005fe 00000000 40000400 00408033 00000033")]
        [InlineData("WXIC", "Write", 0x70, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "0d82b000 400005fc 00000000 40000400 00484033 00000033")]
        [InlineData("WXIC", "Write", 0x70, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 40000400 00000000 40000400 004fc033 00000033")]
        [InlineData("WXIC", "Write", 0x70, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000400 400005fe 00000000 40000400 00408033 00000033")]
        [InlineData("WXDC", "Write", 0x80, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "0d82b000 6f371dfc 00000000 40000400 0048431c 00000033")]
        [InlineData("WXDC", "Write", 0x80, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 69fffc00 00000000 40000400 804fc25d 00000033")]
        [InlineData("WXDC", "Write", 0x80, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000400 400001fe 00000000 40000400 0040bc08 00000033")]
        [InlineData("WXFC", "Write", 0x92, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "00000000 41b05600 00000000 40000400 0048407e 00000033")]
        [InlineData("WXFC", "Write", 0x92, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 00000000 00000000 40000400 404ff800 00000033")]
        [InlineData("WXFC", "Write", 0x92, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "00000000 40000080 00000000 40000400 1040807f 00000033")]
        [InlineData("WXFM", "Write", 0xa0, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00485b4a 40001d11")]
        [InlineData("WXFM", "Write", 0xa0, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fc001 80003fff")]
        [InlineData("WXFM", "Write", 0xa0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 00408000 80003fff")]
        [InlineData("WXFD", "Write", 0xb0, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00486125 40001d11")]
        [InlineData("WXFD", "Write", 0xb0, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004fc000 80003fff")]
        [InlineData("WXFD", "Write", 0xb0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 0040bfff 80003fff")]
        [InlineData("WXFQ", "Write", 0xc0, "294eb6ed 0dfe4da4 4d1f5fa1 7b8eb654 00487e36 40001d11 7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7", "7f0360ac 71cbcdc7 4d1f5fa1 7b8eb654 00487e35 40001d11")]
        [InlineData("WXFQ", "Write", 0xc0, "ffffff80 400002ff 00000000 40000300 004fffff 80003fff 00000000 e5da7fff", "00000000 e5da7fff", "00000000 e5da7fff 00000000 40000300 004ffffe 80003fff")]
        [InlineData("WXFQ", "Write", 0xc0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7f800001 00800000", "7f800001 00800000 fe000000 437c7fff 0040bffd 80003fff")]
        [InlineData("RXVD", "Read", 0x0, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "40000004", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RXVD", "Read", 0x0, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "20000004", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RXVD", "Read", 0x0, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "80000004", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RXVD", "Read", 0x0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "00000004", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RCMP", "Read", 0x1, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "10000000", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RCMP", "Read", 0x1, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "a0000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RCMP", "Read", 0x1, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "a0000000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RCMP", "Read", 0x1, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "a0000000", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFA", "Read", 0x20, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7fc7d4aa", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFA", "Read", 0x20, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "ffc00000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFA", "Read", 0x20, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "ff800000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFA", "Read", 0x20, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "bf4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFS", "Read", 0x21, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7fc7d4aa", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFS", "Read", 0x21, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFS", "Read", 0x21, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "7f800000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFS", "Read", 0x21, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "3f4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFM", "Read", 0x22, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7fc7d4aa", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFM", "Read", 0x22, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "80000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFM", "Read", 0x22, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "7f800000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFM", "Read", 0x22, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "bf4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFD", "Read", 0x23, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7fc7d4aa", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFD", "Read", 0x23, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "ffc00000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFD", "Read", 0x23, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "7f800000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFD", "Read", 0x23, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "bf4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFQ", "Read", 0x24, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7f800000", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFQ", "Read", 0x24, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFQ", "Read", 0x24, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "ffc00000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFQ", "Read", 0x24, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "3f4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDFG", "Read", 0x25, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7f800000", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDFG", "Read", 0x25, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDFG", "Read", 0x25, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "ff800000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDFG", "Read", 0x25, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "3f4df1ff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDIC", "Read", 0x30, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "7fffffff", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDIC", "Read", 0x30, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "7fffffff", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDIC", "Read", 0x30, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "80000000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDIC", "Read", 0x30, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7fffffff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDUC", "Read", 0x31, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "ffffffff", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDUC", "Read", 0x31, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "ffffffff", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDUC", "Read", 0x31, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "00000000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDUC", "Read", 0x31, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffffffff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RXMD", "ReadTwo", 0x8, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "559dab53 fe00de28", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RXMD", "ReadTwo", 0x8, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000380 00000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RXMD", "ReadTwo", 0x8, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "4c67fc80 65ffffd8", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259")]
        [InlineData("RXMD", "ReadTwo", 0x8, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "f8000380 cdf1ffff", "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("RYMD", "ReadTwo", 0x9, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "5d70358a 23ea552a", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RYMD", "ReadTwo", 0x9, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 40000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RYMD", "ReadTwo", 0x9, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "4c67fc00 65ffffd8", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RYMD", "ReadTwo", 0x9, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "fe000000 437c7fff", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("REFD", "ReadTwo", 0xa, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "402b102d 70000e3a", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("REFD", "ReadTwo", 0xa, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "20702fc2 a0000800", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("REFD", "ReadTwo", 0xa, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "804fc259 80000259", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259")]
        [InlineData("REFD", "ReadTwo", 0xa, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "0040bffe 80003fff", "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("RXYH", "ReadTwo", 0x11, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "fe00de28 23ea552a", "559dab53 fe00de28 5d70358a 23ea552a 406b102d 70000e3a")]
        [InlineData("RXYH", "ReadTwo", 0x11, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 40000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RXYH", "ReadTwo", 0x11, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "65ffffd8 65ffffd8", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259")]
        [InlineData("RXYH", "ReadTwo", 0x11, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "cdf1ffff 437c7fff", "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("RYMR", "ReadTwo", 0x21, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "52000000 47d4aa54", "559dab53 fe00de28 5d70358a 23ea552a 406b102d 70000e3a")]
        [InlineData("RYMR", "ReadTwo", 0x21, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "7f800000 80000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RYMR", "ReadTwo", 0x21, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "50800000 cbffffb0", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259")]
        [InlineData("RYMR", "ReadTwo", 0x21, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "7a000000 86f8ffff", "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("RXMQ", "ReadTwo", 0x41, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "40400000 fe00de28", "559dab53 fe00de28 5d70358a 23ea552a 406b102d 70000e3a")]
        [InlineData("RXMQ", "ReadTwo", 0x41, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RXMQ", "ReadTwo", 0x41, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "65c00000 65ffffd8", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259")]
        [InlineData("RXMQ", "ReadTwo", 0x41, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "47800000 cdf1ffff", "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff")]
        [InlineData("RDDA", "ReadTwo", 0x10, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "4a975c0d 7ff8fa95", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDA", "ReadTwo", 0x10, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 fff80000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDA", "ReadTwo", 0x10, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "fb098cff e59cbfff", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDA", "ReadTwo", 0x10, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 bfe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDDS", "ReadTwo", 0x30, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "4a975c0d 7ff8fa95", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDS", "ReadTwo", 0x30, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDS", "ReadTwo", 0x30, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "fb098cff 659cbfff", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDS", "ReadTwo", 0x30, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 3fe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDDM", "ReadTwo", 0x50, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "4a975c0d 7ff8fa95", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDM", "ReadTwo", 0x50, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 80000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDM", "ReadTwo", 0x50, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "fb098cff 659cbfff", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDM", "ReadTwo", 0x50, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 bfe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDDD", "ReadTwo", 0x70, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "4a975c0d 7ff8fa95", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDD", "ReadTwo", 0x70, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 fff80000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDD", "ReadTwo", 0x70, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "fb098cff 659cbfff", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDD", "ReadTwo", 0x70, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 bfe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDDQ", "ReadTwo", 0x90, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "00000000 7ff00000", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDQ", "ReadTwo", 0x90, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDQ", "ReadTwo", 0x90, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "00000000 fff80000", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDQ", "ReadTwo", 0x90, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 3fe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RDDG", "ReadTwo", 0xb0, "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a f10671e4 d8672159", "00000000 7ff00000", "559dab53 fe00de28 5d70358a 23ea552a 402b102d 70000e3a")]
        [InlineData("RDDG", "ReadTwo", 0xb0, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00000000", "00000380 00000000 00000000 40000000 20302fc2 a0000800")]
        [InlineData("RDDG", "ReadTwo", 0xb0, "4c67fc80 65ffffd8 4c67fc00 65ffffd8 804fc259 80000259 00000000 bff00000", "fb098cff e59cbfff", "4c67fc80 65ffffd8 4c67fc00 65ffffd8 800fc259 80000259")]
        [InlineData("RDDG", "ReadTwo", 0xb0, "f8000380 cdf1ffff fe000000 437c7fff 0040bffe 80003fff 7f800001 00800000", "ffff0000 3fe9be3f", "f8000380 cdf1ffff fe000000 437c7fff 0000bffe 80003fff")]
        [InlineData("RXMS_4", "ReadTwo", 0x44, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000038 00000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RXMS_4", "ReadTwo", 0x44, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000038 00000000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RXMS_4", "ReadTwo", 0x44, "d2d6c000 4000036c fff00000 400003ff 80403ffe 80003ffe 1f800000 20000000", "cd2d6c00 04000036", "d2d6c000 4000036c fff00000 400003ff 80403ffe 80003ffe")]
        [InlineData("RXMS_4", "ReadTwo", 0x44, "76910f00 b955b3b8 eb743109 c7f1d3c3 40306de7 60000141 bf800000 1f800000", "876910f0 0b955b3b", "76910f00 b955b3b8 eb743109 c7f1d3c3 40706de7 60000141")]
        [InlineData("RYMS_7", "ReadTwo", 0x75, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00800000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RYMS_7", "ReadTwo", 0x75, "00000380 00000000 00000000 40000000 20702fc2 a0000800 4f133234 03e1755e", "00000000 00800000", "00000380 00000000 00000000 40000000 20702fc2 a0000800")]
        [InlineData("RYMS_7", "ReadTwo", 0x75, "d2d6c000 4000036c fff00000 400003ff 80403ffe 80003ffe 1f800000 20000000", "ffffe000 00800007", "d2d6c000 4000036c fff00000 400003ff 80403ffe 80003ffe")]
        [InlineData("RYMS_7", "ReadTwo", 0x75, "76910f00 b955b3b8 eb743109 c7f1d3c3 40306de7 60000141 bf800000 1f800000", "87d6e862 018fe3a7", "76910f00 b955b3b8 eb743109 c7f1d3c3 40706de7 60000141")]
        [InlineData("PCMP", "Peek", 0x1, "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2 50fa8000 91c69d3f", "10000000", "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2")]
        [InlineData("PCMP", "Peek", 0x1, "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e 38df52cf 825daa0c", "80000000", "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e")]
        [InlineData("PYMD", "PeekTwo", 0x9, "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2 50fa8000 91c69d3f", "84d44cbf a536e9de", "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2")]
        [InlineData("PYMD", "PeekTwo", 0x9, "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e 38df52cf 825daa0c", "00000000 7ffffd36", "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e")]
        [InlineData("PDDA", "PeekTwo", 0x10, "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2 50fa8000 91c69d3f", "4fc3b2a7 7ffd79d2", "0eca9c7d f5e7493f 84d44cbf a536e9de 702faed8 000034a2")]
        [InlineData("PDDA", "PeekTwo", 0x10, "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e 38df52cf 825daa0c", "a8b2fdfd 01efffff", "97efeb80 7ffffd45 00000000 7ffffd36 8046fc1e 00003c1e")]
        public void Instruction_Gives_The_State_Measured_On_Hardware(string name, string kind, uint code, string before, string data, string after)
        {
            var dcp = new RP2350DoubleCoprocessor();
            var words = Words(before);
            dcp.TryWrite(0, 0, words[0], words[1]);
            dcp.TryWrite(0, 1, words[2], words[3]);
            dcp.TryWrite(0, 2, words[4], words[5]);

            var expected = Words(data);
            uint low = 0;
            uint high = 0;
            switch (kind)
            {
                case "Execute":
                    Assert.True(dcp.TryExecute(code >> 8, (code >> 4) & 0xf, code & 0xf), name);
                    break;
                case "Write":
                    Assert.True(dcp.TryWrite(code >> 4, code & 0xf, expected[0], expected[1]), name);
                    break;
                case "Read":
                case "Peek":
                    Assert.True(dcp.TryRead(code >> 4, code & 0xf, kind == "Peek", out low), name);
                    Assert.Equal(Text(expected), Text(low));
                    break;
                default:
                    Assert.True(dcp.TryRead(code >> 4, code & 0xf, kind == "PeekTwo", out low, out high), name);
                    Assert.Equal(Text(expected), Text(low, high));
                    break;
            }

            dcp.TryRead(0, 8, true, out var w0, out var w1);
            dcp.TryRead(0, 9, true, out var w2, out var w3);
            dcp.TryRead(0, 10, true, out var w4, out var w5);
            Assert.Equal(after, Text(w0, w1, w2, w3, w4, w5));
        }

        // Sequences of the SDK without the steps of the processor, or with simple ones, compared with the FPU of the host
        [Fact]
        public void Results_Are_Rounded_As_By_Ieee_754()
        {
            var random = new Random(2350);
            var dcp = new RP2350DoubleCoprocessor();
            for (var i = 0; i < 200000; i++)
            {
                var a = RandomDouble(random, 0);
                var b = RandomDouble(random, a);
                Check(dcp, a, b, a + b, () => Add(dcp, 0x110, 1));
                Check(dcp, a, b, a - b, () => Add(dcp, 0x111, 3));
                Check(dcp, a, b, a * b, () => Multiply(dcp));

                Load(dcp, a, b);
                Execute(dcp, 0x010);
                dcp.TryRead(0, 1, false, out var flags);
                Assert.Equal(a < b ? 0x8u : a > b ? 0xau : 0xeu, flags >> 28);

                Load(dcp, a, b);
                Execute(dcp, 0x821);
                dcp.TryRead(2, 5, false, out var single);
                Assert.Equal(BitConverter.SingleToUInt32Bits(Flush((float)a)), single);
            }
        }

        [Theory]
        [InlineData(0.5, 0, 0u)]
        [InlineData(1.5, 2, 2u)]
        [InlineData(2.5, 2, 2u)]
        [InlineData(-1.5, -2, 0u)]
        [InlineData(-2.5, -2, 0u)]
        [InlineData(2147483647.0, int.MaxValue, 2147483647u)]
        [InlineData(2147483648.0, int.MaxValue, 2147483648u)]
        [InlineData(-2147483648.0, int.MinValue, 0u)]
        [InlineData(-2147483649.0, int.MinValue, 0u)]
        [InlineData(4294967295.0, int.MaxValue, uint.MaxValue)]
        [InlineData(4294967296.0, int.MaxValue, uint.MaxValue)]
        [InlineData(double.PositiveInfinity, int.MaxValue, uint.MaxValue)]
        [InlineData(double.NegativeInfinity, int.MinValue, 0u)]
        [InlineData(double.NaN, int.MaxValue, uint.MaxValue)]
        public void Double_Is_Rounded_To_Integers_And_Limited(double value, int expectedSigned, uint expectedUnsigned)
        {
            var dcp = new RP2350DoubleCoprocessor();
            var bits = BitConverter.DoubleToUInt64Bits(value);
            dcp.TryWrite(8, 0, (uint)bits, (uint)(bits >> 32));
            Execute(dcp, 0x010);
            Execute(dcp, 0x110);
            Execute(dcp, 0x803);

            dcp.TryRead(3, 0, true, out var signed);
            dcp.TryRead(3, 1, true, out var unsigned);

            Assert.Equal(expectedSigned, (int)signed);
            Assert.Equal(expectedUnsigned, unsigned);
        }

        [Fact]
        public void Unknown_Instructions_Are_Refused()
        {
            var dcp = new RP2350DoubleCoprocessor();

            Assert.False(dcp.TryExecute(3, 0, 0));
            Assert.False(dcp.TryWrite(13, 0, 0, 0));
            Assert.False(dcp.TryRead(4, 0, false, out _));
            Assert.False(dcp.TryRead(2, 0, false, out _, out _));
        }

        private static void Check(RP2350DoubleCoprocessor dcp, double a, double b, double expected, Func<ulong> operation)
        {
            Load(dcp, a, b);
            var result = BitConverter.UInt64BitsToDouble(operation());
            // Denormals are flushed after rounding, which can give the smallest normal number
            Assert.Equal(BitConverter.DoubleToUInt64Bits(Flush(expected)), BitConverter.DoubleToUInt64Bits(Flush(result)));
        }

        private static ulong Add(RP2350DoubleCoprocessor dcp, uint operation, uint read)
        {
            Execute(dcp, 0x010);
            Execute(dcp, operation);
            return RoundAndRead(dcp, read);
        }

        private static ulong Multiply(RP2350DoubleCoprocessor dcp)
        {
            dcp.TryRead(0, 4, false, out var low, out var high);
            var x = (UInt128)high << 32 | low;
            dcp.TryRead(0, 5, false, out low, out high);
            var product = x * ((UInt128)high << 32 | low);
            dcp.TryWrite(2, 0, (uint)product, (uint)(product >> 32));
            dcp.TryWrite(3, 0, (uint)(product >> 64), (uint)(product >> 96));
            return RoundAndRead(dcp, 5);
        }

        private static ulong RoundAndRead(RP2350DoubleCoprocessor dcp, uint read)
        {
            Execute(dcp, 0x801);
            dcp.TryRead(read, 0, false, out var low, out var high);
            return (ulong)high << 32 | low;
        }

        private static void Load(RP2350DoubleCoprocessor dcp, double a, double b)
        {
            var x = BitConverter.DoubleToUInt64Bits(a);
            var y = BitConverter.DoubleToUInt64Bits(b);
            dcp.TryWrite(1, 0, (uint)x, (uint)(x >> 32));
            dcp.TryWrite(1, 1, (uint)y, (uint)(y >> 32));
        }

        private static void Execute(RP2350DoubleCoprocessor dcp, uint code)
        {
            Assert.True(dcp.TryExecute(code >> 8, (code >> 4) & 0xf, code & 0xf));
        }

        // Normal numbers, half of them with an exponent near the one of the other operand, with long runs of equal bits
        private static double RandomDouble(Random random, double other)
        {
            var bits = (ulong)random.NextInt64() << 1 | (uint)random.Next(2);
            if (random.Next(2) == 0)
            {
                bits &= ulong.MaxValue << random.Next(52);
            }
            if (random.Next(4) == 0)
            {
                bits |= (1ul << random.Next(52)) - 1;
            }
            var exponent = random.Next(1, 2047);
            if (other != 0 && random.Next(2) == 0)
            {
                var near = (int)(BitConverter.DoubleToUInt64Bits(other) >> 52) & 0x7ff;
                exponent = Math.Clamp(near + random.Next(-60, 61), 1, 2046);
            }
            return BitConverter.UInt64BitsToDouble((bits & 0x800fffffffffffff) | (ulong)exponent << 52);
        }

        private static double Flush(double value)
        {
            return Math.Abs(value) <= SmallestNormal ? Math.CopySign(0, value) : value;
        }

        private static float Flush(float value)
        {
            return float.IsSubnormal(value) ? MathF.CopySign(0, value) : value;
        }

        private static uint[] Words(string text)
        {
            return text.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(word => uint.Parse(word, NumberStyles.HexNumber)).ToArray();
        }

        private static string Text(params uint[] words)
        {
            return string.Join(" ", words.Select(word => word.ToString("x8")));
        }

        private const double SmallestNormal = 2.2250738585072014E-308;
    }
}
