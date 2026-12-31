/**
 * spi_recorder.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using System.Linq;

namespace Antmicro.Renode.Peripherals.SPI
{
    // Device of the unit tests: "9f 00 | 05 |" are the received bytes, | is FinishTransmission. It answers with the inverted byte
    public class SpiRecorder : ISPIPeripheral
    {
        public byte Transmit(byte data)
        {
            events.Add(data.ToString("x2"));
            return (byte)~data;
        }

        public void FinishTransmission()
        {
            events.Add("|");
        }

        public void Reset()
        {
            events.Clear();
        }

        public string Events => string.Join(" ", events.ToArray());

        private readonly List<string> events = new List<string>();
    }
}
