/**
 * DmaBusTests.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Linq;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.DMA;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Time;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.DMA
{
    /// <summary>
    /// Order of the transfers of four channels started together, with every combination of HIGH_PRIORITY, bus errors and clocks.
    /// The expected values are the ones of a Pico H and a Pico 2 H, see tests/hardware/dma_bus_questions.
    /// </summary>
    [Collection("Renode machine")]
    public class DmaBusTests : IDisposable
    {
        // Used channels, HIGH_PRIORITY (first channel on the right), channel that worked before, left out transfers, measured order
        [Theory]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0000, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0000, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0000, 9, 16, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0000, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0000, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0001, 0, 0, "0102030102030102")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0001, 3, 0, "0102030102030102")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0001, 9, 16, "0301020301020301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0001, 0, 0, "0102030102030102")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0001, 3, 0, "0102030102030102")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0010, 0, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0010, 3, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0010, 9, 16, "1310121310121310")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0010, 0, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0010, 3, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0011, 0, 0, "0120130120130120")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0011, 3, 0, "0120130120130120")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0011, 9, 16, "1301201301201301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0011, 0, 0, "0120130120130120")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0011, 3, 0, "0120130120130120")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0100, 0, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0100, 3, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0100, 9, 16, "2320212320212320")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0100, 0, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0100, 3, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0101, 0, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0101, 3, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0101, 9, 16, "2302102302102302")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0101, 0, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0101, 3, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0110, 0, 0, "1201231201231201")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0110, 3, 0, "1201231201231201")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0110, 9, 16, "2312012312012312")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0110, 0, 0, "1201231201231201")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0110, 3, 0, "1201231201231201")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b0111, 9, 16, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b0111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b0111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1000, 0, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1000, 3, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1000, 9, 16, "3230313230313230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1000, 0, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1000, 3, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1001, 0, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1001, 3, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1001, 9, 16, "3203103203103203")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1001, 0, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1001, 3, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1010, 0, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1010, 3, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1010, 9, 16, "3213013213013213")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1010, 0, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1010, 3, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1011, 0, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1011, 3, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1011, 9, 16, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1011, 0, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1011, 3, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1100, 0, 0, "2302312302312302")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1100, 3, 0, "2302312302312302")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1100, 9, 16, "3123023123023123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1100, 0, 0, "2302312302312302")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1100, 3, 0, "2302312302312302")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1101, 0, 0, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1101, 3, 0, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1101, 9, 16, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1101, 0, 0, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1101, 3, 0, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1110, 0, 0, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1110, 3, 0, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1110, 9, 16, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1110, 0, 0, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1110, 3, 0, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 1, 2, 3 }, 0b1111, 9, 16, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 4, 5, 6, 7 }, 0b1111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2040, new[] { 0, 3, 7, 11 }, 0b1111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0000, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0000, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0000, 9, 16, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0000, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0000, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0001, 0, 0, "0000000000000000")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0001, 3, 0, "0000000000000000")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0001, 9, 16, "0000000000000000")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0001, 0, 0, "0102030102030102")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0001, 3, 0, "0000000000000000")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0010, 0, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0010, 3, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0010, 9, 16, "1310121310121310")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0010, 0, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0010, 3, 0, "1012131012131012")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0011, 0, 0, "0101010101010101")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0011, 3, 0, "0101010101010101")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0011, 9, 16, "0101010101010101")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0011, 0, 0, "0101010101010101")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0011, 3, 0, "0120130120130120")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0100, 0, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0100, 3, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0100, 9, 16, "2320212320212320")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0100, 0, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0100, 3, 0, "2021232021232021")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0101, 0, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0101, 3, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0101, 9, 16, "2302102302102302")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0101, 0, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0101, 3, 0, "0210230210230210")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0110, 0, 0, "1212121212121212")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0110, 3, 0, "1212121212121212")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0110, 9, 16, "1212121212121212")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0110, 0, 0, "1212121212121212")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0110, 3, 0, "1201231201231201")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0111, 0, 0, "0120120120120120")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0111, 3, 0, "0120120120120120")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b0111, 9, 16, "1201201201201201")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b0111, 0, 0, "0120120120120120")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b0111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1000, 0, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1000, 3, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1000, 9, 16, "3230313230313230")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1000, 0, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1000, 3, 0, "3031323031323031")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1001, 0, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1001, 3, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1001, 9, 16, "3203103203103203")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1001, 0, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1001, 3, 0, "0310320310320310")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1010, 0, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1010, 3, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1010, 9, 16, "3213013213013213")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1010, 0, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1010, 3, 0, "1301321301321301")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1011, 0, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1011, 3, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1011, 9, 16, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1011, 0, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1011, 3, 0, "0132013201320132")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1100, 0, 0, "2323232323232323")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1100, 3, 0, "2323232323232323")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1100, 9, 16, "2323232323232323")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1100, 0, 0, "2323232323232323")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1100, 3, 0, "2302312302312302")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1101, 0, 0, "0230230230230230")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1101, 3, 0, "0230230230230230")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1101, 9, 16, "2302302302302302")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1101, 0, 0, "0230230230230230")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1101, 3, 0, "0231023102310231")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1110, 0, 0, "1231231231231231")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1110, 3, 0, "1231231231231231")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1110, 9, 16, "2312312312312312")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1110, 0, 0, "1231231231231231")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1110, 3, 0, "1230123012301230")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1111, 3, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 1, 2, 3 }, 0b1111, 9, 16, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 4, 5, 6, 7 }, 0b1111, 0, 0, "0123012301230123")]
        [InlineData(RpDma.Chip.RP2350, new[] { 0, 5, 10, 15 }, 0b1111, 3, 0, "0123012301230123")]
        public void OrderIsTheOneOfTheChip(RpDma.Chip chip, int[] used, int high, int before, int skip, string expected)
        {
            Create(chip);
            Prepare(before, 1, false);
            Start(1u << before);

            for(var i = 0; i < used.Length; i++)
            {
                Prepare(used[i], 32, (high >> i & 1) != 0);
            }
            recorder.Written.Clear();
            Start(used.Aggregate(0u, (mask, x) => mask | 1u << x));

            Assert.Equal(128, recorder.Written.Count);
            Assert.Equal(expected, string.Concat(recorder.Written.Skip(skip).Take(16).Select(x => Array.IndexOf(used, (int)x))));
        }

        // 8 words, the first one that fails is at the given position. Measured: read and write address (in words) and count after the error
        [Theory]
        [InlineData(RpDma.Chip.RP2040, true, 0, 0, 0, 8)]
        [InlineData(RpDma.Chip.RP2040, true, 1, 1, 1, 7)]
        [InlineData(RpDma.Chip.RP2040, true, 3, 3, 3, 5)]
        [InlineData(RpDma.Chip.RP2040, true, 5, 5, 5, 3)]
        [InlineData(RpDma.Chip.RP2350, true, 0, 0, 0, 8)]
        [InlineData(RpDma.Chip.RP2350, true, 1, 1, 1, 7)]
        [InlineData(RpDma.Chip.RP2350, true, 3, 3, 3, 5)]
        [InlineData(RpDma.Chip.RP2350, true, 5, 5, 5, 3)]
        [InlineData(RpDma.Chip.RP2040, false, 0, 2, 2, 6)]
        [InlineData(RpDma.Chip.RP2040, false, 1, 3, 3, 5)]
        [InlineData(RpDma.Chip.RP2040, false, 3, 5, 5, 3)]
        [InlineData(RpDma.Chip.RP2040, false, 5, 7, 7, 1)]
        [InlineData(RpDma.Chip.RP2350, false, 0, 1, 1, 7)]
        [InlineData(RpDma.Chip.RP2350, false, 1, 2, 2, 6)]
        [InlineData(RpDma.Chip.RP2350, false, 3, 4, 4, 4)]
        [InlineData(RpDma.Chip.RP2350, false, 5, 6, 6, 2)]
        public void RegistersShowWhereItFailed(RpDma.Chip chip, bool read, int position, int source, int destination, int left)
        {
            Create(chip);
            var end = Memory + 0x1000 - 4 * (uint)position;
            var from = read ? end : Memory;
            var to = read ? Memory + 0x100 : end;
            PrepareCopy(from, to, 8);
            Start(1);

            Assert.Equal(read ? 1u << 30 : 1u << 29, dma.ReadDoubleWord(0x10) & (3u << 29));
            Assert.Equal(from + 4 * (uint)source, dma.ReadDoubleWord(0x0));
            Assert.Equal(to + 4 * (uint)destination, dma.ReadDoubleWord(0x4));
            Assert.Equal((uint)left, dma.ReadDoubleWord(0x8) & 0xfffffff);
        }

        [Theory]
        [InlineData(RpDma.Chip.RP2040, 0xd0000000)]
        [InlineData(RpDma.Chip.RP2040, 0xe000e010)]
        [InlineData(RpDma.Chip.RP2040, 0x40070000)]
        [InlineData(RpDma.Chip.RP2040, 0x50500000)]
        [InlineData(RpDma.Chip.RP2350, 0xd0000000)]
        [InlineData(RpDma.Chip.RP2350, 0xe000e010)]
        [InlineData(RpDma.Chip.RP2350, 0x40110000)]
        [InlineData(RpDma.Chip.RP2350, 0x40168000)]
        [InlineData(RpDma.Chip.RP2350, 0x50800000)]
        public void AddressIsNotReachable(RpDma.Chip chip, uint address)
        {
            Create(chip);
            PrepareCopy(address, Memory + 0x100, 1);
            Start(1);

            Assert.Equal(1u << 30, dma.ReadDoubleWord(0x10) & (3u << 29));
        }

        [Theory]
        [InlineData(RpDma.Chip.RP2040)]
        [InlineData(RpDma.Chip.RP2350)]
        public void StartWaitsUntilTheErrorIsCleared(RpDma.Chip chip)
        {
            Create(chip);
            var busy = chip == RpDma.Chip.RP2040 ? 1u << 24 : 1u << 26;
            PrepareCopy(0xd0000000, Memory + 0x100, 1);
            Start(1);
            dma.WriteDoubleWord(0x0, Memory + 4);
            Start(1);
            Assert.Equal(busy, dma.ReadDoubleWord(0x10) & busy);
            Assert.Equal(0u, memory.ReadDoubleWord(0x100));

            dma.WriteDoubleWord(0x10, dma.ReadDoubleWord(0x10));
            Advance(100);
            Assert.Equal(0u, dma.ReadDoubleWord(0x10) & busy);
            Assert.Equal(1u, memory.ReadDoubleWord(0x100));
        }

        // 12500 words at 125 MHz. Measured clocks: 1 on the AHB, 3 for a read and 4 for a write on the APB
        [Theory]
        [InlineData(0x50400000, 0x20000000, 100)]
        [InlineData(0x40010000, 0x20000000, 300)]
        [InlineData(0x20000000, 0x40010000, 400)]
        [InlineData(0x40010000, 0x40010000, 700)]
        public void ApbIsSlower(uint source, uint destination, int microseconds)
        {
            Create(RpDma.Chip.RP2350);
            machine.SystemBus.Register(new Recorder(), new BusRangeRegistration(0x40010000, 0x1000));
            Prepare(0, 12500, false);
            dma.WriteDoubleWord(0x0, source);
            dma.WriteDoubleWord(0x4, destination);
            dma.WriteDoubleWord(0x450, 1);
            Advance(microseconds - 2);
            Assert.NotEqual(0u, dma.ReadDoubleWord(0x10) & 1u << 26);
            Advance(4);
            Assert.Equal(0u, dma.ReadDoubleWord(0x10) & 1u << 26);
        }

        public void Dispose()
        {
            machine?.Dispose();
        }

        private void Create(RpDma.Chip selected)
        {
            chip = selected;
            machine = new Machine();
            memory = new MappedMemory(machine, 0x1000);
            machine.SystemBus.Register(memory, new BusRangeRegistration(Memory, 0x1000));
            recorder = new Recorder();
            machine.SystemBus.Register(recorder, new BusRangeRegistration(Target, 0x1000));
            dma = new RpDma(machine, 0x50000000, chip);
            machine.SystemBus.Register(dma, new BusRangeRegistration(0x50000000, 0x1000));
            for(var i = 0u; i < 16; i++)
            {
                memory.WriteDoubleWord(4 * i, i);
            }
        }

        // Every channel writes its number to the same address
        private void Prepare(int channel, uint count, bool high)
        {
            var (chainTo, request) = chip == RpDma.Chip.RP2040 ? (11, 15) : (13, 17);
            dma.WriteDoubleWord(0x40 * channel, Memory + 4 * (uint)channel);
            dma.WriteDoubleWord(0x40 * channel + 0x4, Target);
            dma.WriteDoubleWord(0x40 * channel + 0x8, count);
            dma.WriteDoubleWord(0x40 * channel + 0x10, 1u | (high ? 2u : 0) | 2u << 2 | (uint)channel << chainTo | 0x3fu << request); // AL1_CTRL
        }

        private void Start(uint channels)
        {
            dma.WriteDoubleWord(chip == RpDma.Chip.RP2040 ? 0x430 : 0x450, channels);
            Advance(100);
        }

        private void Advance(int microseconds)
        {
            ((BaseClockSource)machine.ClockSource).Advance(TimeInterval.FromMicroseconds((ulong)microseconds));
        }

        private void PrepareCopy(uint source, uint destination, uint count)
        {
            Prepare(0, count, false);
            dma.WriteDoubleWord(0x0, source);
            dma.WriteDoubleWord(0x4, destination);
            dma.WriteDoubleWord(0x10, dma.ReadDoubleWord(0x10) | (chip == RpDma.Chip.RP2040 ? 3u << 4 : 5u << 4)); // Both addresses go up
        }

        private const uint Memory = 0x20000000;
        private const uint Target = 0x50400000; // Free on both chips, on the AHB

        private RpDma.Chip chip;
        private Machine machine;
        private Recorder recorder;
        private MappedMemory memory;
        private RpDma dma;

        private class Recorder : IDoubleWordPeripheral
        {
            public uint ReadDoubleWord(long offset) => 0;

            public void WriteDoubleWord(long offset, uint value) => Written.Add(value);

            public void Reset() => Written.Clear();

            public List<uint> Written { get; } = new List<uint>();
        }
    }
}
